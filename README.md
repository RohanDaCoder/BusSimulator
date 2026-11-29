# Bus Simulator Indonesia — Windows Port

[![Build & Test](https://github.com/RohanDaCoder/BusSimulator/actions/workflows/build.yml/badge.svg)](https://github.com/RohanDaCoder/BusSimulator/actions/workflows/build.yml)

A **native Windows remake** of *Bus Simulator Indonesia* (BUSSID, `com.maleo.bussimulatorid`
4.7.1 by Maleo), rebuilt from scratch in **Unity 2022.3.62f2 LTS with native C# code** —
the same engine version the Android game is built with. This is **not an emulator wrapper**:
the gameplay (driving physics, gearbox, doors, fares, route, fuel, day/night) is written
fresh in C# targeting Windows, and the original game's own AssetBundles can be pulled in
locally through the included extraction pipeline.

The porting decision is evidence-based — see [docs/PORTING_ANALYSIS.md](docs/PORTING_ANALYSIS.md)
for the full analysis of the original XAPK (915,100,004 bytes, SHA-256
`72d48d89…304ce4`, IL2CPP ARM64-only, 114,526 recovered C# methods) and why a native
Unity-for-Windows rebuild was chosen over WSA (retired by Microsoft in March 2025),
emulation, or binary translation (no x64 code exists anywhere in the package).

## Status — Milestone 1 vertical slice

Working right now, with **zero committed art assets** (everything below is generated
from code at runtime):

- Drivable 11 m bus: 6-wheel physics (front steering, 4 driven wheels), automatic gearbox
  with manual override, reverse from standstill, engine braking, RPM governor, speed limiter
- Sliding doors with the classic **driving interlock** (no moving with doors open), turn
  signals with clicker, horn, automatic headlights
- Procedural ~1.4 km ring road with 8 named halts (platform, shelter, sign, waiting
  passengers), depot with fuel pump, trees and buildings — Indonesian left-hand traffic,
  doors on the left
- Route loop gameplay: stop at the green beacon, doors open, passengers alight and board
  with per-passenger **fares** (base + per-km, capped), route completion = day summary
- **Fuel economy**: diesel burn while driving, refuel at the depot pump, engine dies when
  the tank is empty
- Day/night cycle (24 h per 24 real minutes) with dawn/dusk colors
- HUD in **English and Bahasa Indonesia**: money, day/clock, passengers, fuel, next stop +
  distance + ETA + compass, speed, gear, RPM bar, blinkers, toasts, contextual prompts,
  pause menu; per-boarding money ticker
- Camera: chase (orbit/zoom with the mouse), driver cockpit, front bumper
- Save/load (money, day, fuel, passengers, station) + an editable `game-config.json`
- 19 EditMode unit tests over the pure gameplay math (fares, drivetrain, fuel burn,
  formatting, save roundtrip)

## Quickstart

### A. Get the Windows build from CI (recommended)

1. Follow [docs/CI_BUILD.md](docs/CI_BUILD.md) once: add the `UNITY_LICENSE` secret and set
   `CI_ENABLED=true`.
2. Run the **Build & Test** workflow (Actions tab → *Build & Test* → *Run workflow*), or
   push to `main`.
3. Download the `BusSimulator-Windows-x64` artifact and run the `.exe`.

### B. Run it in the Unity editor

1. Install [Unity Hub](https://unity.com/download) and the exact editor version
   **2022.3.62f2 LTS** (the version the original game is built with).
2. Open this repository folder as a project, wait for the import (the editor script
   `ProjectGuarantee` configures settings and the build scene automatically).
3. Open `Assets/_BusSim/Scenes/Main.unity` and press **Play**.

### C. Bring in the original game's assets (optional, local only)

With your own copy of the game's XAPK on your PC:

```powershell
.\tools\extract-assets.ps1 -XapkPath C:\Downloads\BusSimulatorIndonesia_4.7.1.xapk -ListPacks
.\tools\extract-assets.ps1 -XapkPath C:\Downloads\BusSimulatorIndonesia_4.7.1.xapk -Packs d_bali
```

Textures, meshes and typetrees land in `Assets/_BusSim/Content/` (gitignored — game
assets are Maleo's, for personal use only). Details, verified pack inventory and the
Unity integration recipe: [docs/ASSET_EXTRACTION.md](docs/ASSET_EXTRACTION.md).

## Controls

| Action | Keyboard | Gamepad |
| --- | --- | --- |
| Accelerate / brake (reverse from standstill) | `W` / `S` | Left stick Y |
| Steer | `A` `D` or arrows | Left stick X |
| Handbrake | `Space` | A |
| Doors | `E` | X |
| Camera (chase → driver → bumper) | `C` | Y |
| Horn | `H` | B |
| Headlights | `F` | — (automatic at dusk) |
| Turn signals | `,` / `.` | — |
| Gear down / up (manual mode) | `[` / `]` | LB / RB |
| Back to depot | `R` | — |
| Orbit / zoom camera | Right mouse + move / scroll | — |
| Help overlay | `F1` | Back |
| Pause / menu | `Esc` | Start |

The bus starts at the depot. Follow the green beacon to the next halt, stop close to the
platform, let passengers board, close the doors and drive on. Watch the fuel gauge —
refuel by parking next to the depot pump.

## Repository layout

```
Assets/_BusSim
  Scenes/Main.unity            # camera + light + GameRoot(Bootstrap) — the game builds itself
  Scripts/                     # BusSim.Runtime assembly (C#, ~3,000 lines)
    Core/                      #   Bootstrap, GameManager, GameConfig, Loc/Fmt
    Input/                     #   InputReader (keyboard + mouse + gamepad)
    Vehicle/                   #   BusController, BusDrivetrain, BusVisual, BusAudio
    CameraRig/                 #   ChaseCameraController
    Gameplay/                  #   RouteManager, StationStop, PassengerEconomy, FuelSystem, DayNightCycle
    World/                     #   TestTrackBuilder (procedural ring road + halts + depot)
    UI/                        #   HUDController (+ UiFonts)
    Persistence/               #   SaveSystem (JSON)
  Editor/                      # ProjectGuarantee (editor-only settings guard)
  Tests/EditMode/              # 19 unit tests over the pure gameplay math
  Resources/Materials/         # 23 Standard-shader materials
.github/workflows/build.yml    # game-ci: EditMode tests + Windows x64 build
tools/                         # extract-assets.ps1 / extract_assets.py / publish.ps1
docs/                          # analysis, roadmap, CI setup, architecture, raw analysis data
```

## Publishing this repository

The project was assembled in a sandbox without GitHub credentials, so the push is a
one-liner from your PC:

```powershell
.\tools\publish.ps1                    # commits (if needed) and pushes to
                                       # https://github.com/RohanDaCoder/BusSimulator
```

Any other machine works too: `git init -b main`, commit, add remote, push. The repo is
prepared so `.gitignore` keeps the XAPK, split APKs, native libs and extracted game
content out — verify with `git status` before pushing.

## Legal

- This repository contains **original code and no Maleo game assets**. The XAPK, split
  APKs, native libraries, textures, meshes and sounds of *Bus Simulator Indonesia* remain
  the property of Maleo.
- The extraction pipeline is for **your own legally obtained copy** of the game, for
  personal study and interoperability. Never commit or redistribute extracted assets.
- Code: MIT (see [LICENSE](LICENSE)).

## Documentation

- [Porting analysis](docs/PORTING_ANALYSIS.md) — what is inside the XAPK and why this approach
- [Roadmap](docs/ROADMAP.md) — from this vertical slice to a full port
- [Asset extraction](docs/ASSET_EXTRACTION.md) — pipeline usage + verified pack inventory
- [CI build](docs/CI_BUILD.md) — license activation, secrets, artifacts
- [Architecture](docs/ARCHITECTURE.md) — how the systems fit together
