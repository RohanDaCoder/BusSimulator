//! The world domain: everything static the player drives through. Each
//! piece (ground, road, stops, trees, traffic, mountains, sky) is a
//! [`WorldFeature`] object in [`default_features`]; building the world =
//! running the enabled features in order. Adding scenery = new file in
//! `features/` + one line in [`default_features`].
//!
//! Everything spawned here carries [`WorldMarker`] and its assets are
//! tracked in [`SceneAssets`], so a pack reload can drop the whole scene
//! and rebuild it from scratch.

pub mod features;

use crate::prelude::*;
use features::{GroundFeature, MountainsFeature, RoadFeature, SkyFeature, StopsFeature, TrafficFeature, TreesFeature};

/// Marker for everything that despawns on world rebuild / pack reload.
#[derive(Component)]
pub struct WorldMarker;

/// Static collider (tree, shelter post): XZ circle.
#[derive(Component)]
pub struct Solid {
    pub radius: f32,
}

/// A passenger waiting at a stop.
#[derive(Component)]
pub struct Passenger;

/// One halte stop zone.
#[derive(Component)]
pub struct StopZone {
    pub index: usize,
}

/// A moving AI traffic car.
#[derive(Component)]
pub struct TrafficCar {
    pub dir: f32,
    pub speed: f32,
}

/// Deterministic xorshift RNG so the world is identical every run.
pub struct Rng(pub u32);
impl Rng {
    pub fn next_f32(&mut self) -> f32 {
        self.0 ^= self.0 << 13;
        self.0 ^= self.0 >> 17;
        self.0 ^= self.0 << 5;
        (self.0 >> 8) as f32 / 16777216.0
    }
}

/// Everything a world feature receives when built.
pub struct WorldCtx<'c, 'w, 's, 'a> {
    pub commands: &'c mut Commands<'w, 's>,
    pub meshes: &'c mut Assets<Mesh>,
    pub materials: &'c mut Assets<StandardMaterial>,
    pub images: &'c mut Assets<Image>,
    pub config: &'c GameConfig,
    /// Current pack (None when driving without one).
    pub pack: Option<&'a LoadedPack>,
    pub assets: &'c mut SceneAssets,
    pub rng: &'c mut Rng,
}

impl<'c, 'w, 's, 'a> WorldCtx<'c, 'w, 's, 'a> {
    /// Pack-relative texture lookup: file bytes → decoded bevy Image.
    pub fn pack_texture(&mut self, name: &str) -> Option<Handle<Image>> {
        let img = self.pack.and_then(|p| p.file(name)).and_then(|b| crate::pack::png_image(b))?;
        let h = self.images.add(img);
        self.assets.image_handles.push(h.clone());
        Some(h)
    }

    /// Pack-relative mesh lookup: file bytes → parsed BMSH mesh.
    pub fn pack_mesh(&mut self, name: &str) -> Option<Handle<Mesh>> {
        let m = self.pack.and_then(|p| p.file(name)).and_then(|b| crate::pack::parse_bmsh(b))?;
        let h = self.meshes.add(m);
        self.assets.mesh_handles.push(h.clone());
        Some(h)
    }

    /// Register + track a material for later rebuild cleanup.
    pub fn add_material(&mut self, m: StandardMaterial) -> Handle<StandardMaterial> {
        let h = self.materials.add(m);
        self.assets.material_handles.push(h.clone());
        h
    }
}

/// One independent piece of world generation.
pub trait WorldFeature: Send + Sync {
    /// Registry id (debug overlay + toggles).
    fn id(&self) -> &'static str;
    /// Spawn the feature's entities/assets into the world.
    fn build(&self, ctx: &mut WorldCtx);
}

/// The registry: which world pieces exist and in which order they build.
/// This list is the whole integration surface for new scenery.
pub fn default_features(config: &GameConfig) -> Vec<Box<dyn WorldFeature>> {
    let f = &config.features;
    let mut v: Vec<Box<dyn WorldFeature>> = vec![Box::new(SkyFeature)]; // camera + light must exist
    if f.ground {
        v.push(Box::new(GroundFeature));
    }
    if f.road {
        v.push(Box::new(RoadFeature {
            markings: f.markings,
        }));
    }
    if f.stops {
        v.push(Box::new(StopsFeature));
    }
    if f.trees {
        v.push(Box::new(TreesFeature));
    }
    if f.mountains {
        v.push(Box::new(MountainsFeature));
    }
    if f.traffic {
        v.push(Box::new(TrafficFeature));
    }
    v
}

