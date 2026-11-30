//! The player bus: procedural default model, pack-built real model,
//! arcade driving physics and wheel animation.

use crate::hud::Toast;
use crate::pack::*;
use bevy::ecs::system::EntityCommands;
use bevy::prelude::*;
use std::f32::consts::{FRAC_PI_2, PI};

#[derive(Component)]
pub struct BusRoot;

#[derive(Component)]
pub struct Wheel {
    pub steered: bool,
    pub radius: f32,
    pub spin: f32,
}

#[derive(Component, Clone)]
pub struct BusSpec {
    pub max_speed: f32,      // m/s
    pub reverse_speed: f32,  // m/s
    pub length: f32,
    pub width: f32,
    pub height: f32,
    pub center_offset: Vec3,
}

#[derive(Resource)]
pub struct BusState {
    pub speed: f32,       // signed m/s
    pub steer: f32,       // -1..1
    pub yaw: f32,         // heading, radians
    pub fuel: f32,        // 0..100
    pub money: i64,
    pub passengers: u32,
    pub next_stop: usize,
    pub dwell: f32,       // boarding countdown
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
            next_stop: 0,
            dwell: 0.0,
            crashes: 0,
            distance: 0.0,
            dry_notified: false,
            pending_board: 0,
        }
    }
}

/// Built asset handles for the current bus (dropped on pack reload).
#[derive(Resource, Default)]
pub struct BusAssets {
    pub mesh_handles: Vec<Handle<Mesh>>,
    pub image_handles: Vec<Handle<Image>>,
    pub material_handles: Vec<Handle<StandardMaterial>>,
    pub is_pack_bus: bool,
}

pub fn build_bus(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    images: &mut Assets<Image>,
    pack: &Option<LoadedPack>,
    bus_assets: &mut BusAssets,
) {
    if let Some(loaded) = pack.as_ref().filter(|p| p.bus.is_some()) {
        build_pack_bus(commands, meshes, materials, images, loaded, bus_assets);
    } else {
        build_default_bus(commands, meshes, materials, bus_assets);
    }
}

// --- default procedural bus ----------------------------------------------

struct PartBuilder<'a, 'cb> {
    bus: &'a mut ChildBuilder<'cb>,
    meshes: &'a mut Assets<Mesh>,
    materials: &'a mut Assets<StandardMaterial>,
    assets: &'a mut BusAssets,
}

impl<'a, 'cb> PartBuilder<'a, 'cb> {
    fn box_part(&mut self, w: f32, h: f32, l: f32, color: Color, pos: Vec3) {
        let mesh = self.meshes.add(Mesh::from(Cuboid::new(w, h, l)));
        self.assets.mesh_handles.push(mesh.clone());
        let mat = self.materials.add(StandardMaterial {
            base_color: color,
            ..default()
        });
        self.assets.material_handles.push(mat.clone());
        self.bus.spawn(PbrBundle {
            mesh,
            material: mat,
            transform: Transform::from_translation(pos),
            ..default()
        });
    }

    fn glow_part(&mut self, w: f32, h: f32, l: f32, color: Color, glow: LinearRgba, pos: Vec3) {
        let mesh = self.meshes.add(Mesh::from(Cuboid::new(w, h, l)));
        self.assets.mesh_handles.push(mesh.clone());
        let mat = self.materials.add(StandardMaterial {
            base_color: color,
            emissive: glow,
            ..default()
        });
        self.assets.material_handles.push(mat.clone());
        self.bus.spawn(PbrBundle {
            mesh,
            material: mat,
            transform: Transform::from_translation(pos),
            ..default()
        });
    }
}

