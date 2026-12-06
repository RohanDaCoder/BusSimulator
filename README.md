# Bus Simulator Indonesia — Engine (Godot 4.7.2, desktop)

A clean-room, reimplementation-style engine for Bus Simulator Indonesia
(Bussid) 4.7.1 — **Godot 4.7.2 / GDScript, desktop-first (Linux +
Windows)**. The model is [reVC](https://github.com/mrxenginner/reVC) (the
open GTA:VC engine): **this repository is only an engine — it ships no
game content at all.** Maps, roads, terrain, vegetation, buildings,
halte positions, buses, sounds and gameplay values ALL come from the
`.bspk` asset pack each player builds from **their own copy of the
game**. No gameplay changes — the world you drive is the game's own
scene, extracted 1:1.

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
   transform, terrain + height grid, halte stops at their real
   positions, SPBU fuel stops, AI-traffic vehicle models), the real bus
   (mesh parts + livery textures + wheel spec), the game's sky/ambient
   colors, horn/engine sounds, and gameplay values.

2. Run the engine with the pack:
   ```
   godot --path game -- --bspack=/path/to/bussid.bspk
   ```
   …or use a release export and drop the `.bspk` path into the in-game
   loader (path or URL — the last pack is remembered). The hosted
   sample: `godot --path game -- --url=https://rohandacoder.github.io/BusSimulator/sample.bspk`

3. ENTER to drive.

## Controls

W/S/A/D or arrows — drive · SPACE handbrake · H horn · C camera (chase /
driver / cinematic) · R reset to spawn · M mute · ENTER drive · ESC menu.
Pull over at halte stops to board passengers and earn the fare; stop at
a SPBU to refuel.

## CLI flags

| flag | effect |
| --- | --- |
| `--bspack=PATH` / `--url=URL` | load a pack at boot (a local path / an http download) |
| `--auto-start` | enter DRIVE as soon as a pack is loaded |
| `--demo` | self-driving bus (trailers / screenshots) |
| `--at=X,Z[,YAW]` | start the bus somewhere else (the pack spawn is a depot parking bay) |
| `--shot=PATH` | save a viewport screenshot after a moment, then quit |
| `--debug` | verbose `dlog` logging (F4 toggles at runtime) |
| `--host` / `--join ADDR` | multiplayer skeleton smoke test (see below) |

F3 — on-screen debug overlay (fps, entity/asset counts, bus state, the
recent log tail).

## Development (CLI only — no editor needed)

```sh
python3 tools/font_build.py   # first: UI fonts (generated, never committed — needs fonttools)
godot --headless --path game --import        # then: class cache
godot --headless --path game res://tests/test_scene.tscn   # 65 checks, exit-code gate
godot --headless --path game res://tests/test_scene.tscn -- --bspack=pack.bspk
```

The suite parses every script in the project, unit-tests the BMSH mesh
format / coordinate mirroring / road network (including the deterministic
traffic LCG), writes a synthetic `.bspk` STORED zip on the fly and boots
the full app on it, then — with `--bspack=` — loads a real pack, builds
the world and smoke-drives the bus. See `AGENTS.md` for the full
workflow, the architecture invariants (world-space traffic, standalone
camera, the mirroring rules) and the GDScript pitfalls this engine's
history discovered.

## Multiplayer (planned)

Single-player is stable and verified first. The `Net` autoload already
hosts/joins ENet sessions from the CLI and prints the connection
lifecycle for a two-instance headless test; gameplay replication
(host-authoritative traffic — the sim is deterministic — and a
synchronizer on the bus, which already owns the whole run state) is the
next milestone. See AGENTS.md §5.
