//! The world domain: everything static the player drives through, built from
//! the pack's REAL map scene (see `features/pack_scene.rs`).
//!
//! The engine ships no scenery of its own (reVC model): terrain, roads,
//! vegetation, buildings and halte positions all come from the loaded pack.
//! Sky/light is engine infrastructure (colors taken from the pack when
//! present). Everything spawned here carries [`WorldMarker`] and its assets
//! are tracked in [`SceneAssets`], so a pack reload can drop the whole scene
//! and rebuild it from scratch.

pub mod features;

use features::{PackSceneFeature, SkyFeature};
use crate::prelude::*;
use crate::dlog;
use std::collections::HashSet;

/// Marker for everything that despawns on world rebuild / pack reload.
#[derive(Component)]
pub struct WorldMarker;

/// Static collider (tree, shelter post, building): XZ circle.
#[derive(Component)]
pub struct Solid {
    pub radius: f32,
}

/// A passenger waiting at a halte.
#[derive(Component)]
pub struct Passenger;

/// One real halte stop zone, at the position the game's map places it. The
/// boarding radius is the game's own stop-zone collider (see pack_scene).
#[derive(Component)]
pub struct StopZone {
    pub index: usize,
    /// how close the bus must get to board (m)
    pub radius: f32,
}

/// One real SPBU (fuel station) zone from the map.
#[derive(Component)]
pub struct RefuelZone;

/// A moving AI traffic car using a pack-provided model. Cars live in WORLD
/// space (their own `Transform`): each frame `update_traffic` steers them
/// along the map's road network ([`RoadNetwork`]) and recycles the ones the
/// player left far behind — nothing about them is anchored to the camera or
/// the bus.
#[derive(Component)]
pub struct TrafficCar {
    /// cruise speed (m/s)
    pub speed: f32,
    /// lateral offset LEFT of the heading (m) — Indonesia drives on the left
    pub lane: f32,
    /// current heading in world space (radians; forward = (sin, cos))
    pub heading: f32,
    /// seconds since the car last saw road markers (lost → recycle)
    pub lost: f32,
}

/// The map's road network, traced from the pack's own roadside markers
/// (fences, cracks, route signs — the same anchors the game's halte route
/// uses). Built from scene instances by `pack_scene` at world build; traffic
/// cars sample it to steer along real roads. A marker's yaw is the road
/// direction there (ambiguous by 180° — resolved toward a reference).
#[derive(Resource, Default, Clone)]
pub struct RoadNetwork {
    /// (engine x, engine z, road yaw) per roadside marker
    pts: Vec<(f32, f32, f32)>,
    /// uniform grid over `pts`: cell key -> marker indexes
    grid: std::collections::HashMap<(i32, i32), Vec<u32>>,
    /// grid cell size in meters
    cell: f32,
}

/// Is this scene instance a roadside marker that traces the road network?
/// Mirrors the packer's ROAD_MARKER_RE.
pub fn is_road_marker(name: &str) -> bool {
    let n = name.to_ascii_lowercase();
    n.contains("roadfence")
        || n.contains("roadcrack")
        || n.contains("signrute")
        || n.contains("signpertigaan")
        || n.contains("barikade")
}

/// Shortest-path angle interpolation.
fn lerp_angle(a: f32, b: f32, t: f32) -> f32 {
    let d = (b - a + std::f32::consts::PI).rem_euclid(std::f32::consts::TAU)
        - std::f32::consts::PI;
    a + d * t
}

/// Tiny LCG for traffic respawn jitter (the engine has no `rand` dep).
static TRAFFIC_RNG: std::sync::atomic::AtomicU64 =
    std::sync::atomic::AtomicU64::new(0x9E37_79B9_7F4A_7C15);
fn traffic_rand() -> f32 {
    use std::sync::atomic::Ordering;
    let s = TRAFFIC_RNG.fetch_add(0x9E37_79B9_7F4A_7C15, Ordering::Relaxed);
    let s = s
        .wrapping_mul(6364136223846793005)
        .wrapping_add(1442695040888963407);
    (s >> 33) as f32 / u32::MAX as f32
}

