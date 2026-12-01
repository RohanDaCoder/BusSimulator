//! The bus domain: components, physics, the plug & play bus catalog and the
//! plugin wiring. Pack buses are built by `pack_bus.rs`.
//!
//! The engine ships NO buses of its own (reVC model) — the catalog exists
//! as a plug & play registry, but every bus comes from the player's pack
//! (built from their own XAPK with tools/bussid_pack.py).

pub mod pack_bus;

use crate::prelude::*;
use std::f32::consts::{FRAC_PI_2, PI};

/// Marker for the player bus root entity.
#[derive(Component)]
pub struct BusRoot;

/// A wheel child (spin/steer animation target).
#[derive(Component)]
pub struct Wheel {
    pub steered: bool,
    pub radius: f32,
    pub spin: f32,
}

/// Physical spec of the current bus (driving + camera framing).
#[derive(Component, Clone)]
pub struct BusSpec {
    pub max_speed: f32,     // m/s
    pub reverse_speed: f32, // m/s
    pub length: f32,
    pub width: f32,
    pub height: f32,
    pub center_offset: Vec3,
}

/// Player/simulation state for the current run.
#[derive(Resource)]
pub struct BusState {
    pub speed: f32,     // signed m/s
    pub steer: f32,     // -1..1
    pub yaw: f32,       // heading, radians
    pub fuel: f32,      // 0..100
    pub money: i64,
    pub passengers: u32,
    /// nearest unserved halte (index into the pack's halte list)
    pub current_target: Option<usize>,
    pub dwell: f32,     // boarding countdown
    pub crashes: u32,
    pub distance: f32,
    pub dry_notified: bool,
    pub pending_board: u32,
}

impl Default for BusState {
    fn default() -> Self {
        Self {
            speed: 0.0,
            steer: 0.0,
            yaw: PI, // matches the spawn rotation (facing +Z down the road)
            fuel: 100.0,
            money: 50_000,
            passengers: 0,
            current_target: None,
            dwell: 0.0,
            crashes: 0,
            distance: 0.0,
            dry_notified: false,
            pending_board: 0,
        }
    }
}

/// Where the player bus spawns: the pack's own placement when available,
/// otherwise the config fallback. Set during scene build.
#[derive(Resource, Clone, Debug)]
pub struct SpawnPoint {
    pub translation: Vec3,
    pub yaw: f32,
}

impl Default for SpawnPoint {
    fn default() -> Self {
        Self {
            translation: Vec3::new(2.25, 0.0, 30.0),
            yaw: PI,
        }
    }
}

/// Which catalog bus the player drives (unused while the engine ships no
/// buses; kept as part of the plug & play catalog API).
#[derive(Resource, Default, Debug, Clone)]
pub struct BusSelection(pub Option<String>);

// ---------------------------------------------------------------------------
// catalog (plug & play registry)
// ---------------------------------------------------------------------------

/// Everything a bus builder receives.
pub struct BusCtx<'c, 'w, 's> {
    pub commands: &'c mut Commands<'w, 's>,
    pub meshes: &'c mut Assets<Mesh>,
    pub materials: &'c mut Assets<StandardMaterial>,
    pub images: &'c mut Assets<Image>,
    pub config: &'c GameConfig,
    pub assets: &'c mut SceneAssets,
}

/// One registered default bus.
pub struct BusEntry {
    pub id: &'static str,
    pub label: &'static str,
    pub build: fn(&mut BusCtx),
}

/// Registry of the built-in buses. `register()` new entries in
/// [`BusCatalog::with_builtins`] — that is the whole integration step.
#[derive(Resource, Default)]
pub struct BusCatalog {
    pub entries: Vec<BusEntry>,
}

impl BusCatalog {
    /// The engine ships no buses — every bus comes from a pack. Registering
    /// entries here is still the plug & play integration point (e.g. for a
    /// future built-in test chassis during development).
    pub fn with_builtins() -> Self {
        Self::default()
    }

    pub fn register(&mut self, entry: BusEntry) {
        dlog!("[bus] catalog entry registered: {} ({})", entry.id, entry.label);
        self.entries.push(entry);
    }

    pub fn get(&self, id: &str) -> Option<&BusEntry> {
        self.entries.iter().find(|e| e.id == id)
    }

    pub fn first(&self) -> Option<&BusEntry> {
        self.entries.first()
    }
}