/// Run every enabled feature in registry order (debug-timed individually).
pub fn build_world(ctx: &mut WorldCtx) {
    let features = default_features(ctx.config);
    dlog!(
        "[world] building {} features: {}",
        features.len(),
        features.iter().map(|f| f.id()).collect::<Vec<_>>().join(", ")
    );
    for f in &features {
        let t0 = bevy::utils::Instant::now();
        f.build(ctx);
        dlog!("[world] feature '{}' done in {} ms", f.id(), t0.elapsed().as_millis());
    }
}

// ---------------------------------------------------------------------------
// shared mesh helpers
// ---------------------------------------------------------------------------

/// Simple cone (base ring on XZ, apex up), with normals + UVs.
pub fn cone_mesh(
    meshes: &mut Assets<Mesh>,
    radius: f32,
    height: f32,
    segments: usize,
) -> Handle<Mesh> {
    let mut m = Mesh::new(
        bevy::render::mesh::PrimitiveTopology::TriangleList,
        bevy::render::render_asset::RenderAssetUsages::default(),
    );
    let mut positions: Vec<[f32; 3]> = Vec::new();
    let mut normals: Vec<[f32; 3]> = Vec::new();
    let mut uvs: Vec<[f32; 2]> = Vec::new();
    let mut indices: Vec<u32> = Vec::new();
    let slope = radius / height;
    let ny = (slope * slope + 1.0).sqrt().recip();
    let nr = ny * slope;
    // apex
    positions.push([0.0, height * 0.5, 0.0]);
    normals.push([0.0, 1.0, 0.0]);
    uvs.push([0.5, 0.0]);
    // base ring
    for i in 0..=segments {
        let a = i as f32 / segments as f32 * std::f32::consts::TAU;
        let (s, c) = a.sin_cos();
        positions.push([c * radius, -height * 0.5, s * radius]);
        let l = (nr * nr + ny * ny).sqrt();
        normals.push([nr * c / l, ny / l, nr * s / l]);
        uvs.push([i as f32 / segments as f32, 1.0]);
    }
    for i in 1..=segments {
        indices.extend_from_slice(&[0u32, i as u32, i as u32 + 1]);
    }
    // base cap
    let base_center = positions.len() as u32;
    positions.push([0.0, -height * 0.5, 0.0]);
    normals.push([0.0, -1.0, 0.0]);
    uvs.push([0.5, 0.5]);
    for i in 1..=segments {
        let a = i as f32 / segments as f32 * std::f32::consts::TAU;
        let (s, c) = a.sin_cos();
        positions.push([c * radius, -height * 0.5, s * radius]);
        normals.push([0.0, -1.0, 0.0]);
        uvs.push([0.5 + 0.5 * c, 0.5 + 0.5 * s]);
    }
    for i in 1..=segments {
        indices.extend_from_slice(&[base_center, base_center + i as u32 + 1, base_center + i as u32]);
    }
    m.insert_attribute(Mesh::ATTRIBUTE_POSITION, positions);
    m.insert_attribute(Mesh::ATTRIBUTE_NORMAL, normals);
    m.insert_attribute(Mesh::ATTRIBUTE_UV_0, uvs);
    m.insert_indices(bevy::render::mesh::Indices::U32(indices));
    meshes.add(m)
}

/// Flat slab in the XZ plane (thin Cuboid — the custom quad mesh tripped a
/// magenta fallback on some renderers, so use a proven primitive).
pub fn slab(meshes: &mut Assets<Mesh>, w: f32, l: f32) -> Handle<Mesh> {
    meshes.add(Mesh::from(Cuboid::new(w, 0.1, l)))
}

// ---------------------------------------------------------------------------
// per-frame systems
// ---------------------------------------------------------------------------

/// Recycle traffic cars around the player bus (SimSet::Traffic).
pub fn update_traffic(
    time: Res<Time>,
    bus_q: Query<&Transform, With<BusRoot>>,
    mut cars: Query<(&mut Transform, &TrafficCar), Without<BusRoot>>,
) {
    let Ok(bus) = bus_q.get_single() else { return };
    let bz = bus.translation.z;
    let dt = time.delta_seconds();
    for (mut t, car) in &mut cars {
        t.translation.z += car.dir * car.speed * dt;
        if t.translation.z > bz + 240.0 {
            t.translation.z -= 480.0;
        }
        if t.translation.z < bz - 240.0 {
            t.translation.z += 480.0;
        }
    }
}

