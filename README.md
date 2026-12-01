# Bus Simulator Indonesia — Web ENGINE

A clean-room, reimplementation-style web **engine** for Bus Simulator
Indonesia (Bussid) 4.7.1 — Bevy (Rust) + WebAssembly, hosted on GitHub Pages.
The model is [reVC](https://github.com/mrxenginner/reVC) (the open GTA:VC
engine): **this repository is only an engine — it ships no game content at
all.** Maps, roads, terrain, vegetation, buildings, halte positions, buses,
sounds and gameplay values ALL come from the `.bspk` asset pack each player
builds from **their own copy of the game**. No gameplay changes — the world
you drive is the game's own scene, extracted 1:1.

Keyboard-first; mobile controls planned later.

## Quick start (player)

1. Build your pack from your own XAPK (one-time, ~2 min):
   ```
   pip install UnityPy
   python3 tools/bussid_pack.py pack BusSimulatorIndonesia_4.7.1.xapk
   ```
2. Open the game: **https://rohandacoder.is-a.dev/BusSimulator/**
3. Press **Load .bspk pack** and pick the generated `bussid.bspk` — or link
   it directly with `?url=`:
   ```
   https://rohandacoder.is-a.dev/BusSimulator/?url=https%3A%2F%2F…%2Fyour.bspk
   ```
   (the pack is cached in the browser, so you upload once; the site
   auto-loads the maintainer's hosted sample pack on a fresh visit —
   `?bare=1` boots the pure engine with no content)
4. ENTER to drive.

The pack contains the real map (every scene instance with its real
transform, terrain, halte stops at their real positions, SPBU fuel stops),
the real bus (mesh parts + livery textures + wheels), the game's sky/ambient
colors, AI-traffic vehicle models, and the horn/engine sounds.

## Controls

W/S/A/D or arrows — drive · SPACE handbrake · H horn · C camera · R reset ·
M mute · F3 debug overlay · ENTER drive · ESC menu. Pull over at halte stops
to board passengers and earn the fare; stop at a SPBU to refuel.

## Debug mode (bug hunting)

- `?debug=1` — verbose logging from both sides, captured **before** the game
  boots: full pack parse (manifest, map instances, haltes, spawn, bus parts),
  every feature build with timing, scene rebuilds, state changes, haltes
  served, and a one-line health summary every 2 s.
- **F3** — on-screen overlay: fps/frame time, entity + asset counts, pack
  and map info (instances/halte/SPBU/traffic), bus, speed/fuel/money, next
  halte + distance, camera mode, gameplay values, last 4 log lines.
- **F4** — toggle verbose logging at runtime.
- JS side logs the pack pipeline: fetch timing + CORS, per-zip-entry sizes
  and inflate times, IndexedDB cache events.
- `window.__BUSDEBUG` — runtime handle: `.on()`, `.off()`, `.dump()`
  (stats + last 128 log lines — paste into a bug report), `.kmh()`,
  `.state()`, `.bus()`.
- `bussid_debug_dump()` — same report as a string, from the wasm exports.

## The packer (tools/bussid_pack.py)

```
python3 tools/bussid_pack.py pack <xapk|apk|folder|url>   # build a pack
  --list-scenes        # see the game's map-scene candidates + scores
  --map-apk NAME       # APK holding the map (default: biggest d_<region>
                       # split, else default.apk's BuildPlayer-* scenes)
  --map-scene NAME     # e.g. BuildPlayer-Lingkar_Nagreg_v2 (in default.apk)
  --map-name NAME      # display name for the map
  --bus NAME / --list-buses / --all-buses
  --max-tex N          # texture size cap (default 512 px, 0 = original)
  --height-cell M      # ground-height grid cell (default 8 m)
  --max-instances N    # cap map instances (0 = all)
  --no-audio / --no-traffic / --no-heightmap
  --fare/--crash-cost/--start-money/--spbu-cost   # gameplay values
python3 tools/bussid_pack.py inspect my.bspk
python3 tools/bussid_pack.py serve my.bspk   # CORS server for ?url= testing
```

XAPK split layout: `base_assets.apk` (buses, audio, core objects — the packer
takes the player bus and sounds from here), `d_<region>.apk` (the streamed
regional maps: d_jateng is the big default), `default.apk` (the 24 prebuilt
`BuildPlayer-*` map scenes). Pick any of them with `--map-apk` /
`--map-scene`.

