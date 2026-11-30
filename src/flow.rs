//! App orchestration: the plugin that owns the scene lifecycle.
//!
//! - `setup` (Startup): parse the pack, build bus + world, go to menu
//! - `watch_reload` (Update): JS pushed new pack files → request a rebuild
//! - `rebuild` (OnEnter(Reload)): despawn everything, rebuild from the new pack
//!
//! It also wires the ordered `SimSet` chain that the domain plugins
//! register their per-frame systems into.

use crate::prelude::*;
use crate::world::{build_world, Rng, WorldCtx};

/// Startup: parse the pushed pack (if any), build the bus and world from
/// their registries and enter the menu.
fn setup(
    mut commands: Commands,
    mut meshes: ResMut<Assets<Mesh>>,
    mut materials: ResMut<Assets<StandardMaterial>>,
    mut images: ResMut<Assets<Image>>,
    mut fonts: ResMut<Assets<bevy::text::Font>>,
    mut scene: ResMut<SceneAssets>,
    config: Res<GameConfig>,
    catalog: Res<crate::bus::BusCatalog>,
    selection: Res<crate::bus::BusSelection>,
    mut next: ResMut<NextState<GameState>>,
) {
    let t0 = bevy::utils::Instant::now();
    dlog!("[flow] setup start");
    commands.insert_resource(load_ui_font(&mut fonts));

    let loaded = crate::pack::parse_pack();
    crate::announce_bus(&loaded);

    // fresh run state (money from config, full tank)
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
        &config,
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
fn rebuild(
    mut commands: Commands,
    mut meshes: ResMut<Assets<Mesh>>,
    mut materials: ResMut<Assets<StandardMaterial>>,
    mut images: ResMut<Assets<Image>>,
    mut fonts: ResMut<Assets<bevy::text::Font>>,
    mut scene: ResMut<SceneAssets>,
    config: Res<GameConfig>,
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
        &config,
        &catalog,
        &selection,
        &loaded,
    );

    commands.insert_resource(PackResource(loaded));
    next.set(GameState::Menu);
    dlog!("[flow] rebuild done in {} ms", t0.elapsed().as_millis());
}

/// Shared by setup + rebuild: build the bus (catalog/pack) then the world
/// features, both through their registries.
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

    let mut rng = Rng(0x1234_5678);
    let mut world_ctx = WorldCtx {
        commands,
        meshes,
        materials,
        images,
        config,
        pack: loaded.as_ref(),
        assets: scene,
        rng: &mut rng,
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