impl RoadNetwork {
    /// Grid a set of (x, z, yaw) road markers for fast neighborhood queries.
    pub fn from_markers(pts: Vec<(f32, f32, f32)>) -> Self {
        let cell = 16.0;
        let mut grid: std::collections::HashMap<(i32, i32), Vec<u32>> =
            std::collections::HashMap::new();
        for (i, &(x, z, _)) in pts.iter().enumerate() {
            grid.entry((x.div_euclid(cell) as i32, z.div_euclid(cell) as i32))
                .or_default()
                .push(i as u32);
        }
        Self { pts, grid, cell }
    }

    pub fn len(&self) -> usize {
        self.pts.len()
    }

    pub fn is_empty(&self) -> bool {
        self.pts.is_empty()
    }

    /// Is any road marker within `r` of (x, z)? Used at build time to test
    /// whether a big collider's circle reaches the road corridor.
    pub fn near_marker(&self, x: f32, z: f32, r: f32) -> bool {
        let r2 = r * r;
        for gx in ((x - r).div_euclid(self.cell) as i32)..=((x + r).div_euclid(self.cell) as i32)
        {
            for gz in ((z - r).div_euclid(self.cell) as i32)
                ..=((z + r).div_euclid(self.cell) as i32)
            {
                for &i in self.grid.get(&(gx, gz)).into_iter().flatten() {
                    let (mx, mz, _) = self.pts[i as usize];
                    if (mx - x) * (mx - x) + (mz - z) * (mz - z) <= r2 {
                        return true;
                    }
                }
            }
        }
        false
    }

    /// Sample the road around (x, z): the centroid of nearby markers, the
    /// road heading there (marker yaws resolved toward `ref_yaw`, so the
    /// 180° ambiguity of a fence line never flips the result) and how many
    /// markers were found. `None` when no marker is in range.
    pub fn sample(&self, x: f32, z: f32, radius: f32, ref_yaw: f32) -> Option<(Vec2, f32, u32)> {
        let r2 = radius * radius;
        let lo = ((x - radius).div_euclid(self.cell) as i32)
            ..=((x + radius).div_euclid(self.cell) as i32);
        let lz = ((z - radius).div_euclid(self.cell) as i32)
            ..=((z + radius).div_euclid(self.cell) as i32);
        let mut cx = 0.0;
        let mut cz = 0.0;
        let mut sy = 0.0;
        let mut cy = 0.0;
        let mut n = 0u32;
        for gx in lo {
            for gz in lz.clone() {
                for &i in self.grid.get(&(gx, gz)).into_iter().flatten() {
                    let (mx, mz, myaw) = self.pts[i as usize];
                    let dx = mx - x;
                    let dz = mz - z;
                    if dx * dx + dz * dz > r2 {
                        continue;
                    }
                    cx += mx;
                    cz += mz;
                    // resolve the fence's 180° ambiguity toward the reference:
                    // the road direction there equals the marker yaw or its
                    // opposite, whichever points the same way as `ref_yaw`
                    let delta =
                        (myaw - ref_yaw + std::f32::consts::PI).rem_euclid(std::f32::consts::TAU)
                            - std::f32::consts::PI;
                    let resolved = if delta.abs() > std::f32::consts::FRAC_PI_2 {
                        myaw + std::f32::consts::PI
                    } else {
                        myaw
                    };
                    sy += resolved.sin();
                    cy += resolved.cos();
                    n += 1;
                }
            }
        }
        if n == 0 {
            return None;
        }
        let heading = sy.atan2(cy);
        Some((Vec2::new(cx / n as f32, cz / n as f32), heading, n))
    }