/// Build the player bus: pack buses only — the engine has none of its own.
pub fn build(ctx: &mut BusCtx, catalog: &BusCatalog, selection: &BusSelection, pack: &Option<LoadedPack>) {
    let t0 = bevy::utils::Instant::now();
    if let Some(loaded) = pack.as_ref().filter(|p| p.bus.is_some()) {
        pack_bus::build(ctx, loaded);
    } else {
        dlog!(
            "[bus] no bus in the pack — the engine ships no buses; \
             build a .bspk from your own XAPK with tools/bussid_pack.py"
        );
        let _ = (catalog, selection); // plug & play API kept for future use
    }
    dlog!("[bus] built in {} ms", t0.elapsed().as_millis());
}

/// Shared wheel spawner used by both pack and catalog buses.
pub fn spawn_wheel_set(
    e: &mut bevy::ecs::system::EntityCommands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    assets: &mut SceneAssets,
    wheels: &[(Vec3, f32, bool)],
) {
    for (pos, radius, steered) in wheels {
        let tire = meshes.add(Mesh::from(Cylinder::new(*radius, 0.35)));
        assets.mesh_handles.push(tire.clone());
        let tire_mat = materials.add(StandardMaterial {
            base_color: Color::srgb(0.06, 0.06, 0.07),
            ..default()
        });
        assets.material_handles.push(tire_mat.clone());
        let hub = meshes.add(Mesh::from(Cylinder::new(radius * 0.55, 0.37)));
        assets.mesh_handles.push(hub.clone());
        let hub_mat = materials.add(StandardMaterial {
            base_color: Color::srgb(0.72, 0.74, 0.78),
            metallic: 0.8,
            perceptual_roughness: 0.3,
            ..default()
        });
        assets.material_handles.push(hub_mat.clone());

        // axle axis = local X; spin and steer are applied by drive_bus.
        // SpatialBundle: like the bus root, a wheel without GlobalTransform
        // breaks world-transform propagation for its tire children.
        e.with_children(|w| {
            w.spawn((
                Wheel {
                    steered: *steered,
                    radius: *radius,
                    spin: 0.0,
                },
                SpatialBundle {
                    transform: Transform {
                        translation: *pos,
                        rotation: Quat::from_rotation_z(FRAC_PI_2),
                        ..default()
                    },
                    ..default()
                },
            ))
            .with_children(|w2| {
                w2.spawn(PbrBundle {
                    mesh: tire.clone(),
                    material: tire_mat.clone(),
                    ..default()
                });
                w2.spawn(PbrBundle {
                    mesh: hub.clone(),
                    material: hub_mat.clone(),
                    ..default()
                });
            });
        });
    }
}

/// Plain-color fallback material for pack parts without a texture.
pub fn colored(color: Option<[f32; 4]>) -> StandardMaterial {
    let base = match color {
        Some([r, g, b, _a]) => Color::srgb(r, g, b),
        None => Color::srgb(0.8, 0.8, 0.8),
    };
    StandardMaterial {
        base_color: base,
        perceptual_roughness: 0.7,
        ..default()
    }
}

// ---------------------------------------------------------------------------
// driving physics
// ---------------------------------------------------------------------------

