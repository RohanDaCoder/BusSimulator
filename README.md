# Bus Simulator — Engine (Godot 4.7.2, desktop)

A clean-room bus-simulator engine — **Godot 4.7.2 (.NET, GDScript + C#),
desktop-first (Linux + Windows)**. The model is
[reVC](https://github.com/mrxenginner/reVC) (the open GTA:VC engine):
**this repository is only an engine — it ships no game content at all.**
Maps, roads, terrain, buildings, stops, buses, sounds and gameplay values
ALL come from the SCS mod archives each player provides (ETS2 1.48 content
— a directory of `.scs` files plus a small `gameplay.json` sidecar; the BSN
Bangladesh mod is the reference source). The engine is English-first and
content-agnostic: any world, any bus, any currency — the content decides
([docs/CONTENT.md](docs/CONTENT.md) documents the formats, the cache, the
licensing and the Android plan).

> Formerly a Bevy/wasm web build; the web target was dropped with the
> engine rewrite (see AGENTS.md §6 for the reasons — threaded wasm needs
> COOP/COEP headers GitHub Pages doesn't give). Desktop-first now.

## Quick start (player)

1. Put the mod's `.scs` archives in one directory (map + models +
   definitions + the assets that contain your bus), plus the optional
   `gameplay.json` sidecar (economy, stops, spawn — see
   [docs/CONTENT.md](docs/CONTENT.md)). For the BSN mod, the file list is
   published at <https://aramit.org/manifest.json>; verify sizes/hashes
   against it. No build step — the engine reads the archives directly.

2. Run the engine with the content:
   ```
   godot --path game -- --scs=/path/to/my-content
   ```
   …or use a release export and load the directory in **Load Content…**
   (directory, URL of a .zip of archives, or one of your recent content
   sets — the last one is remembered across runs).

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
| `--scs=DIR` / `--url=URL` | load content at boot (a local directory / a .zip download) |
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
python3 tools/font_build.py                # first: UI fonts (generated, never committed — needs fonttools)
dotnet build game/BusSimulator.csproj      # the C# content layer (TruckLib vendored; .NET 8 SDK)
godot --headless --path game --import      # then: class cache
godot --headless --path game res://tests/test_scene.tscn   # 190 checks, exit-code gate
godot --headless --path game res://tests/test_scene.tscn -- --scs=/path/to/content  # + the real-content integration
```

The suite parses every script in the project, unit-tests the SCS archive
loaders (union index, duplicate hash, wrong map version, stale caches) and
asset converters (PMD/PMG mirroring, MAT/TOBJ/BC1 DDS, PMC collision), the
road network (including the deterministic traffic LCG), writes a synthetic
`.scs` content set on the fly (a v898 map ZIP plus a HashFS assets archive
with real-world quirks), verifies the full screen flow (title → load
content → auto-close → drive → pause → settings) and boots the whole app on
the synthetic set, then — with `--scs=` — loads the player's real archives,
builds the world and smoke-drives the bus.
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