    /// A fresh world-space spawn point for a recycled traffic car: a spot on
    /// the road 90–240 m from the bus, heading with or against the bus's own
    /// direction. `None` when the map has no road near either candidate.
    pub fn respawn(&self, bus: Vec2, bus_yaw: f32) -> Option<((f32, f32), f32)> {
        let pick = |center: Vec2, heading: f32| -> ((f32, f32), f32) {
            // with or against the road's (bus-resolved) direction, 50/50
            let h = if traffic_rand() < 0.5 {
                heading
            } else {
                heading + std::f32::consts::PI
            };
            // keep left: the lane offset is left of the car's own heading
            let d = Vec2::new(h.sin(), h.cos());
            let left = Vec2::new(d.y, -d.x);
            let lane = 2.4 + traffic_rand() * 0.9;
            let p = center + left * lane;
            ((p.x, p.y), h)
        };
        for _ in 0..10 {
            let ang = traffic_rand() * std::f32::consts::TAU;
            let dist = 90.0 + traffic_rand() * 150.0;
            let cand = bus + Vec2::new(ang.sin(), ang.cos()) * dist;
            if let Some((center, heading, n)) = self.sample(cand.x, cand.y, 26.0, bus_yaw) {
                if n >= 3 {
                    return Some(pick(center, heading));
                }
            }
        }
        // nothing off to the side: fall back to the road around the bus
        let (center, heading, _) = self.sample(bus.x, bus.y, 40.0, bus_yaw)?;
        Some(pick(center, heading))
    }
}

/// Haltes already served this run (indexes into the pack's halte list).
#[derive(Resource, Default, Debug)]
pub struct ServedHaltes(pub HashSet<usize>);

/// Everything a world feature receives when built.
pub struct WorldCtx<'c, 'w, 's, 'a> {
    pub commands: &'c mut Commands<'w, 's>,
    pub meshes: &'c mut Assets<Mesh>,
    pub materials: &'c mut Assets<StandardMaterial>,
    pub images: &'c mut Assets<Image>,
    pub config: &'c GameConfig,
    /// Current pack (None when no pack is loaded — nothing is built then).
    pub pack: Option<&'a LoadedPack>,
    pub assets: &'c mut SceneAssets,
}

