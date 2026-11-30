//! Debug mode: verbose event tracing (`dlog!`), an in-game stats overlay
//! (F3), and a `bussid_debug_dump()` export that JS can copy into a bug
//! report. Everything is off by default and near-free when disabled.
//!
//! Enable from the page URL (`?debug=1`, see web/index.html) or at runtime
//! via `bussid_debug_set(true)` / the F3 key (overlay only).

use crate::bus::{BusRoot, BusState};
use crate::camera::{CameraMode, MODES};
use crate::config::GameConfig;
use crate::hud::fmt_rp;
use crate::pack::PackResource;
use crate::state::{state_id, GameState, STATE_NAMES};
use crate::UiFont;
use bevy::prelude::*;
use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Mutex;
use std::time::Duration;

/// Verbose logging master switch (set from JS or `bussid_debug_set`).
static DEBUG: AtomicBool = AtomicBool::new(false);
/// Debug overlay visibility (F3 or `bussid_debug_overlay`).
static OVERLAY: AtomicBool = AtomicBool::new(false);

/// Ring buffer of recent `dlog!` lines for the overlay and dump().
static LOG: Mutex<VecDeque<(f32, String)>> = Mutex::new(VecDeque::new());
const LOG_CAP: usize = 128;
/// Wall clock t=0 for log timestamps.
static START: std::sync::OnceLock<bevy::utils::Instant> = std::sync::OnceLock::new();

pub fn enabled() -> bool {
    DEBUG.load(Ordering::Relaxed)
}

pub fn set_enabled(on: bool) {
    DEBUG.store(on, Ordering::Relaxed);
    if on {
        push_log("debug mode ON (verbose logging enabled)".into());
    }
}

pub fn overlay_visible() -> bool {
    OVERLAY.load(Ordering::Relaxed)
}

pub fn set_overlay(on: bool) {
    OVERLAY.store(on, Ordering::Relaxed);
}

/// Read the pre-boot debug flag the page set before `main()` ran
/// (`window.__BUSDEBUG1 = true` — see web/index.html). This way
/// `?debug=1` captures even the setup/build logs.
#[cfg(target_arch = "wasm32")]
pub fn preboot_debug_flag() -> bool {
    js_sys::Reflect::get(
        &js_sys::global(),
        &wasm_bindgen::JsValue::from_str("__BUSDEBUG1"),
    )
    .ok()
    .and_then(|v| v.as_bool())
    .unwrap_or(false)
}

#[cfg(not(target_arch = "wasm32"))]
pub fn preboot_debug_flag() -> bool {
    false
}

/// Seconds since the first debug call (log timestamps).
pub fn elapsed() -> f32 {
    START.get_or_init(bevy::utils::Instant::now).elapsed().as_secs_f32()
}

/// Store a log line in the ring buffer (also timestamps it).
pub fn push_log(msg: String) {
    if let Ok(mut q) = LOG.lock() {
        q.push_back((elapsed(), msg));
        while q.len() > LOG_CAP {
            q.pop_front();
        }
    }
}

fn recent_logs(n: usize) -> Vec<(f32, String)> {
    LOG.lock()
        .map(|q| q.iter().rev().take(n).rev().cloned().collect())
        .unwrap_or_default()
}

/// Snapshot of the last tick + config summary, so `dump()` can be called
/// from a wasm export with no world access.
static LAST_SNAPSHOT: Mutex<Option<(DebugStats, String)>> = Mutex::new(None);

/// Everything a bug report needs: build info, stats, recent verbose log.
pub fn dump() -> String {
    let snap = LAST_SNAPSHOT.lock().ok().and_then(|s| s.clone());
    let mut out = String::new();
    out.push_str("=== BUS SIMULATOR DEBUG DUMP ===\n");
    out.push_str(&format!("time: {:.2}s after debug init\n\n", elapsed()));
    if let Some((s, cfg)) = snap {
        out.push_str(&format!(
            "fps {:.1} ({:.2} ms) | entities {} | assets mesh {} mat {} img {}\n",
            s.fps, s.frame_ms, s.entities, s.meshes, s.materials, s.images
        ));
        out.push_str(&cfg);
    } else {
        out.push_str("(no stats snapshot yet — wait 250 ms)\n");
    }
    out.push_str("\n--- recent debug log ---\n");
    for (t, m) in recent_logs(LOG_CAP) {
        out.push_str(&format!("[{:8.2}s] {}\n", t, m));
    }
    out
}

/// Verbose debug log — a no-op (single atomic load) when debug is off.
#[macro_export]
macro_rules! dlog {
    ($($arg:tt)*) => {
        if $crate::debug::enabled() {
            let msg = format!($($arg)*);
            $crate::debug::push_log(msg.clone());
            bevy::log::info!(target: "bussid", "[{:8.2}s] {}", $crate::debug::elapsed(), msg);
        }
    };
}