fn build_default_bus(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    bus_assets: &mut BusAssets,
) {
    bus_assets.is_pack_bus = false;

    let mut e = commands.spawn((
        BusRoot,
        BusSpec {
            max_speed: 80.0 / 3.6,
            reverse_speed: 12.0 / 3.6,
            length: 11.0,
            width: 2.5,
            height: 3.6,
            center_offset: Vec3::ZERO,
        },
        Transform {
            translation: Vec3::new(2.25, 0.0, 30.0),
            rotation: Quat::from_rotation_y(PI),
            ..default()
        },
        Visibility::default(),
        InheritedVisibility::default(),
    ));
    e.with_children(|bus| {
        let mut b = PartBuilder {
            bus,
            meshes,
            materials,
            assets: bus_assets,
        };
            // main body (white) + green/orange "patas" stripes + dark skirt
            b.box_part(2.5, 2.9, 11.0, Color::srgb(0.95, 0.95, 0.93), Vec3::new(0.0, 2.15, 0.0));
            b.box_part(2.54, 0.28, 11.02, Color::srgb(0.05, 0.55, 0.25), Vec3::new(0.0, 1.25, 0.0));
            b.box_part(2.55, 0.12, 11.02, Color::srgb(0.95, 0.45, 0.05), Vec3::new(0.0, 1.05, 0.0));
            b.box_part(2.52, 0.5, 11.01, Color::srgb(0.12, 0.12, 0.14), Vec3::new(0.0, 0.75, 0.0));
            // glass
            b.box_part(2.3, 0.85, 0.1, Color::srgba(0.05, 0.08, 0.1, 0.92), Vec3::new(0.0, 2.5, 5.51));
            b.box_part(2.4, 0.7, 8.6, Color::srgba(0.08, 0.1, 0.12, 0.92), Vec3::new(0.0, 2.55, 0.0));
            // roof + AC unit
            b.box_part(2.3, 0.18, 10.5, Color::srgb(0.85, 0.85, 0.82), Vec3::new(0.0, 3.68, 0.0));
            b.box_part(1.9, 0.3, 3.2, Color::srgb(0.75, 0.77, 0.78), Vec3::new(0.0, 3.9, 0.6));
            // bumpers, mirrors, destination board
            b.box_part(2.56, 0.4, 0.3, Color::srgb(0.16, 0.16, 0.18), Vec3::new(0.0, 0.62, 5.45));
            b.box_part(2.56, 0.4, 0.3, Color::srgb(0.16, 0.16, 0.18), Vec3::new(0.0, 0.62, -5.45));
            b.box_part(0.08, 0.5, 0.1, Color::srgb(0.1, 0.1, 0.1), Vec3::new(-1.36, 2.6, 5.2));
            b.box_part(0.08, 0.5, 0.1, Color::srgb(0.1, 0.1, 0.1), Vec3::new(1.36, 2.6, 5.2));
            b.box_part(1.6, 0.28, 0.06, Color::srgb(0.75, 0.18, 0.1), Vec3::new(0.0, 3.3, 5.52));
            // lights
            b.glow_part(0.34, 0.18, 0.08, Color::srgb(1.0, 0.95, 0.7), LinearRgba::rgb(1.0, 0.93, 0.6) * 8.0, Vec3::new(-0.85, 0.85, 5.5));
            b.glow_part(0.34, 0.18, 0.08, Color::srgb(1.0, 0.95, 0.7), LinearRgba::rgb(1.0, 0.93, 0.6) * 8.0, Vec3::new(0.85, 0.85, 5.5));
            b.glow_part(0.3, 0.16, 0.08, Color::srgb(0.7, 0.05, 0.05), LinearRgba::rgb(0.6, 0.02, 0.02) * 2.5, Vec3::new(-0.9, 0.9, -5.52));
            b.glow_part(0.3, 0.16, 0.08, Color::srgb(0.7, 0.05, 0.05), LinearRgba::rgb(0.6, 0.02, 0.02) * 2.5, Vec3::new(0.9, 0.9, -5.52));
        });
    let wx = 1.15;
    let wz = 3.9;
    spawn_wheel_set(
        &mut e,
        meshes,
        materials,
        bus_assets,
        &[
            (Vec3::new(-wx, 0.55, wz), 0.55, true),
            (Vec3::new(wx, 0.55, wz), 0.55, true),
            (Vec3::new(-wx, 0.55, -wz), 0.55, false),
            (Vec3::new(wx, 0.55, -wz), 0.55, false),
        ],
    );
}

