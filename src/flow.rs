//! App orchestration: the plugin that owns the scene lifecycle.
//!
//! - `setup` (Startup): parse the pack, apply its gameplay values, build the
//!   bus + world from the pack, go to menu
//! - `watch_reload` (Update): JS pushed new pack files → request a rebuild
//! - `rebuild` (OnEnter(Reload)): despawn everything, rebuild from the new pack
//!
//! Without a pack the engine builds nothing (reVC model): no bus, no map.
//!
//! It also wires the ordered `SimSet` chain that the domain plugins
//! register their per-frame systems into.

use crate::prelude::*;
use crate::world::{build_world, WorldCtx};

/// Apply pack values (gameplay + spawn point) right after parsing.
fn apply_pack_side(
    commands: &mut Commands,
    config: &mut GameConfig,
    loaded: &Option<LoadedPack>,
) {
    let Some(pack) = loaded.as_ref() else {
        return;
    };
    if let Some(g) = &pack.gameplay {
        config.apply_pack(g);
    }
    if let Some(sp) = &pack.map.spawn {
        let quat = Quat::from_xyzw(sp.rot[0], -sp.rot[1], -sp.rot[2], sp.rot[3]);
        // yaw-only extraction (the engine flattens pitch/roll)
        let yaw = 2.0 * quat.y.atan2(quat.w);
        commands.insert_resource(crate::bus::SpawnPoint {
            translation: Vec3::new(-sp.pos[0], sp.pos[1], sp.pos[2]),
            yaw,
        });
    } else {
        commands.insert_resource(crate::bus::SpawnPoint {
            translation: config.bus_start,
            yaw: std::f32::consts::PI,
        });
    }
}

/// Startup: parse the pushed pack (if any), build the bus and world from
/// the pack and enter the menu.
#[allow(clippy::type_complexity)]
fn setup(
    mut commands: Commands,
    mut meshes: ResMut<Assets<Mesh>>,
    mut materials: ResMut<Assets<StandardMaterial>>,
    mut images: ResMut<Assets<Image>>,
    mut fonts: ResMut<Assets<bevy::text::Font>>,
    mut scene: ResMut<SceneAssets>,
    mut config: ResMut<GameConfig>,
    catalog: Res<crate::bus::BusCatalog>,
    selection: Res<crate::bus::BusSelection>,
    mut next: ResMut<NextState<GameState>>,
) {
    let t0 = bevy::utils::Instant::now();
    dlog!("[flow] setup start");
    commands.insert_resource(load_ui_font(&mut fonts));

    let loaded = crate::pack::parse_pack();
    crate::announce_bus(&loaded);
    apply_pack_side(&mut commands, &mut config, &loaded);

    // fresh run state (money from the pack's gameplay when present)
    commands.insert_resource(BusState {
        money: config.start_money,
        ..default()
    });

    build_scene(
        &mut commands,
        &mut meshes,
        &mut materials,
        &mut images,
        &mut scene,
        &mut config,
        &catalog,
        &selection,
        &loaded,
    );

    commands.insert_resource(PackResource(loaded));
    next.set(GameState::Menu);
    dlog!("[flow] setup done in {} ms", t0.elapsed().as_millis());
}

/// Rebuild everything from the currently pushed pack files (menu-time
/// upload / ?url= application).
#[allow(clippy::type_complexity)]
fn rebuild(
    mut commands: Commands,
    mut meshes: ResMut<Assets<Mesh>>,
    mut materials: ResMut<Assets<StandardMaterial>>,
    mut images: ResMut<Assets<Image>>,
    mut fonts: ResMut<Assets<bevy::text::Font>>,
    mut scene: ResMut<SceneAssets>,
    mut config: ResMut<GameConfig>,
    catalog: Res<crate::bus::BusCatalog>,
    selection: Res<crate::bus::BusSelection>,
    world_q: Query<Entity, With<WorldMarker>>,
    bus_q: Query<Entity, With<BusRoot>>,
    mut next: ResMut<NextState<GameState>>,
) {
    let t0 = bevy::utils::Instant::now();
    dlog!("[flow] rebuild start — despawning old scene");
    for e in &world_q {
        commands.entity(e).despawn_recursive();
    }
    for e in &bus_q {
        commands.entity(e).despawn_recursive();
    }
    scene.drop_all(&mut meshes, &mut materials, &mut images);
    commands.insert_resource(load_ui_font(&mut fonts));

    let loaded = crate::pack::parse_pack();
    crate::announce_bus(&loaded);
    apply_pack_side(&mut commands, &mut config, &loaded);

    // fresh run state for the new scene
    commands.insert_resource(BusState {
        money: config.start_money,
        ..default()
    });

    build_scene(
        &mut commands,
        &mut meshes,
        &mut materials,
        &mut images,
        &mut scene,
        &mut config,
        &catalog,
        &selection,
        &loaded,
    );

    commands.insert_resource(PackResource(loaded));
    next.set(GameState::Menu);
    dlog!("[flow] rebuild done in {} ms", t0.elapsed().as_millis());
}

/// Shared by setup + rebuild: build the bus then the world, both through
/// their registries. Everything (or nothing) comes from the pack.
#[allow(clippy::too_many_arguments)]
fn build_scene(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    images: &mut Assets<Image>,
    scene: &mut SceneAssets,
    config: &GameConfig,
    catalog: &crate::bus::BusCatalog,
    selection: &crate::bus::BusSelection,
    loaded: &Option<LoadedPack>,
) {
    let mut bus_ctx = crate::bus::BusCtx {
        commands,
        meshes,
        materials,
        images,
        config,
        assets: scene,
    };
    crate::bus::build(&mut bus_ctx, catalog, selection, loaded);

    let mut world_ctx = WorldCtx {
        commands,
        meshes,
        materials,
        images,
        config,
        pack: loaded.as_ref(),
        assets: scene,
    };
    build_world(&mut world_ctx);
}

/// JS pushed new pack files and wants them applied → enter Reload.
fn watch_reload(mut next: ResMut<NextState<GameState>>, state: Res<State<GameState>>) {
    if crate::pack::RELOAD_REQUESTED.swap(false, std::sync::atomic::Ordering::SeqCst)
        && state.get() != &GameState::Reload
    {
        next.set(GameState::Reload);
    }
}

pub struct FlowPlugin;

impl Plugin for FlowPlugin {
    fn build(&self, app: &mut App) {
        app.init_resource::<SceneAssets>()
            // ordered simulation chain: physics → traffic → collisions →
            // stops → camera → hud → input
            .configure_sets(
                Update,
                (
                    crate::state::SimSet::Drive,
                    crate::state::SimSet::Traffic,
                    crate::state::SimSet::Collisions,
                    crate::state::SimSet::Stops,
                    crate::state::SimSet::Camera,
                    crate::state::SimSet::Hud,
                    crate::state::SimSet::Input,
                )
                    .chain()
                    .run_if(in_state(GameState::Drive)),
            )
            .add_systems(Startup, setup)
            .add_systems(Update, watch_reload)
            .add_systems(OnEnter(GameState::Reload), rebuild);
    }
}