Pack format 2 (see `src/pack.rs`): `manifest.json`, `buses/<id>/…`
(bus.json + parts.json + BMSH meshes + PNG liveries), `map/m*.bmsh` +
`map/t*.png` (every unique scene mesh + texture), `map/height.bin` (a u16
ground-height grid sampled from the map's own meshes — the bus and the AI
traffic follow the real terrain, hills included), the map section of the
manifest (instances with real transforms, haltes, SPBU, collider solids,
sky/ambient, spawn, traffic models), `audio/*.wav`, `gameplay.json`. The
engine builds the world, the bus, the economy and the audio exactly from
these files — nothing else exists.

Coordinate note: Unity is left-handed, the engine is right-handed; the packer
mirrors meshes on X and pre-flips textures, `SerTransform::to_transform`
mirrors positions/rotations the matching way — the engine world is a
faithful 1:1 (mirrored) twin of the game's scene.

## Architecture (modular, plug & play)

The engine is a catalog of independent Bevy plugins; every domain owns its
components, systems and lifecycle. Content plugs in through registries.

    src/
      lib.rs        app assembly: just add_plugins((...)) + the JS exports
      flow.rs       FlowPlugin — scene lifecycle + the SimSet chain
      config.rs     GameConfig — engine fallbacks; packs override them
      state.rs      GameState machine + SimSet phases
      assets.rs     SceneAssets (leak-free rebuilds) + embedded UI font
      prelude.rs    `use crate::prelude::*` for all plugins
      debug.rs      DebugPlugin — verbose logging + F3 overlay + dump
      pack.rs       .bspk structs/parsers (manifest v2, BMSH meshes, PNG)
      bus/          BusPlugin: physics + the (empty) BusCatalog registry
        pack_bus.rs the bus built from a pack
      world/        WorldPlugin: halte/SPBU/traffic/collision systems
        features/   sky.rs (engine infra) + pack_scene.rs (THE REAL MAP)
      camera.rs     CameraPlugin — chase / driver / cinematic
      hud.rs        HudPlugin — menu, HUD, toasts
      input.rs      InputPlugin — menu/drive keys

    web/           the Vite + TypeScript app around the wasm engine
      index.html     Vite entry (boot overlay, pack bar, preview card)
      src/           boot flow, worker unzip, IDB cache, pack pipeline,
                     audio layer, debug handles
      src/preview/   Babylon.js 9 pack preview (bus showcase at the menu,
                     parsed straight from the pack's .bmsh/.png data)
      vite.config.ts / tsconfig.json / biome.json

**Rebalance the game** — every economy value lives in `config.rs` as engine
fallback and in the pack's `gameplay.json`; per-frame systems join the
ordered `SimSet` phases from `state.rs`.

## Build from source

Rust side (wasm-bindgen pinned to 0.2.130 — see Cargo.toml):

    cargo build --release --target wasm32-unknown-unknown
    wasm-bindgen --target web --out-name bussid --out-dir web/src/engine \
      target/wasm32-unknown-unknown/release/bussid.wasm

(no local Rust toolchain? fetch the generated module from the live site
into `web/src/engine/` for front-end work — CI regenerates it on deploy)

Web app (bun — typecheck / format / build):

    cd web
    bun install
    bun run dev        # vite dev server (drop a sample.bspk in web/public/)
    bun run typecheck  # tsc --noEmit
    bun run fmt        # biome check --write (fmt + lint + import order)
    bun run build      # vite build -> dist/

CI (web-deploy.yml) builds both on every push to main and publishes dist/
to gh-pages via peaceiris/actions-gh-pages, carrying the hosted sample.bspk
over automatically.

The `.agents/skills/` tree ships 80+ gamedev agent skills (bevy-ecs,
game-ui-ux, performance-optimization, …) — see `.agents/skills/` and use
the relevant one before touching that domain.

## Legal

Clean-room fan reimplementation. NOT affiliated with Maleo / Bus Simulator
Indonesia. This repository contains **no** original game code, art or audio.
Packs are built by each player from their own copy of the game and stay the
player's own property — do not redistribute them. Like reVC: the engine is
original, the assets are yours.
