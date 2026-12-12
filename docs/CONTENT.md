# Content: direct SCS (.scs) loading

This engine ships **no content** (the reVC model). Everything — map, bus,
models, materials, textures, sounds — comes from a **content directory** of
SCS archive files the player provides, loaded directly (no packing step,
no conversion tooling to run first):

```
my-content/
  BSN MAP.scs          # the map archive — a ZIP containing map/<name>.mbd + sectors
  BSN ASSETS 01..NN.scs # HashFS ("SCS#") archives — models, textures, defs
  BSNMODELS.scs
  BSN DEFINATION.scs
  gameplay.json        # optional sidecar (see below)
```

Point **Load Content…** at the directory (or launch with
`--scs=/path/to/my-content`). The last loaded directory is remembered and
reloads on the next launch; a fresh install with no remembered directory
falls back to the default content folder — the standard ETS2 mod location
`C:\Users\User\Documents\Euro Truck Simulator 2\mod` — auto-loaded at boot
when present and prefilled in the load screen's path field. `--url=`
downloads a `.zip` of `.scs` archives and unpacks it into a content
directory.

## Where to get content (BSN)

The BSN mod's files are listed by the community manifest at
<https://aramit.org/manifest.json> (`game_version_required: 1.48`). Download
**only** the archives it names — at minimum the MAP, MODELS and DEFINATION
archives plus the ASSETS archive(s) containing the vehicle you want to drive
(`/vehicle/truck/laksanasr2ep4_uni/` is the Laksana Legacy SR2 XDD,
`man.sr2xhd`) — and verify each file's size + SHA-256 against the manifest
before use. **Never commit, vendor or redistribute BSN assets** — not in this
repository, not in releases, not in CI caches. The engine is content-agnostic:
it reads whatever valid archives it is pointed at and ships none of them.

Note: the manifest's `BSN MAP.scs` URL (and the whole `amit7.2.3` file set)
was dead at the time of the refactor (HTTP 404; the current archive set
spans `BSN ASSETS 01–08`, `BSN DEFINATION.scs` and `BSNMODELS.scs`, but the
map archive is not publicly hosted anymore). Without the map archive the
engine runs the documented fallbacks: no world geometry, the fallback bus
body, and a clear, actionable error in the log.

## What is read

| Data | Source | Notes |
| --- | --- | --- |
| Map | `map/<name>.mbd` + `map/<name>/` sectors in the map ZIP | **Map format 898 only** (ETS2 1.47–1.48). Other versions are rejected with the version named. |
| Static geometry | `Model` / `Buildings` map items → `model/**/*.sii` units → `.pmd`/`.pmg` pairs | one `ArrayMesh` per model, batched into per-region MultiMeshes |
| Collision | `.pmc` proxies of the placed models | sphere/cylinder/box locators become XZ circles (the solids-circle model, AGENTS.md §3) |
| Roads | `Road` items | road ribbons for rendering + samples for the deterministic traffic network |
| Terrain | `Terrain` item vertices | sparse ground-height grid (nearest-sample query) |
| Bus stops / fuel | map `BusStop`/`FuelPump` items, sidecar overrides | sidecar wins |
| The player bus | `def/vehicle/truck/<name>` accessory units (`.ext_model`/`model` refs) or the sidecar's explicit model list | PMD/PMG geometry, PMC collision, materials, wheels and interior |
| Materials | `.mat` (SII) → `.tobj` → `.dds` | BC1/DXT1, BC3/DXT5, BC5/ATI2 + common uncompressed layouts |
| Sounds | `.ogg` in well-known horn/engine locations | optional |

Coordinate convention (unchanged from the .bspk era): SCS is left-handed,
the engine right-handed — positions mirror X (`x' = -x`), triangle winding
flips, UV V flips (`v' = 1 - v`). All of that happens inside the content
layer; gameplay code never mirrors by hand.

## The gameplay.json sidecar

