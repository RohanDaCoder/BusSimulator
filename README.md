# Bus Simulator — Engine (Godot 4.7.2, desktop)

A clean-room bus-simulator engine — **Godot 4.7.2 / GDScript, desktop-first
(Linux + Windows)**. The model is [reVC](https://github.com/mrxenginner/reVC)
(the open GTA:VC engine): **this repository is only an engine — it ships no
game content at all.** Maps, roads, terrain, vegetation, buildings, stops,
buses, sounds and gameplay values ALL come from the `.bspk` resource pack
each player provides (built from their own copy of a bus-simulator game —
`tools/bussid_pack.py` converts Bussid XAPKs, the reference source). The
engine is English-first and content-agnostic: any world, any bus, any
currency — the pack decides ([docs/PACK_SPEC.md](docs/PACK_SPEC.md) is the
full format specification).

> Formerly a Bevy/wasm web build; the web target was dropped with the
> engine rewrite (see AGENTS.md §6 for the reasons — threaded wasm needs
> COOP/COEP headers GitHub Pages doesn't give). Desktop-first now.

## Quick start (player)

1. Build your pack from your own XAPK (one-time, ~2 min):
   ```
   pip install UnityPy
   python3 tools/bussid_pack.py pack BusSimulatorIndonesia_4.7.1.xapk
   ```
   The pack contains the real map (every scene instance with its real
   transform, terrain + height grid, stops at their real positions, fuel
   stations, AI-traffic vehicle models), the real bus (mesh parts + livery
   textures + wheel spec), the game's sky/ambient colors, horn/engine
   sounds, and gameplay values.

2. Run the engine with the pack:
   ```
   godot --path game -- --bspack=/path/to/bussid.bspk
   ```
   …or use a release export and load the `.bspk` in **Load Content…**
   (file, URL, or one of your recent packs — the last pack is remembered
   across runs). The hosted sample:
   `godot --path game -- --url=https://rohandacoder.github.io/BusSimulator/sample.bspk`

3. Click **Drive** (or press Enter).

## Self-updates

Release builds check for a newer version on every launch. Each GitHub
release ships a small `bs_update.json` manifest (asset URL, SHA-256,
size, notes link), and the game fetches
`…/releases/latest/download/bs_update.json` — a plain asset download with
**no GitHub API calls and no login** (the API is rate-limited; a static
asset is not). When an update is found, a board offers three choices:

- **Update now** — download → SHA-256 check → swap → restart. The exports
  are single self-contained executables (the `.pck` is embedded), so the
  update is one file: on **Windows** the running `.exe` is renamed to
  `.old` (cleaned up on the next boot) and the new one written under the
  original name; on **Linux** the running file is simply deleted and
  rewritten in place, then marked executable.
- **Play current version** — dismiss for this session; asked again next
  launch.
- **Remind me in 24 hours** — writes a `bs_update_delay` timestamp into
  the Godot `user://` config directory; the board stays hidden until it
  passes (the release manifest can retune the hours).

Offline, rate-limited or behind a proxy? The game just plays the current
version — the check never blocks or crashes the boot.

## The screens

- **Title** — destination board with the roll sign and the loaded pack's
  manifest; **Drive / Load Content… / Settings / Quit**.
- **Load Content** — pack loader: file path + browser, download URL, and
  recent packs. A successful load closes the screen automatically and
  unlocks Drive.
- **Settings** — master volume, mute, fullscreen, V-Sync (applied live,
  persisted across runs).
- **Pause** (Esc while driving) — resume / settings / main menu / quit.
- **Update** — the launch check's board: update now / play the current
  version / remind me later (see *Self-updates* above).
- **Drive HUD** — next-stop destination sign with distance, cash readout,
  instrument cluster (speed, passengers, crashes, distance, fuel) and a
  controls hint that fades away.

## Controls

W/S/A/D or arrows — drive · SPACE handbrake · H horn · C camera (chase /
driver / cinematic) · R reset to spawn · M mute · ENTER confirm · ESC
pause / back. Pull over at stops to board passengers and earn the fare;
stop at a fuel station to refuel.

## CLI flags

| flag | effect |
| --- | --- |
| `--bspack=PATH` / `--url=URL` | load a pack at boot (a local path / an http download) |
| `--auto-start` | enter DRIVE as soon as a pack is loaded |
| `--demo` | self-driving bus (trailers / screenshots) |
| `--at=X,Z[,YAW]` | start the bus somewhere else (the pack spawn is a depot parking bay) |
| `--ui=SCREEN` | bring a screen up before `--shot` captures it (title / load / load-error / settings / pause / update) |
| `--shot=PATH` | save a viewport screenshot after a moment, then quit |
| `--update-url=URL` | point the self-updater at another manifest (end-to-end testing; also lifts the editor/headless guards) |
| `--update-auto` | install a found update without waiting for a click (testing) |
| `--debug` | verbose `dlog` logging (F4 toggles at runtime) |
| `--host` / `--join ADDR` | multiplayer skeleton smoke test (see below) |

F3 — on-screen debug overlay (fps, entity/asset counts, bus state, the
recent log tail).

## Development (CLI only — no editor needed)

```sh
python3 tools/font_build.py   # first: UI fonts (generated, never committed — needs fonttools)
godot --headless --path game --import        # then: class cache
godot --headless --path game res://tests/test_scene.tscn   # 150 checks, exit-code gate
godot --headless --path game res://tests/test_scene.tscn -- --bspack=pack.bspk   # 126 incl. the real-pack integration
```

The suite parses every script in the project, unit-tests the BMSH mesh
format / coordinate mirroring / road network (including the deterministic
traffic LCG), writes a synthetic `.bspk` STORED zip on the fly, verifies the
full screen flow (title → load content → auto-close → drive → pause →
settings) and boots the whole app on the synthetic pack, then — with
`--bspack=` — loads a real pack, builds the world and smoke-drives the bus.
Each area is its own file under `game/tests/` — one suite per purpose
(extending the shared `TestCase` base, fixtures in `tests/helpers/`),
aggregated by a slim coordinator.
See `AGENTS.md` for the full workflow, the architecture invariants
(world-space traffic, standalone camera, the mirroring rules) and the
GDScript pitfalls this engine's history discovered.

## Multiplayer (planned)

Single-player is stable and verified first. The `Net` autoload already
hosts/joins ENet sessions from the CLI and prints the connection
lifecycle for a two-instance headless test; gameplay replication
(host-authoritative traffic — the sim is deterministic — and a
synchronizer on the bus, which already owns the whole run state) is the
next milestone. See AGENTS.md §5.
