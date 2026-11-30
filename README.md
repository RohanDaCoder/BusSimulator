# Bus Simulator — Indonesian Roads (web port)

Fan-made, keyboard-first browser remake of the Bus Simulator Indonesia
(Bussid) driving experience — Bevy 0.14 + WebAssembly, hosted on GitHub Pages.

**No copyrighted game assets are shipped.** The game runs with original
procedural content; players who own the official game can convert THEIR OWN
XAPK into a compact `.bspk` pack and load it — upload it in the browser, or
link it with `?url=<pack-url>`:

    https://rohandacoder.is-a.dev/BusSimulator/?url=https%3A%2F%2F…%2Fpack.bspk

## Architecture (modular, plug & play)

The game is a catalog of independent Bevy plugins; every domain owns its
components, systems and lifecycle. Content plugs in through three registries.

    src/
      lib.rs        app assembly: just add_plugins((...)) + the JS exports
      flow.rs       FlowPlugin — scene lifecycle (setup / rebuild / reload)
                    + the ordered SimSet chain (physics → traffic → …)
      config.rs     GameConfig — every tunable in one resource
      state.rs      GameState machine + SimSet phases
      assets.rs     SceneAssets (leak-free rebuilds) + embedded UI font
      prelude.rs    `use crate::prelude::*` for all plugins
      debug.rs      DebugPlugin — verbose logging + F3 overlay + dump
      pack.rs       .bspk structs/parsers (manifest, BMSH meshes, PNG)
      bus/          BusPlugin: physics + the BusCatalog registry
        buses/      one file per built-in bus (see below)
        pack_bus.rs bus built from a loaded pack
      world/        WorldPlugin: WorldFeature registry + world systems
        features/   one file per scenery piece (see below)
      camera.rs     CameraPlugin — chase / driver / cinematic
      hud.rs        HudPlugin — menu, HUD, toasts, state-UI lifecycle
      input.rs      InputPlugin — menu/drive keys

**Add a bus** — new file `src/bus/buses/school.rs`:

```rust
use crate::bus::{BusCtx, BusEntry};
pub fn entry() -> BusEntry {
    BusEntry { id: "school", label: "School Bus", build }
}
pub fn build(ctx: &mut BusCtx) { /* spawn parts + wheels */ }
```

then one line in `BusCatalog::with_builtins()` (`src/bus/mod.rs`):
`c.register(buses::school::entry());` — done. Pack buses always win
when a pack with a bus is loaded; `BusSelection` picks the default otherwise.

**Add scenery** — new file `src/world/features/village.rs` implementing
`WorldFeature` (`fn id()`, `fn build(&self, ctx: &mut WorldCtx)`), then one
line in `world::default_features()`. Everything you spawn with `WorldMarker`
is auto-despawned and every asset you register on `ctx.assets` is
auto-dropped on pack reload. Toggle pieces via `GameConfig.features`.

**Rebalance the game** — everything (road width, world length, stop spacing,
fares, crash costs, spawn point, feature toggles) lives in `config.rs`.

Per-frame systems join the ordered `SimSet` phases from `state.rs`; each
plugin registers into the phase it belongs to, so ordering across plugins
stays deterministic without cross-plugin coupling.

## Debug mode

- `?debug=1` — verbose logging from both sides, captured **before** the game
  boots (a tiny inline script sets `window.__BUSDEBUG1`, wasm picks it up in
  `main()`): full pack parse (manifest, bus parts, map, audio), every world
  feature build with timing, scene rebuilds, state changes, input actions,
  crashes, stops served, and a one-line health summary every 2 s
  (`[stats] fps … entities … assets … state …`).
- **F3** — on-screen overlay: fps, frame time, entity count, asset counts,
  bus name, speed/fuel/money/passengers, position, camera mode, enabled
  world features and the last 4 log lines.
- **F4** — toggle verbose logging at runtime.
- JS side logs the pack pipeline: fetch timing + CORS header, per-zip-entry
  sizes and inflate times, pack pushes, IndexedDB cache events.
- `window.__BUSDEBUG` — runtime handle: `.on()`, `.off()`, `.dump()`
  (prints the full report: stats + last 128 log lines — paste it into a bug
  report), `.kmh()`, `.state()`, `.bus()`.
- `bussid_debug_dump()` — same report as a string, from the wasm exports.

## Build a pack from your own XAPK

    pip install UnityPy
    python3 tools/bussid_pack.py pack BusSimulatorIndonesia_4.7.1.xapk -o my.bspk
    python3 tools/bussid_pack.py pack https://example.com/bussid.xapk   # or from a URL
    python3 tools/bussid_pack.py inspect my.bspk
    python3 tools/bussid_pack.py serve my.bspk    # CORS server for local ?url= testing
    python3 tools/bussid_pack.py pack game-folder --list-buses

The pack contains: the real bus (mesh parts + livery textures), road/grass
textures, tree meshes, halte stop names, and the horn + engine sounds
(OmTeloletOm included). Packs stay in the browser (IndexedDB), so you only
upload once.

## Troubleshooting / notes

- The real horn/engine sounds come from the pack (`OmTeloletOm`!): press H
  once — browsers only allow audio after your first keypress.
- Pack unzipping is done natively in the browser (no dependencies); on very
  slow devices the first load takes a few seconds. The pack is cached in
  IndexedDB, so you only fetch/upload it once (`?nocache` skips the cache).
- `?url=` needs an https:// URL whose host sends CORS headers (GitHub
  releases/raw/pages all do). A sample pack built from the real 4.7.1 XAPK
  is published alongside this site: `sample.bspk` — try
  [`?url=https://rohandacoder.is-a.dev/BusSimulator/sample.bspk`](https://rohandacoder.is-a.dev/BusSimulator/?url=https%3A%2F%2Frohandacoder.is-a.dev%2FBusSimulator%2Fsample.bspk).

## Controls (keyboard first)

W/S/A/D or arrows — drive · SPACE handbrake · H horn · C camera · R reset ·
M mute · F3 debug overlay · ENTER start · ESC menu. Stops every 250 m: pull
over, wait for passengers, earn Rp 3.500 each; fuel refills at every served
stop.

## Build from source

    cargo build --release --target wasm32-unknown-unknown
    wasm-bindgen --target web --out-name bussid --out-dir dist \
      target/wasm32-unknown-unknown/release/bussid.wasm
    cp web/index.html dist/ && cp assets/audio/*.wav dist/audio/ (mkdir first)

Not affiliated with Maleo / Bus Simulator Indonesia. Original code, models and
sounds; user-supplied packs are the user's own property.