A small, optional, human-written JSON next to the archives — the only file
of a content set written *for this engine* (the archives stay exactly as the
player installed them):

```json
{
  "format": 1,
  "name": "BSN Bangladesh",
  "map": "bsnnew",
  "vehicle": {
    "name": "man.sr2xhd",
    "models": ["/vehicle/truck/laksanasr2ep4_uni/upgrade/spion_1_ex"],
    "wheels": [ {"pos": [1.1, 0.55, 4.2], "radius": 0.55, "steered": true} ]
  },
  "spawn": {"pos": [4.0, 0.0, 20.0], "yaw": 3.14159},
  "stops": [ {"name": "Depot Stop", "pos": [8.0, 0.0, 40.0], "radius": 10.0} ],
  "fuel_stations": [ {"name": "Depot Fuel", "pos": [-8.0, 0.0, 30.0]} ],
  "economy": {"fare": 3500, "crash_cost": 10000, "start_money": 50000,
               "board_batch": 6, "fuel_refill_cost": 2000,
               "currency_symbol": "", "traffic_count": 12,
               "traffic_speed_kmh": 40},
  "sky_color": [0.55, 0.72, 0.94], "ambient_color": [1.0, 0.98, 0.92]
}
```

Positions are in SOURCE (left-handed) coordinates — the loader mirrors them
like every other content path. A present-but-malformed sidecar rejects the
load with a readable reason; a missing one is fine (documented defaults,
map-native stops).

## The cache

Converted assets are cached under `user://cache/<mod-hash>-v<version>/`:

- `<mod-hash>` — SHA-256 over every archive's index identity (name + entry
  table digest), so **any** content change means a fresh cache;
- `-v<version>` — the engine version (`application/config/version`), so an
  engine upgrade re-converts;
- meshes as `.res` (binary ArrayMesh), textures as `.png`, keyed by the
  asset path.

A corrupt or stale cache entry is never a crash — it is ignored and rebuilt.

## Streaming

Map items are grouped into 300 m regions at load; each region's MultiMeshes
hang under one `Node3D`. The world toggles region visibility around the bus
every physics frame (radius 700 m) — far geometry costs no draw calls and
the region never rebuilds nodes.

## Licensing

- **TruckLib** (vendored under `third_party/TruckLib/`) is **GPL-2.0**
  (see its `LICENSE` and `README.vendored.md` for the pin and the local
  patches). Because the C# content layer links TruckLib, **binary
  distributions of this game must comply with GPL-2.0**: ship the
  corresponding source (this repository + the vendored TruckLib tree) with
  every binary release. The GDScript game code in this repository is
  therefore distributed under GPL-2.0 as well for release builds.
- **BSN assets are NOT licensed to this project.** They stay wherever the
  player put them; nothing here commits, vendors or redistributes them.
- The synthetic test fixtures (`game/src/Content/Fixtures/`) are generated
  in code and contain no third-party assets.

## Android plan

The content layer is plain C# over streams, so it runs anywhere the Godot
.NET runtime does. The Android export needs: the .NET 9+ SDK (the generated
csproj switches to `net9.0` for Android), the Godot 4 export templates with
mono support, and a content picker (the sandboxed app data dir replaces
arbitrary filesystem paths — SAF directory access maps onto the same
`ScsContent.OpenDir`). The cache directory moves with `user://` automatically.
Desktop-first remains the priority; Android is the next milestone.

A gradle-build debug APK smoke was verified on 4.7.2 .NET (arm64-v8a only —
.NET runtime packs for `linux-bionic-arm` are not published, so
`armeabi-v7a` stays off in the preset): the export requires ETC2/ASTC
texture compression (already on in `project.godot`), the installed android
source template (`game/android/build/`, generated — the marker
`game/android/.build_version` must match the engine version), a full JDK
(`javac`, not a JRE), and the Android SDK. The APK carried the arm64 godot
library and the `net9.0` `BusSimulator.dll` + `GodotSharp.dll` assemblies.