/// Arcade driving physics + wheel animation. Registered by `BusPlugin`
/// into [`crate::state::SimSet::Drive`].
pub fn drive_bus(
    time: Res<Time>,
    keys: Res<ButtonInput<KeyCode>>,
    pack: Res<PackResource>,
    mut q: Query<(&mut Transform, &BusSpec, &Children), With<BusRoot>>,
    mut wheels: Query<(&mut Transform, &mut Wheel), Without<BusRoot>>,
    mut state: ResMut<BusState>,
    mut toasts: EventWriter<Toast>,
) {
    let Ok((mut transform, spec, children)) = q.get_single_mut() else {
        return;
    };
    let dt = time.delta_seconds();

    let throttle = keys.pressed(KeyCode::KeyW) || keys.pressed(KeyCode::ArrowUp);
    let braking = keys.pressed(KeyCode::KeyS) || keys.pressed(KeyCode::ArrowDown);
    let steer_in = if keys.pressed(KeyCode::KeyA) || keys.pressed(KeyCode::ArrowLeft) {
        -1.0
    } else if keys.pressed(KeyCode::KeyD) || keys.pressed(KeyCode::ArrowRight) {
        1.0
    } else {
        0.0
    };
    let handbrake = keys.pressed(KeyCode::Space);

    // dry engine: limp home at 20 km/h
    let dry = state.fuel <= 0.0;
    let limit = if dry { 20.0 / 3.6 } else { spec.max_speed };

    if throttle && !handbrake && state.speed < limit {
        let accel = if state.speed < 0.0 {
            6.0
        } else {
            (3.8 - state.speed / limit * 1.6).max(1.4)
        };
        state.speed += accel * dt;
    }
    if braking {
        if state.speed > 0.05 {
            state.speed -= 7.5 * dt;
        } else if !handbrake {
            state.speed -= 2.2 * dt;
            if state.speed < -spec.reverse_speed {
                state.speed = -spec.reverse_speed;
            }
        }
    }
    if handbrake {
        state.speed *= (1.0 - 3.2 * dt).max(0.0);
    }
    state.speed *= 1.0 - 0.18 * dt; // drag
    if state.speed.abs() < 0.08 {
        state.speed = 0.0;
    }

    state.steer += (steer_in - state.steer).clamp(-3.2 * dt, 3.2 * dt);

    let yaw_rate = state.steer
        * (1.35 - (state.speed.abs() / spec.max_speed) * 0.75).max(0.35)
        * (state.speed.abs() / 4.5).clamp(0.0, 1.0);
    state.yaw -= yaw_rate * dt * state.speed.signum();
    transform.rotation = Quat::from_rotation_y(state.yaw);

    let dist = state.speed * dt;
    // local +Z is the bus model's nose (the pack exports Unity +Z as the
    // engine's +Z), so the bus drives the way it faces: nose-forward
    let fwd = Vec3::new(state.yaw.sin(), 0.0, state.yaw.cos());
    transform.translation += fwd * dist;
    // follow the real terrain: the pack's ground-height grid (bilinear),
    // smoothed so the bus does not snap on grid steps
    let ground = pack
        .0
        .as_ref()
        .and_then(|p| p.ground_height(transform.translation.x, transform.translation.z))
        .unwrap_or(0.0);
    transform.translation.y += (ground - transform.translation.y) * (1.0 - (-dt * 10.0).exp());
    state.distance += dist.abs();

    // ~4.5 km per liter
    state.fuel -= (dist.abs() / 4500.0) * 100.0;
    if state.fuel <= 0.0 {
        state.fuel = 0.0;
        if !state.dry_notified {
            state.dry_notified = true;
            dlog!("[sim] fuel empty — limp mode (20 km/h)");
            toasts.send(Toast("Bensin habis! Berhenti di halte untuk isi ulang.".into()));
        }
    }

    for child in children.iter() {
        if let Ok((mut wt, mut wheel)) = wheels.get_mut(*child) {
            wheel.spin += state.speed / wheel.radius.max(0.1) * dt;
            let spin_q = Quat::from_rotation_x(wheel.spin);
            let steer_q = if wheel.steered {
                Quat::from_rotation_y(state.steer * -0.45)
            } else {
                Quat::IDENTITY
            };
            let base = Quat::from_rotation_z(FRAC_PI_2);
            wt.rotation = steer_q * spin_q * base;
        }
    }

    crate::pack::KMH.store(
        (state.speed * 3.6).abs().round() as u32,
        std::sync::atomic::Ordering::Relaxed,
    );
}

/// Keep `BusState::yaw` in sync with the bus' spawned rotation when entering
/// drive: `drive_bus` derives the rotation from `state.yaw` every frame, so
/// without this the pack's spawn heading would be discarded on the first
/// frame and the bus would snap to the default heading.
pub fn sync_yaw_on_drive(q: Query<&Transform, With<BusRoot>>, mut state: ResMut<BusState>) {
    if let Ok(t) = q.get_single() {
        state.yaw = 2.0 * t.rotation.y.atan2(t.rotation.w);
        dlog!("[bus] drive starts at yaw {:.1}° (the pack's spawn heading)", state.yaw.to_degrees());
    }
}

/// Snap the bus back to its spawn point (R key).
pub fn reset_bus(
    spawn: Res<SpawnPoint>,
    mut q: Query<&mut Transform, With<BusRoot>>,
    mut state: ResMut<BusState>,
) {
    if let Ok(mut transform) = q.get_single_mut() {
        transform.translation = spawn.translation;
        transform.rotation = Quat::from_rotation_y(spawn.yaw);
        state.speed = 0.0;
        state.yaw = spawn.yaw;
        state.steer = 0.0;
    }
}

// ---------------------------------------------------------------------------
// plugin
// ---------------------------------------------------------------------------

/// Wires the bus domain into the app: catalog resource, state, physics.
pub struct BusPlugin;

impl Plugin for BusPlugin {
    fn build(&self, app: &mut App) {
        app.insert_resource(BusCatalog::with_builtins())
            .init_resource::<BusState>()
            .init_resource::<BusSelection>()
            .init_resource::<SpawnPoint>()
            .add_systems(
                Update,
                drive_bus.run_if(in_state(GameState::Drive)).in_set(crate::state::SimSet::Drive),
            )
            .add_systems(OnEnter(GameState::Drive), sync_yaw_on_drive);
    }
}