fn spawn_wheel_set(
    e: &mut EntityCommands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    bus_assets: &mut BusAssets,
    wheels: &[(Vec3, f32, bool)],
) {
    for (pos, radius, steered) in wheels {
        let tire = meshes.add(Mesh::from(Cylinder::new(*radius, 0.35)));
        bus_assets.mesh_handles.push(tire.clone());
        let tire_mat = materials.add(StandardMaterial {
            base_color: Color::srgb(0.06, 0.06, 0.07),
            ..default()
        });
        bus_assets.material_handles.push(tire_mat.clone());
        let hub = meshes.add(Mesh::from(Cylinder::new(radius * 0.55, 0.37)));
        bus_assets.mesh_handles.push(hub.clone());
        let hub_mat = materials.add(StandardMaterial {
            base_color: Color::srgb(0.72, 0.74, 0.78),
            metallic: 0.8,
            perceptual_roughness: 0.3,
            ..default()
        });
        bus_assets.material_handles.push(hub_mat.clone());

        // axle axis = local X; spin and steer are applied by the physics system
        e.with_children(|w| {
            w.spawn((
                Wheel {
                    steered: *steered,
                    radius: *radius,
                    spin: 0.0,
                },
                Transform {
                    translation: *pos,
                    rotation: Quat::from_rotation_z(FRAC_PI_2),
                    ..default()
                },
                Visibility::default(),
                InheritedVisibility::default(),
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

// --- pack bus ---------------------------------------------------------------

fn build_pack_bus(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    images: &mut Assets<Image>,
    loaded: &LoadedPack,
    bus_assets: &mut BusAssets,
) {
    bus_assets.is_pack_bus = true;
    let bus = loaded.bus.as_ref().expect("checked by caller");
    let def = &bus.def;

    let mut root = commands.spawn((
        BusRoot,
        BusSpec {
            max_speed: def.max_speed_kmh.max(20.0) / 3.6,
            reverse_speed: 12.0 / 3.6,
            length: def.dims.length,
            width: def.dims.width,
            height: def.dims.height,
            center_offset: def.dims.center.into(),
        },
        Transform {
            translation: Vec3::new(2.25, 0.0, 30.0),
            rotation: Quat::from_rotation_y(PI),
            ..default()
        },
        Visibility::default(),
        InheritedVisibility::default(),
    ));
    root.with_children(|r| {
            for part in &bus.parts {
                let Some(mesh_handle) = loaded
                    .file(&part.mesh)
                    .and_then(|b| parse_bmsh(b))
                    .map(|m| meshes.add(m))
                else {
                    continue;
                };
                bus_assets.mesh_handles.push(mesh_handle.clone());

                let material = match &part.texture {
                    Some(tex_name) => match loaded.file(tex_name).and_then(|b| png_image(b)) {
                        Some(image) => {
                            let ih = images.add(image);
                            bus_assets.image_handles.push(ih.clone());
                            StandardMaterial {
                                base_color_texture: Some(ih),
                                base_color: Color::WHITE,
                                perceptual_roughness: 0.62,
                                ..default()
                            }
                        }
                        None => colored(part.color),
                    },
                    None => colored(part.color),
                };
                let mat_handle = materials.add(material);
                bus_assets.material_handles.push(mat_handle.clone());

                r.spawn(PbrBundle {
                    mesh: mesh_handle,
                    material: mat_handle,
                    transform: part
                        .transform
                        .as_ref()
                        .map(|t| t.to_transform())
                        .unwrap_or_default(),
                    ..default()
                });
            }
    });

    // wheels: pack definition, or estimated from the body dims
    if def.wheels.is_empty() {
        let wz = def.dims.length * 0.31;
        let wx = (def.dims.width * 0.5 - 0.15).max(0.8);
        let radius = (def.dims.height * 0.14).clamp(0.4, 0.62);
        spawn_wheel_set(
            &mut root,
            meshes,
            materials,
            bus_assets,
            &[
                (Vec3::new(-wx, radius, wz), radius, true),
                (Vec3::new(wx, radius, wz), radius, true),
                (Vec3::new(-wx, radius, -wz), radius, false),
                (Vec3::new(wx, radius, -wz), radius, false),
            ],
        );
    } else {
        let wheels: Vec<(Vec3, f32, bool)> = def
            .wheels
            .iter()
            .map(|w| (Vec3::from(w.pos), w.radius, w.steered))
            .collect();
        spawn_wheel_set(&mut root, meshes, materials, bus_assets, &wheels);
    }
}

fn colored(color: Option<[f32; 4]>) -> StandardMaterial {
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

// --- driving physics ----------------------------------------------------------

pub fn drive_bus(
    time: Res<Time>,
    keys: Res<ButtonInput<KeyCode>>,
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

    // grass off the road limits speed
    if transform.translation.x.abs() > crate::road::ROAD_HALF + crate::road::SHOULDER {
        let gl = 42.0 / 3.6;
        if state.speed > gl {
            state.speed -= 6.0 * dt;
        }
    }

    let yaw_rate = state.steer
        * (1.35 - (state.speed.abs() / spec.max_speed) * 0.75).max(0.35)
        * (state.speed.abs() / 4.5).clamp(0.0, 1.0);
    state.yaw -= yaw_rate * dt * state.speed.signum();
    transform.rotation = Quat::from_rotation_y(state.yaw);

    let dist = state.speed * dt;
    let fwd = transform.forward();
    transform.translation += fwd * dist;
    transform.translation.y = 0.0;
    state.distance += dist.abs();

    // ~4.5 km per liter
    state.fuel -= (dist.abs() / 4500.0) * 100.0;
    if state.fuel <= 0.0 {
        state.fuel = 0.0;
        if !state.dry_notified {
            state.dry_notified = true;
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

    KMH.store((state.speed * 3.6).abs().round() as u32, std::sync::atomic::Ordering::Relaxed);
}

pub fn reset_bus(mut q: Query<&mut Transform, With<BusRoot>>, mut state: ResMut<BusState>) {
    if let Ok(mut transform) = q.get_single_mut() {
        transform.translation = Vec3::new(2.25, 0.0, transform.translation.z);
        transform.rotation = Quat::from_rotation_y(PI);
        state.speed = 0.0;
        state.yaw = PI;
        state.steer = 0.0;
    }
}