// ---------------------------------------------------------------------------
// resources
// ---------------------------------------------------------------------------

/// Frame counter (incremented by a cheap system, drained by the stats tick).
#[derive(Resource, Default)]
pub struct DebugFrameCount(pub u32);

/// Snapshot of engine stats, refreshed 4x per second by `debug_tick`.
#[derive(Resource, Clone, Default)]
pub struct DebugStats {
    pub fps: f32,
    pub frame_ms: f32,
    pub entities: u32,
    pub meshes: u32,
    pub materials: u32,
    pub images: u32,
    /// every 8th tick (2 s) the tick also dlog!s the one-line health summary
    pub tick: u32,
}

#[derive(Component)]
pub struct DebugOverlayRoot;

#[derive(Component)]
pub struct DebugOverlayText;

// ---------------------------------------------------------------------------
// plugin
// ---------------------------------------------------------------------------

/// Registers the debug systems. Always added; all of them early-out when
/// debug mode is off, so there is no reason to ever remove the plugin.
pub struct DebugPlugin;

impl Plugin for DebugPlugin {
    fn build(&self, app: &mut App) {
        app.init_resource::<DebugFrameCount>()
            .init_resource::<DebugStats>()
            .add_systems(Update, (count_frames, debug_keys).chain())
            .add_systems(Update, debug_tick.run_if(bevy::time::common_conditions::on_timer(Duration::from_millis(250))));
        dlog!(
            "[debug] plugin ready (mode off — enable with ?debug=1 or F3 for overlay)"
        );
    }
}

/// Cheap per-frame counter; the tick turns it into fps.
fn count_frames(mut n: ResMut<DebugFrameCount>) {
    n.0 += 1;
}

/// F3 toggles the overlay, F4 toggles verbose logging.
fn debug_keys(keys: Res<ButtonInput<KeyCode>>) {
    if keys.just_pressed(KeyCode::F3) {
        let on = !overlay_visible();
        set_overlay(on);
        dlog!("[debug] overlay {}", if on { "ON" } else { "OFF" });
    }
    if keys.just_pressed(KeyCode::F4) {
        let on = !enabled();
        set_enabled(on);
        dlog!("[debug] verbose logging {}", if on { "ON" } else { "OFF" });
    }
}

/// Exclusive tick: refresh stats, keep the overlay node in sync with the
/// OVERLAY static and rewrite its text. Runs 4x per second.
fn debug_tick(world: &mut World) {
    let mut stats = world.resource::<DebugStats>().clone();
    stats.tick += 1;

    // fps over the interval between ticks
    let frames = world.resource::<DebugFrameCount>().0;
    world.resource_mut::<DebugFrameCount>().0 = 0;
    if frames > 0 {
        stats.fps = frames as f32 / 0.25;
        stats.frame_ms = 1000.0 / stats.fps.max(1.0);
    }
    stats.entities = world.entities().len() as u32;
    stats.meshes = world.resource::<Assets<Mesh>>().len() as u32;
    stats.materials = world.resource::<Assets<StandardMaterial>>().len() as u32;
    stats.images = world.resource::<Assets<Image>>().len() as u32;

    // one-line health summary every 2 s
    if enabled() && stats.tick % 8 == 0 {
        dlog!(
            "[stats] fps {:.1} ents {} mesh {} mat {} img {} state {}",
            stats.fps,
            stats.entities,
            stats.meshes,
            stats.materials,
            stats.images,
            STATE_NAMES[state_id(world.resource::<State<GameState>>().get()) as usize]
        );
    }

    // overlay node lifecycle
    let want = overlay_visible();
    let mut q = world.query_filtered::<Entity, With<DebugOverlayRoot>>();
    let existing: Vec<Entity> = q.iter(world).collect();
    if want && existing.is_empty() {
        spawn_overlay(world);
    } else if !want && !existing.is_empty() {
        let mut c = world.commands();
        for e in existing {
            c.entity(e).despawn_recursive();
        }
    }
    if want {
        let text = overlay_text(world, &stats);
        if let Ok(mut tq) = world
            .query_filtered::<&mut Text, With<DebugOverlayText>>()
            .get_single_mut(world)
        {
            tq.sections[0].value = text;
        }
    }

    *world.resource_mut::<DebugStats>() = stats.clone();

    // keep the static snapshot (for bussid_debug_dump from JS) fresh
    let pack = world.resource::<PackResource>();
    let pack_line = match pack.0.as_ref() {
        Some(p) => format!(
            "pack '{}' (format {}, unity {:?})\nmap: {} — {} instances, {} halte, {} SPBU, traffic {}, spawn {}\n",
            p.manifest.name,
            p.manifest.format,
            p.manifest.unity_version,
            p.map_name(),
            p.map.instances.len(),
            p.map.haltes.len(),
            p.map.spbu.len(),
            p.map.traffic.len(),
            p.map.spawn.is_some()
        ),
        None => "no pack loaded — the engine ships no content\n".to_string(),
    };
    if let Ok(mut s) = LAST_SNAPSHOT.lock() {
        *s = Some((stats, pack_line));
    }
}