impl<'c, 'w, 's, 'a> WorldCtx<'c, 'w, 's, 'a> {
    /// Pack-relative texture lookup: file bytes → decoded bevy Image.
    pub fn pack_texture(&mut self, name: &str) -> Option<Handle<Image>> {
        let img = self.pack.and_then(|p| p.file(name)).and_then(|b| crate::pack::decode_image(b))?;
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
    /// Registry id (debug overlay).
    fn id(&self) -> &'static str;
    /// Spawn the feature's entities/assets into the world.
    fn build(&self, ctx: &mut WorldCtx);
}

/// The registry: which world pieces exist and in which order they build.
/// Engine infrastructure (sky/light/camera) always builds; the map itself
/// only exists when the pack carries a scene.
pub fn default_features(_config: &GameConfig) -> Vec<Box<dyn WorldFeature>> {
    vec![
        Box::new(SkyFeature),     // engine infrastructure (colors from the pack)
        Box::new(PackSceneFeature), // the real map: no-op without a pack
    ]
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

/// Flat slab in the XZ plane (thin Cuboid — the custom quad mesh tripped a
/// magenta fallback on some renderers, so use a proven primitive).
pub fn slab(meshes: &mut Assets<Mesh>, w: f32, l: f32) -> Handle<Mesh> {
    meshes.add(Mesh::from(Cuboid::new(w, 0.1, l)))
}

// ---------------------------------------------------------------------------
// per-frame systems
// ---------------------------------------------------------------------------

/// Traffic cars live in WORLD space (SimSet::Traffic): each frame every car
/// samples the road network around itself, steers toward the local road
/// heading, eases into its left-hand lane and moves forward under its own
/// steam. Cars the player leaves ~300 m behind (or that run off the mapped
/// road) are recycled to a fresh road spot near the bus — so traffic drives
/// the map's real roads but never follows the camera.
#[allow(clippy::type_complexity)]
pub fn update_traffic(
    time: Res<Time>,
    pack: Res<PackResource>,
    net: Res<RoadNetwork>,
    bus_q: Query<&Transform, With<BusRoot>>,
    mut cars: Query<(&mut Transform, &mut TrafficCar), Without<BusRoot>>,
) {
    if net.is_empty() || cars.is_empty() {
        return;
    }
    let Ok(bus) = bus_q.get_single() else { return };
    let dt = time.delta_seconds().min(0.1);
    let bus_yaw = 2.0 * bus.rotation.y.atan2(bus.rotation.w);
    let bus_xz = bus.translation.xz();
    let ground = |x: f32, z: f32| {
        pack.0
            .as_ref()
            .and_then(|p| p.ground_height(x, z))
            .unwrap_or(0.0)
    };
    for (mut t, mut car) in &mut cars {
        let xz = t.translation.xz();
        // recycle: too far from the bus, or lost the road for too long
        if (xz - bus_xz).length_squared() > 300.0 * 300.0 || car.lost > 1.5 {
            if let Some((pos, heading)) = net.respawn(bus_xz, bus_yaw) {
                car.heading = heading;
                car.lost = 0.0;
                t.translation.x = pos.0;
                t.translation.z = pos.1;
            } else {
                // no road near the bus at all — park the car where it is
                // (out of sight) and try again next frame
                car.lost = 0.0;
                continue;
            }
        }
        // steer along the road: markers around the car set its heading and
        // pull it laterally into its lane
        if let Some((center, road_h, n)) = net.sample(t.translation.x, t.translation.z, 26.0, car.heading)
        {
            if n >= 2 {
                car.lost = 0.0;
                car.heading = lerp_angle(car.heading, road_h, (6.0 * dt).min(1.0));
                let d = Vec2::new(car.heading.sin(), car.heading.cos());
                let left = Vec2::new(d.y, -d.x);
                // lateral error only: distance off the lane line
                let err = (t.translation.xz() - center).dot(left) - car.lane;
                let k = (2.5 * dt).min(1.0);
                t.translation.x -= left.x * err * k;
                t.translation.z -= left.y * err * k;
            } else {
                car.lost += dt;
            }
        } else {
            // off the mapped road (parking lot, unmapped stretch): keep the
            // heading; a car without marker support for 1.5 s is recycled
            car.lost += dt;
        }
        // move forward under its own steam, in world space
        let d = Vec2::new(car.heading.sin(), car.heading.cos());
        t.translation.x += d.x * car.speed * dt;
        t.translation.z += d.y * car.speed * dt;
        t.translation.y = ground(t.translation.x, t.translation.z) + 0.05;
        t.rotation = Quat::from_rotation_y(car.heading);
    }
}

/// Circle collision of the bus nose against static Solid entities
/// (SimSet::Collisions). Solids are the pack's real props/trees/buildings.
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
    // the bus nose: local +Z is the model's front (the pack exports Unity
    // +Z as the engine's +Z), so the nose sits forward of the root
    let p = bus_t.translation + (bus_t.rotation * Vec3::Z) * (spec.length * 0.45);
    // signed velocity of the bus (m/s along the nose direction)
    let vel = bus_t.rotation * Vec3::Z * state.speed;
    for (g, solid) in &solids {
        if solid.radius <= 0.0 {
            continue;
        }
        let q = g.translation();
        let dx = q.x - p.x;
        let dz = q.z - p.z;
        let r = solid.radius + 2.2;
        if dx * dx + dz * dz < r * r {
            // only an actual impact: skip while the bounce already carries
            // the bus away from the obstacle (else one graze re-crashes
            // every frame and spams toasts)
            if vel.x * dx + vel.z * dz <= 0.0 {
                continue;
            }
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

/// Find the nearest unserved halte (the run's next stop). Distance is XZ
/// only — real halte props sit on platforms at their own elevation.
fn nearest_unserved_halte(
    bus: &Transform,
    haltes_q: &Query<(&StopZone, &GlobalTransform, &Children)>,
    served: &ServedHaltes,
) -> Option<usize> {
    let mut best: Option<(f32, usize)> = None;
    for (zone, gt, _) in haltes_q {
        if served.0.contains(&zone.index) {
            continue;
        }
        let dx = gt.translation().x - bus.translation.x;
        let dz = gt.translation().z - bus.translation.z;
        let d = (dx * dx + dz * dz).sqrt();
        if best.map(|(bd, _)| d < bd).unwrap_or(true) {
            best = Some((d, zone.index));
        }
    }
    best.map(|(_, i)| i)
}

/// Board passengers at real halte positions; refuel at real SPBU positions
/// (SimSet::Stops). The halte layout and stop names come straight from the
/// game's own map — the engine decides nothing about placement.
#[allow(clippy::too_many_arguments)]
pub fn serve_stops(
    time: Res<Time>,
    config: Res<GameConfig>,
    pack: Res<PackResource>,
    bus_q: Query<&Transform, With<BusRoot>>,
    stops: Query<(&StopZone, &GlobalTransform, &Children)>,
    spbu_q: Query<&GlobalTransform, (With<RefuelZone>, Without<StopZone>)>,
    mut passengers: Query<&mut Visibility, With<Passenger>>,
    mut served: ResMut<ServedHaltes>,
    mut state: ResMut<BusState>,
    mut toasts: EventWriter<Toast>,
) {
    let Ok(bus) = bus_q.get_single() else { return };
    let dt = time.delta_seconds();

    // which halte is the run's current target
    state.current_target = if state.dwell > 0.0 {
        state.current_target
    } else {
        nearest_unserved_halte(bus, &stops, &served)
    };
    let Some(target) = state.current_target else {
        state.dwell = 0.0;
        return;
    };

    for (zone, gt, children) in &stops {
        if zone.index != target || state.dwell > 0.0 {
            continue;
        }
        let dx = gt.translation().x - bus.translation.x;
        let dz = gt.translation().z - bus.translation.z;
        let d = (dx * dx + dz * dz).sqrt();
        let stopped = d < zone.radius && state.speed.abs() < 0.6;
        if stopped {
            state.dwell = 1.1;
            let waiting = children
                .iter()
                .filter(|c| passengers.get(**c).is_ok())
                .count()
                .max(1) as u32;
            state.pending_board = waiting;
            dlog!("[sim] stopping at halte #{} '{}' — {} waiting", zone.index, pack.0.as_ref().map(|p| p.halte_name(zone.index)).unwrap_or_default(), waiting);
        }
    }

    if state.dwell > 0.0 {
        state.dwell -= dt;
        if state.dwell <= 0.0 {
            let n = state.pending_board.min(config.board_batch);
            state.passengers += n;
            state.money += config.fare * n as i64;
            let name = pack
                .0
                .as_ref()
                .map(|p| p.halte_name(target))
                .unwrap_or_else(|| format!("Halte {}", target + 1));
            dlog!("[sim] halte #{} served: +{} pax, +{} Rp", target, n, config.fare * n as i64);
            toasts.send(Toast(format!("+Rp {} ({} penumpang) — {}", config.fare * n as i64, n, name)));
            // boarded passengers disappear
            for (zone, _, children) in &stops {
                if zone.index != target {
                    continue;
                }
                for c in children.iter() {
                    if let Ok(mut v) = passengers.get_mut(*c) {
                        *v = Visibility::Hidden;
                    }
                }
            }
            served.0.insert(target);
            if served.0.len() >= pack.0.as_ref().map(|p| p.map.haltes.len()).unwrap_or(0).max(1) {
                toasts.send(Toast("Semua halte terlayani! Rute dimulai ulang.".into()));
                served.0.clear();
                dlog!("[sim] all haltes served — route restarted");
            }
            state.current_target = None;
        }
    }

    // refuel at a real SPBU when stopped on one (XZ distance — same reason)
    for gt in &spbu_q {
        let dx = gt.translation().x - bus.translation.x;
        let dz = gt.translation().z - bus.translation.z;
        let d = (dx * dx + dz * dz).sqrt();
        if d < 8.0 && state.speed.abs() < 0.6 && state.fuel < 99.0 {
            let cost = config.spbu_refill_cost;
            if state.money >= cost {
                state.money -= cost;
                state.fuel = 100.0;
                state.dry_notified = false;
                dlog!("[sim] refuelled at SPBU for {} Rp", cost);
                toasts.send(Toast(format!("Isi bensin penuh — Rp {}", cost)));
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
        app.init_resource::<ServedHaltes>()
            .add_systems(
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
