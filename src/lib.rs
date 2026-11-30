//! Bus Simulator — Indonesian Roads (fan-made original web port).
//!
//! No copyrighted assets ship with this game. Players load their own
//! `.bspk` asset pack (built from their own Bussid XAPK via
//! `tools/bussid_pack.py`) through the web UI or `?url=<pack>`.

pub mod bus;
pub mod camera;
pub mod hud;
pub mod input;
pub mod pack;
pub mod road;

use bevy::prelude::*;
use input::GameState;
use pack::{LoadedPack, PackResource, RELOAD_REQUESTED, STATE_ID};

/// Embedded UI font (no external asset files; wasm has no fs).
const FONT_BYTES: &[u8] = include_bytes!("../assets/fonts/LiberationSans-Bold.ttf");

#[derive(Resource, Clone)]
pub struct UiFont(pub Handle<bevy::text::Font>);

fn load_ui_font(mut fonts: ResMut<Assets<bevy::text::Font>>) -> UiFont {
    let handle = fonts
        .add(bevy::text::Font::try_from_bytes(FONT_BYTES.to_vec()).expect("embedded font is valid"))
        .clone();
    UiFont(handle)
}

#[cfg(target_arch = "wasm32")]
mod js {
    use super::*;
    use std::sync::atomic::Ordering;
    use wasm_bindgen::prelude::*;

    static BUS_NAME: std::sync::Mutex<String> = std::sync::Mutex::new(String::new());

    /// Push one pack file (before boot or during the menu). Replace by name.
    #[wasm_bindgen]
    pub fn bussid_pack_file(name: String, data: Vec<u8>) {
        if let Ok(mut g) = pack::PACK_FILES.lock() {
            let v = g.get_or_insert_with(Vec::new);
            v.retain(|(n, _)| n != &name);
            v.push((name, data));
        }
    }

    /// Drop all pushed pack files.
    #[wasm_bindgen]
    pub fn bussid_pack_clear() {
        if let Ok(mut g) = pack::PACK_FILES.lock() {
            *g = None;
        }
    }

    /// Request applying the pushed pack; returns the file count.
    #[wasm_bindgen]
    pub fn bussid_pack_apply() -> u32 {
        let n = pack::PACK_FILES
            .lock()
            .ok()
            .and_then(|g| g.as_ref().map(|v| v.len() as u32))
            .unwrap_or(0);
        RELOAD_REQUESTED.store(true, Ordering::SeqCst);
        n
    }

    #[wasm_bindgen]
    pub fn bussid_engine_kmh() -> f32 {
        pack::KMH.load(Ordering::Relaxed) as f32
    }

    #[wasm_bindgen]
    pub fn bussid_state() -> u8 {
        STATE_ID.load(Ordering::Relaxed) as u8
    }

    #[wasm_bindgen]
    pub fn bussid_bus_name() -> String {
        BUS_NAME.lock().map(|s| s.clone()).unwrap_or_default()
    }

    pub fn set_bus_name(name: &str) {
        if let Ok(mut s) = BUS_NAME.lock() {
            *s = name.to_string();
        }
    }

    #[wasm_bindgen(start)]
    pub fn main() {
        launch();
    }
}

#[cfg(target_arch = "wasm32")]
fn set_bus_name(name: &str) {
    js::set_bus_name(name);
}

#[cfg(not(target_arch = "wasm32"))]
fn set_bus_name(_name: &str) {}

fn current_bus_name(loaded: &Option<LoadedPack>) -> String {
    loaded
        .as_ref()
        .map(|p| p.bus_name().to_string())
        .unwrap_or_else(|| "PROVINCIAL BUS (default)".to_string())
}

/// Startup: parse the pack, build the world and the bus, go to the menu.
fn setup(
    mut commands: Commands,
    mut meshes: ResMut<Assets<Mesh>>,
    mut materials: ResMut<Assets<StandardMaterial>>,
    mut images: ResMut<Assets<Image>>,
    mut fonts: ResMut<Assets<bevy::text::Font>>,
    mut bus_assets: ResMut<bus::BusAssets>,
    mut world_assets: ResMut<road::WorldAssets>,
    mut next: ResMut<NextState<GameState>>,
) {
    commands.insert_resource(load_ui_font(fonts));

    let loaded = pack::parse_pack();
    set_bus_name(&current_bus_name(&loaded));

    bus::build_bus(
        &mut commands,
        &mut meshes,
        &mut materials,
        &mut images,
        &loaded,
        &mut bus_assets,
    );
    road::build_world(
        &mut commands,
        &mut meshes,
        &mut materials,
        &mut images,
        &loaded,
        &mut world_assets,
    );
    commands.insert_resource(PackResource(loaded));
    next.set(GameState::Menu);
}