/// Circle collision of the bus nose against static Solid entities
/// (SimSet::Collisions).
pub fn check_collisions(
    config: Res<GameConfig>,
    bus_q: Query<(&Transform, &BusSpec), With<BusRoot>>,
    solids: Query<(&GlobalTransform, &Solid), Without<BusRoot>>,
    mut state: ResMut<BusState>,
    mut toasts: EventWriter<Toast>,
) {
    let Ok((bus_t, spec)) = bus_q.get_single() else { return };
    if state.speed.abs() < 0.5 {
        return;
    }
    let p = bus_t.translation + bus_t.forward() * (spec.length * 0.45);
    for (g, solid) in &solids {
        if solid.radius <= 0.0 {
            continue;
        }
        let q = g.translation();
        let dx = q.x - p.x;
        let dz = q.z - p.z;
        let r = solid.radius + 2.2;
        if dx * dx + dz * dz < r * r {
            state.crashes += 1;
            state.speed = -(state.speed.abs().min(2.0) + 1.0);
            state.money = (state.money - config.crash_cost).max(0);
            dlog!(
                "[sim] crash #{} at ({:.1}, {:.1}) — {} Rp",
                state.crashes,
                p.x,
                p.z,
                config.crash_cost
            );
            toasts.send(Toast(format!("CRASH! Biaya perbaikan Rp {}", config.crash_cost)));
            return;
        }
    }
}

/// Board passengers at the active halte stop (SimSet::Stops).
pub fn serve_stops(
    time: Res<Time>,
    config: Res<GameConfig>,
    pack: Res<PackResource>,
    bus_q: Query<&Transform, With<BusRoot>>,
    stops: Query<(&StopZone, &GlobalTransform, &Children)>,
    mut passengers: Query<&mut Visibility, With<Passenger>>,
    mut state: ResMut<BusState>,
    mut toasts: EventWriter<Toast>,
) {
    let Ok(bus) = bus_q.get_single() else { return };
    let dt = time.delta_seconds();
    let stop_name = |i: usize| {
        pack.0
            .as_ref()
            .map(|lp| lp.stop_name(i))
            .unwrap_or_else(|| format!("Halte {}", i + 1))
    };

    for (zone, gt, children) in &stops {
        if zone.index != state.next_stop {
            continue;
        }
        let dz = (gt.translation().z - bus.translation.z).abs();
        let dx = (gt.translation().x - bus.translation.x).abs();
        let stopped = dz < 9.0 && dx < 4.5 && state.speed.abs() < 0.6;

        if stopped && state.dwell <= 0.0 {
            state.dwell = 1.1;
            let waiting = children
                .iter()
                .filter(|c| passengers.get(**c).is_ok())
                .count()
                .max(1) as u32;
            state.pending_board = waiting;
        }
        if state.dwell > 0.0 {
            state.dwell -= dt;
            if state.dwell <= 0.0 {
                let n = state.pending_board.min(config.board_batch);
                state.passengers += n;
                state.money += config.fare * n as i64;
                state.fuel = 100.0;
                state.dry_notified = false;
                dlog!(
                    "[sim] stop #{} served: +{} pax, +{} Rp, refuel",
                    zone.index,
                    n,
                    config.fare * n as i64
                );
                toasts.send(Toast(format!(
                    "+Rp {} ({} penumpang) — {}",
                    (config.fare * n as i64),
                    n,
                    stop_name(zone.index)
                )));
                // boarded passengers disappear
                for c in children.iter() {
                    if let Ok(mut v) = passengers.get_mut(*c) {
                        *v = Visibility::Hidden;
                    }
                }
                state.next_stop += 1;
                if state.next_stop >= config.stop_count {
                    state.next_stop = 0;
                    dlog!("[sim] all stops served — route restarted");
                    toasts.send(Toast("Semua halte terlayani! Rute dimulai ulang.".into()));
                }
            }
        }
    }
}

// ---------------------------------------------------------------------------
// plugin
// ---------------------------------------------------------------------------

/// Wires the world systems into the app. Entity spawning itself happens
/// through `build_world` from the flow plugin (setup + reload).
pub struct WorldPlugin;

impl Plugin for WorldPlugin {
    fn build(&self, app: &mut App) {
        app.add_systems(
            Update,
            (
                update_traffic.in_set(crate::state::SimSet::Traffic),
                check_collisions.in_set(crate::state::SimSet::Collisions),
                serve_stops.in_set(crate::state::SimSet::Stops),
            )
                .run_if(in_state(GameState::Drive)),
        );
    }
}
