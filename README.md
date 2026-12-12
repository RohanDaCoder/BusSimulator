<div align="center">

# Bus Simulator

A clean-room bus-simulator engine (Godot 4.7 .NET, desktop-first). It ships no content — every map, bus and sound is loaded from the player's SCS mod archives.

[![CI](https://img.shields.io/github/actions/workflow/status/RohanDaCoder/BusSimulator/game.yml?style=for-the-badge)](https://github.com/RohanDaCoder/BusSimulator/actions)
[![Release](https://img.shields.io/github/v/release/RohanDaCoder/BusSimulator?style=for-the-badge)](https://github.com/RohanDaCoder/BusSimulator/releases)
[![License](https://img.shields.io/badge/license-GPL--2.0-blue?style=for-the-badge)](docs/CONTENT.md#licensing)
[![Stars](https://img.shields.io/github/stars/RohanDaCoder/BusSimulator?style=for-the-badge)](https://github.com/RohanDaCoder/BusSimulator/stargazers)

![Title screen](docs/screenshots/title.png)
![Drive HUD](docs/screenshots/drive-hud.png)

</div>

## What is this?

Bus Simulator is a clean-room bus-simulator **engine** built on Godot 4.7.2 (.NET) — a C# game layer (ported from GDScript), desktop-first Linux + Windows. The model is [reVC](https://github.com/mrxenginner/reVC) (the open GTA:VC engine): **this repository is only an engine — it ships no bus, no map, no sound and no gameplay values.** Everything comes from a content directory of `.scs` archives the player provides (ETS2 1.47–1.48, map format 898) plus an optional `gameplay.json` sidecar; the BSN Bangladesh mod is the reference content set. The engine is English-first and content-agnostic — any world, any bus, any currency; the content decides.

```mermaid
graph LR
    Content["player content directory<br/>(.scs archives + gameplay.json)"] --> Layer["C# content layer<br/>(vendored TruckLib)"]
    Layer --> Cache["user:// cache<br/>(.res meshes / .png textures)"]
    Layer --> World["Godot world<br/>(regions, roads, traffic, bus)"]
```

[docs/CONTENT.md](docs/CONTENT.md) documents the formats, the sidecar, the cache, licensing and the Android plan in full. (Formerly a Bevy/wasm web build; the web target was dropped with the engine rewrite.)

## Quick start

**Players** — no build step:

1. Download the latest export from [Releases](https://github.com/RohanDaCoder/BusSimulator/releases) — a single self-contained executable (Windows `.exe` / Linux binary; the `.pck` is embedded).
2. Put the mod's `.scs` archives in one directory, plus the optional `gameplay.json` sidecar (economy, stops, spawn — see [docs/CONTENT.md](docs/CONTENT.md)). For the BSN mod the file list is published at <https://aramit.org/manifest.json>; verify sizes/hashes against it. Note: the map archive was not publicly hosted at the time of writing — without it the engine runs the documented fallbacks (no world geometry, the fallback bus body, a clear error in the log).
3. Launch, point **Load Content…** at the directory (or start with `--scs=DIR`), wait for the screen to auto-close, and hit **Drive**.

**From source:** `godot --path game -- --scs=/path/to/my-content` (needs the .NET build first — see [Development](#development)).

## The screens

- **Title** — destination board with the roll sign and the loaded pack's manifest; **Drive / Load Content… / Settings / Quit**.
- **Load Content** — pack loader: local path + browser, download URL, and recent packs (the last one is remembered across runs). A successful load closes the screen automatically and unlocks Drive.
- **Settings** — master volume, mute, fullscreen, V-Sync — applied live, persisted across runs.
- **Pause** (Esc while driving) — resume / settings / main menu / quit.
- **Update** — the launch check's board: update now / play current version / remind me later.
- **Drive HUD** — next-stop destination sign with distance, cash readout, instrument cluster (speed, passengers, crashes, distance, fuel) and a controls hint that fades away.

## Controls

W/S/A/D or arrows — drive · SPACE handbrake · H horn · C camera (chase / driver / cinematic) · R reset to spawn · M mute · ENTER confirm · ESC pause / back. F3 — debug overlay; F4 — verbose log; F5 — collision wireframes. Pull over at stops to board passengers and earn the fare; stop at a fuel station to refuel.

## Self-updates

Release builds check for a newer version on every launch by fetching `…/releases/latest/download/bs_update.json` — a plain asset download, no GitHub API calls and no login. When an update is found, a board offers three choices:

- **Update now** — download → SHA-256 check → swap → restart. The exports are single self-contained executables, so the update is one file: on **Windows** the running `.exe` is renamed to `.old` (cleaned up on the next boot); on **Linux** the running file is rewritten in place and marked executable.
- **Play current version** — dismiss for this session; asked again next launch.
- **Remind me in 24 hours** — writes a delay timestamp into the `user://` config directory; the board stays hidden until it passes (the release manifest can retune the hours).

Offline, rate-limited or behind a proxy? The game just plays the current version — the check never blocks or crashes the boot.

## CLI flags

| flag | effect |
| --- | --- |
| `--scs=DIR` / `--url=URL` | load content at boot (a local directory / a .zip download) |
| `--auto-start` | enter DRIVE as soon as a pack is loaded |
| `--demo` | self-driving bus (trailers / screenshots) |
| `--at=X,Z[,YAW]` | start the bus somewhere else (the pack spawn is a depot parking bay) |
| `--ui=SCREEN` | bring a screen up before `--shot` captures it (title / load / load-error / settings / pause / update) |
| `--shot=PATH` | save a viewport screenshot after a moment, then quit |
| `--update-url=URL` | point the self-updater at another manifest (end-to-end testing; also lifts the editor/headless guards) |
| `--update-auto` | install a found update without waiting for a click (testing) |
| `--debug` | verbose `dlog` logging (F4 toggles at runtime) |
| `--host` / `--join ADDR` | multiplayer skeleton smoke test (see [Multiplayer](#multiplayer-planned)) |

The game logs to `user://logs/` on every run (`buslog-<stamp>.txt`, always
verbose in the file, plus Godot's engine log) and Windows release builds open
a cmd window tailing the live log at boot; on a crash the log folder is
copied to `user://logs/crashes/<stamp>` with a `report.txt` and an error
message. See `game/core/GameLog.cs` and `game/core/CrashHandler.cs`.

## Development (CLI only — no editor needed)

```sh
pip install fonttools                       # UI fonts are generated, never committed
python3 tools/font_build.py                 # generate them (CI does this before --import)
dotnet build game/BusSimulator.csproj       # the C# content layer (TruckLib vendored; .NET 8 SDK)
godot --headless --path game --import       # class cache
godot --headless --path game res://tests/test_scene.tscn               # 190 checks
godot --headless --path game res://tests/test_scene.tscn -- --scs=DIR  # + real-content integration
```

The suite parses every script in the project, unit-tests the SCS archive loaders and asset converters (PMD/PMG mirroring, MAT/TOBJ/BC1 DDS, PMC collision), the deterministic traffic network, and the full screen flow — on a synthetic `.scs` content set generated in code; with `--scs=` it then loads the player's real archives, builds the world and smoke-drives the bus. Each area is its own file under `game/tests/`; the exit code is the gate (CI runs the same suite). See [AGENTS.md](AGENTS.md) for the architecture invariants, the workflow rules and the GDScript pitfalls this engine's history discovered.

## Multiplayer (planned)

Single-player is stable and verified first. The `Net` autoload already hosts/joins ENet sessions from the CLI (`--host` / `--join <addr>`, port 24565) and prints the connection lifecycle for a two-instance headless test. Gameplay replication (host-authoritative traffic — the sim is deterministic — and a synchronizer on the bus, which already owns the whole run state) is the next milestone. See AGENTS.md §5.

## Project structure

```
.agents/
  skills/
.github/
  workflows/
docs/
  screenshots/
  CONTENT.md
game/
  autoload/
  core/
  scenes/
  src/
  tests/
  BusSimulator.csproj
  export_presets.cfg
  icon.svg
  icon.svg.import
  project.godot
third_party/
  TruckLib/
tools/
  font_build.py
  font_tnum.py
  font_tracking.py
  update_manifest.py
.gitignore
AGENTS.md
README.md
skills-lock.json
```

## Documentation

| Resource | Description |
|----------|-------------|
| [AGENTS.md](AGENTS.md) | The engineering rulebook: architecture invariants, the CLI-only workflow, the GDScript pitfalls, CI and the tag-based release design |
| [docs/CONTENT.md](docs/CONTENT.md) | The full content documentation: archive formats, the `gameplay.json` sidecar, the cache, licensing and the Android plan |
| [Releases](https://github.com/RohanDaCoder/BusSimulator/releases) | Tag-based releases: Windows + Linux exports, `SHA256SUMS.txt`, and the self-updater manifest `bs_update.json` |

## Contributing

Contributions go through the usual branch → pull-request flow. Read [AGENTS.md](AGENTS.md) first — it is the rulebook this repo runs on: English only, CLI-only development (the editor GUI is never needed), the mandatory test gate, and tag-only releases. The tooling skills are tracked in `skills-lock.json`; `npx skills install` restores them on a fresh clone.

<a href="https://github.com/RohanDaCoder/BusSimulator/graphs/contributors">
  <img src="https://contrib.rocks/image?repo=RohanDaCoder/BusSimulator" />
</a>

## License

The engine code in this repository is distributed under **GPL-2.0**: the C# content layer links the vendored [TruckLib](third_party/TruckLib/) (`third_party/TruckLib/LICENSE`), so binary distributions must ship the corresponding source. The full statement is in [docs/CONTENT.md](docs/CONTENT.md#licensing). BSN mod assets are **not** licensed to this project and are never committed, vendored or redistributed — the engine reads them from wherever the player installed them.

---

<div align="center">

[![Star History Chart](https://api.star-history.com/svg?repos=RohanDaCoder/BusSimulator&type=Date)](https://star-history.com/#RohanDaCoder/BusSimulator&Date)

</div>