/// Rebuild everything from the currently pushed pack files (menu-time upload).
fn rebuild(
    mut commands: Commands,
    mut meshes: ResMut<Assets<Mesh>>,
    mut materials: ResMut<Assets<StandardMaterial>>,
    mut images: ResMut<Assets<Image>>,
    mut fonts: ResMut<Assets<bevy::text::Font>>,
    mut bus_assets: ResMut<bus::BusAssets>,
    mut world_assets: ResMut<road::WorldAssets>,
    world_q: Query<Entity, With<road::WorldMarker>>,
    bus_q: Query<Entity, With<bus::BusRoot>>,
    mut next: ResMut<NextState<GameState>>,
) {
    for e in &world_q {
        commands.entity(e).despawn_recursive();
    }
    for e in &bus_q {
        commands.entity(e).despawn_recursive();
    }
    drop_old_assets(&mut meshes, &mut materials, &mut images, &mut bus_assets, &mut world_assets);

    commands.insert_resource(load_ui_font(fonts));

    let loaded = pack::parse_pack();
    set_bus_name(&current_bus_name(&loaded));

    bus::build_bus(&mut commands, &mut meshes, &mut materials, &mut images, &loaded, &mut bus_assets);
    road::build_world(&mut commands, &mut meshes, &mut materials, &mut images, &loaded, &mut world_assets);
    commands.insert_resource(PackResource(loaded));
    next.set(GameState::Menu);
}

fn drop_old_assets(
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    images: &mut Assets<Image>,
    bus_assets: &mut bus::BusAssets,
    world_assets: &mut road::WorldAssets,
) {
    for h in bus_assets.mesh_handles.drain(..) {
        meshes.remove(h.id());
    }
    for h in bus_assets.image_handles.drain(..) {
        images.remove(h.id());
    }
    for h in bus_assets.material_handles.drain(..) {
        materials.remove(h.id());
    }
    for h in world_assets.mesh_handles.drain(..) {
        meshes.remove(h.id());
    }
    for h in world_assets.image_handles.drain(..) {
        images.remove(h.id());
    }
    for h in world_assets.material_handles.drain(..) {
        materials.remove(h.id());
    }
}

fn watch_reload(mut next: ResMut<NextState<GameState>>, state: Res<State<GameState>>) {
    if RELOAD_REQUESTED.swap(false, std::sync::atomic::Ordering::SeqCst)
        && state.get() != &GameState::Reload
    {
        next.set(GameState::Reload);
    }
}

fn enter_menu(mut commands: Commands, font: Res<UiFont>) {
    STATE_ID.store(1, std::sync::atomic::Ordering::SeqCst);
    hud::spawn_menu_ui(commands, font);
}

fn exit_menu(mut commands: Commands, q: Query<Entity, With<hud::MenuRoot>>) {
    for e in &q {
        commands.entity(e).despawn_recursive();
    }
}

fn enter_drive() {
    STATE_ID.store(2, std::sync::atomic::Ordering::SeqCst);
}

fn spawn_drive_hud(mut commands: Commands, font: Res<UiFont>) {
    hud::spawn_hud(commands, font);
}

fn exit_drive(mut commands: Commands, q: Query<Entity, With<hud::HudRoot>>) {
    for e in &q {
        commands.entity(e).despawn_recursive();
    }
}

pub fn launch() {
    App::new()
        .add_plugins(DefaultPlugins.set(WindowPlugin {
            primary_window: Some(Window {
                title: "Bus Simulator — Indonesian Roads".into(),
                resolution: (1280.0, 720.0).into(),
                ..default()
            }),
            ..default()
        }))
        .init_state::<GameState>()
        .init_resource::<bus::BusState>()
        .init_resource::<bus::BusAssets>()
        .init_resource::<road::WorldAssets>()
        .init_resource::<camera::CameraMode>()
        .init_resource::<hud::ToastQueue>()
        .add_event::<hud::Toast>()
        .add_systems(Startup, setup)
        .add_systems(Update, watch_reload)
        .add_systems(OnEnter(GameState::Menu), enter_menu)
        .add_systems(OnExit(GameState::Menu), exit_menu)
        .add_systems(Update, (hud::update_menu_status, input::menu_keys).run_if(in_state(GameState::Menu)))
        .add_systems(OnEnter(GameState::Drive), (enter_drive, spawn_drive_hud))
        .add_systems(OnExit(GameState::Drive), exit_drive)
        .add_systems(
            Update,
            (
                bus::drive_bus,
                road::update_traffic,
                road::check_collisions,
                road::serve_stops,
                camera::update_camera,
                hud::update_hud,
                input::drive_keys,
            )
                .chain()
                .run_if(in_state(GameState::Drive)),
        )
        .add_systems(OnEnter(GameState::Reload), rebuild)
        .run();
}