/// The overlay layout: everything a bug hunt needs at a glance.
fn overlay_text(world: &mut World, s: &DebugStats) -> String {
    let state = world.resource::<State<GameState>>();
    let state_name = STATE_NAMES[u32::from(state_id(state.get())) as usize];
    let cfg = world.resource::<GameConfig>();
    let bus = world.resource::<BusState>();
    let pack = world.resource::<PackResource>();
    let mode = world.resource::<CameraMode>();

    // copy everything out first so the resource borrows end before the query
    let next_halte = bus.current_target;
    let (fare, board_batch, start_money) = (cfg.fare, cfg.board_batch, cfg.start_money);
    let bus_name = pack
        .0
        .as_ref()
        .map(|p| p.bus_name().to_string())
        .unwrap_or_else(|| "no bus (no pack)".into());
    let map_line = pack
        .0
        .as_ref()
        .map(|p| {
            format!(
                "{} — {} inst, {} halte, {} spbu, {} traffic",
                p.map_name(),
                p.map.instances.len(),
                p.map.haltes.len(),
                p.map.spbu.len(),
                p.map.traffic.len()
            )
        })
        .unwrap_or_else(|| "no map (no pack)".into());
    let next_halte_name = next_halte.map(|i| {
        pack.0
            .as_ref()
            .map(|p| p.halte_name(i))
            .unwrap_or_else(|| format!("Halte {}", i + 1))
    });
    let next_halte_pos = pack
        .0
        .as_ref()
        .and_then(|p| next_halte.and_then(|i| p.halte(i)))
        .map(|h| h.pos);
    let (speed, fuel, money, passengers, crashes, yaw) =
        (bus.speed, bus.fuel, bus.money, bus.passengers, bus.crashes, bus.yaw);
    let cam_mode = MODES[(mode.0 as usize).min(MODES.len() - 1)];

    let pos = world
        .query_filtered::<&Transform, With<BusRoot>>()
        .get_single(world)
        .map(|tr| tr.translation)
        .unwrap_or_default();
    let halte_dist = next_halte_pos
        .map(|p| (Vec3::new(-p[0], p[1], p[2]) - pos).length())
        .unwrap_or(-1.0);

    let mut t = String::new();
    t.push_str("BUS SIM DEBUG  (F3 overlay · F4 log · ?debug=1)\n");
    t.push_str(&format!(
        "fps {:.1} ({:.2} ms)   entities {}   state {}\n",
        s.fps, s.frame_ms, s.entities, state_name
    ));
    t.push_str(&format!(
        "assets   mesh {}   material {}   image {}\n",
        s.meshes, s.materials, s.images
    ));
    t.push_str(&format!(
        "bus {}   {:3} km/h   BBM {}%\n",
        bus_name,
        (speed * 3.6).abs().round() as i32,
        fuel.round() as i32
    ));
    t.push_str(&format!(
        "Rp {}   pax {}   crash {}   next halte {} ({:.0} m)\n",
        fmt_rp(money),
        passengers,
        crashes,
        next_halte_name.as_deref().unwrap_or("-"),
        halte_dist
    ));
    t.push_str(&format!(
        "pos ({:.1}, {:.1}, {:.1})   yaw {:.2}   camera {}\n",
        pos.x, pos.y, pos.z, yaw, cam_mode
    ));
    t.push_str(&format!("map {}\n", map_line));
    t.push_str(&format!(
        "gameplay fare {} Rp   board {}   start {}   [pack gameplay.json]\n",
        fare, board_batch, start_money
    ));
    t.push_str("--- log (latest 4) ---\n");
    for (ts, line) in recent_logs(4) {
        t.push_str(&format!("[{:6.1}s] {}\n", ts, line));
    }
    t
}

/// The canvas camera does not render UI; the overlay spawns after the HUD,
/// which puts it on top in bevy_ui's spawn-order z-index.
fn spawn_overlay(world: &mut World) {
    let font = world.resource::<UiFont>().0.clone();
    world
        .spawn((
            DebugOverlayRoot,
            NodeBundle {
                style: Style {
                    position_type: PositionType::Absolute,
                    left: Val::Px(12.0),
                    bottom: Val::Px(12.0),
                    padding: UiRect::all(Val::Px(10.0)),
                    max_width: Val::Px(560.0),
                    ..default()
                },
                background_color: Color::srgba(0.0, 0.0, 0.05, 0.62).into(),
                ..default()
            },
        ))
        .with_children(|c| {
            c.spawn((
                DebugOverlayText,
                TextBundle::from_section(
                    "collecting…",
                    TextStyle {
                        font,
                        font_size: 14.0,
                        color: Color::srgb(0.75, 1.0, 0.8),
                        ..default()
                    },
                ),
            ));
        });
}
