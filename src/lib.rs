//! Bus Simulator Indonesia — web ENGINE (fan-made, reVC-style).
//!
//! The game here is ONLY an engine: it ships no maps, no buses, no
//! vegetation and no sounds. Everything comes from the player's own
//! `.bspk` pack (built from their own Bussid XAPK via tools/bussid_pack.py)
//! loaded through the web UI or `?url=<pack>`.
//!
//! Architecture: the game is a catalog of independent Bevy plugins (see
//! `launch()`); each domain owns its components, systems and lifecycle.
//! Content is plug & play through registries:
//! - [`bus::BusCatalog`] — bus registry (empty by default; packs fill it)
//! - [`world::default_features`] — world features (sky infra + pack scene)
//! - [`config::GameConfig`] — tunables; packs override via gameplay.json
//!
//! Debug mode: `?debug=1` or F3/F4 (see `debug.rs`).

pub mod assets;
pub mod bus;
pub mod camera;
pub mod config;
pub mod debug;
pub mod flow;
pub mod hud;
pub mod input;
pub mod pack;
pub mod prelude;
pub mod state;
pub mod world;

use prelude::*;

// ---------------------------------------------------------------------------
// JS bridge (wasm only)
// ---------------------------------------------------------------------------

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
        pack::RELOAD_REQUESTED.store(true, Ordering::SeqCst);
        n
    }

    #[wasm_bindgen]
    pub fn bussid_engine_kmh() -> f32 {
        pack::KMH.load(Ordering::Relaxed) as f32
    }

    #[wasm_bindgen]
    pub fn bussid_state() -> u8 {
        pack::STATE_ID.load(Ordering::Relaxed) as u8
    }

    #[wasm_bindgen]
    pub fn bussid_bus_name() -> String {
        BUS_NAME.lock().map(|s| s.clone()).unwrap_or_default()
    }

    /// Turn verbose debug logging on/off (?debug=1 does this at boot).
    #[wasm_bindgen]
    pub fn bussid_debug_set(on: bool) {
        debug::set_enabled(on);
    }

    /// Show/hide the on-screen debug overlay.
    #[wasm_bindgen]
    pub fn bussid_debug_overlay(on: bool) {
        debug::set_overlay(on);
    }

    /// Everything a bug report needs (stats + recent verbose log).
    #[wasm_bindgen]
    pub fn bussid_debug_dump() -> String {
        debug::dump()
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
        .unwrap_or_else(|| "no bus — no pack loaded".to_string())
}

/// Announce the current bus to JS (called after each pack parse).
pub fn announce_bus(loaded: &Option<LoadedPack>) {
    set_bus_name(&current_bus_name(loaded));
}

// ---------------------------------------------------------------------------
// app assembly — the whole game in one readable list
// ---------------------------------------------------------------------------

pub fn launch() {
    // capture ?debug=1 before any plugin/system runs so setup logs appear
    if debug::preboot_debug_flag() {
        debug::set_enabled(true);
        debug::set_overlay(true);
    }
    App::new()
        .add_plugins(DefaultPlugins.set(WindowPlugin {
            primary_window: Some(Window {
                title: "Bus Simulator — Indonesian Roads".into(),
                resolution: (1280.0_f32, 720.0_f32).into(),
                ..default()
            }),
            ..default()
        }))
        .init_state::<GameState>()
        .insert_resource(GameConfig::default())
        .add_plugins((
            flow::FlowPlugin,      // scene lifecycle + sim set chain
            bus::BusPlugin,        // catalog + driving physics
            world::WorldPlugin,    // pack scene systems (haltes, spbu, traffic)
            camera::CameraPlugin,  // chase / driver / cinematic
            hud::HudPlugin,        // menu + HUD + toasts
            input::InputPlugin,    // menu/drive keys
            debug::DebugPlugin,    // F3 overlay + verbose logging
        ))
        .run();
}
