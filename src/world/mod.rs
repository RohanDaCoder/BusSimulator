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

/// One real halte stop zone, at the position the game's map places it.
#[derive(Component)]
pub struct StopZone {
    pub index: usize,
}

/// One real SPBU (fuel station) zone from the map.
#[derive(Component)]
pub struct RefuelZone;

/// A moving AI traffic car using a pack-provided model. It lives in the
/// bus' road frame: `along` is the signed distance ahead of the player and
/// `lane` the lateral offset, so on a real curving map traffic follows the
/// same road the player drives.
#[derive(Component)]
pub struct TrafficCar {
    /// +1 same direction, -1 oncoming
    pub dir: f32,
    /// cruise speed along the road (m/s)
    pub speed: f32,
    /// lateral offset from the road center (m, right of the bus)
    pub lane: f32,
    /// signed distance ahead of the bus along the road (m)
    pub along: f32,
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

/// Traffic cars drive in the bus' road frame (SimSet::Traffic): each holds a
/// lane offset and an ahead/behind distance relative to the player, so on a
/// real map they follow the same road the player drives and are recycled
/// once they fall too far ahead or behind.
#[allow(clippy::type_complexity)]
pub fn update_traffic(
    time: Res<Time>,
    state: Res<BusState>,
    pack: Res<PackResource>,
    bus_q: Query<&Transform, With<BusRoot>>,
    mut cars: Query<(&mut Transform, &mut TrafficCar), Without<BusRoot>>,
) {
    let Ok(bus) = bus_q.get_single() else { return };
    let dt = time.delta_seconds();
    let fwd = bus.forward();
    let right = bus.right();
    let ground = |x: f32, z: f32| {
        pack.0
            .as_ref()
            .and_then(|p| p.ground_height(x, z))
            .unwrap_or(bus.translation.y)
    };
    for (mut t, mut car) in &mut cars {
        let rel = car.speed * car.dir - state.speed;
        car.along += rel * dt;
        if car.along > 260.0 {
            car.along -= 520.0;
        } else if car.along < -260.0 {
            car.along += 520.0;
        }
        let pos = bus.translation + fwd * car.along + right * car.lane;
        let heading = if car.dir > 0.0 { fwd } else { -fwd };
        t.translation = pos;
        t.translation.y = ground(pos.x, pos.z) + 0.55;
        t.rotation = Quat::from_rotation_y(heading.x.atan2(heading.z));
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
        let stopped = d < 9.5 && state.speed.abs() < 0.6;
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
