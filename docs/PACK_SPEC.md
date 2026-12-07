# .bspk Resource Pack Specification — format 2

**Status:** implemented (reader: `game/core/bspk_pack.gd (BspkPack container, BspkValidate shapes, Bmsh codec)` + `game/scenes/world/world.gd`,
reference builder: `tools/bussid_pack.py` ≥ 0.6)
**Engine:** Bus Simulator (Godot 4.7.2, desktop-first)

A `.bspk` ("Bus Simulator pack") is a **ZIP archive** that provides *all*
playable content for the engine: the map (terrain, roads, buildings,
vegetation), the player bus, AI traffic vehicles, sounds, and the gameplay
economy values. The engine itself ships **no content** (the reVC model) —
without a pack there is nothing to drive.

Packs are personal, user-built artifacts: the reference builder converts the
user's own copy of a bus-simulator game (XAPK) into a pack. Nothing here
assumes any particular source game, though — any tool that writes the format
below is a valid pack builder (§12 has a from-scratch example).

---

## Contents

1. [Container](#1-container)
2. [Filesystem layout](#2-filesystem-layout)
3. [manifest.json](#3-manifestjson)
4. [The map section](#4-the-map-section)
5. [Bus definition](#5-bus-definition)
6. [gameplay.json](#6-gameplayjson)
7. [BMSH binary mesh format](#7-bmsh-binary-mesh-format)
8. [Textures, materials and audio](#8-textures-materials-and-audio)
9. [Coordinate system](#9-coordinate-system)
10. [The ground height grid](#10-the-ground-height-grid)
11. [Roads, stops and gameplay zones](#11-roads-stops-and-gameplay-zones)
12. [A complete minimal pack](#12-a-complete-minimal-pack)
13. [Loading pipeline and validation](#13-loading-pipeline-and-validation)
14. [Legacy keys and versioning](#14-legacy-keys-and-versioning)
15. [Building packs with the reference tool](#15-building-packs-with-the-reference-tool)

---

## 1. Container

| Property | Value |
| --- | --- |
| Format | ZIP archive, extension `.bspk` |
| Entry compression | `STORED` or `DEFLATE` (both verified against the reference tool) |
| Entry paths | `/`-separated, relative, no leading slash (ZIP standard) |
| Encoding | UTF-8 |
| Mandatory entry | `manifest.json` at the archive root |

The extension is only a convention for the engine's file dialogs — the
engine accepts any file whose contents are a ZIP with a valid
`manifest.json`. Loading is a two-step (§13): the archive is staged to
`user://_loaded_pack.zip` and loaded through Godot's resource-pack loader,
because that loader only accepts paths ending in `.pck` or `.zip`. Keep that
indirection in mind when hand-feeding files to the engine programmatically.

## 2. Filesystem layout

```
manifest.json            format/name/buses/map/audio/gameplay pointers (§3)
gameplay.json           economy values (§6)
buses/bus0/bus.json     the bus: name, dims, wheels, top speed (§5)
buses/bus0/parts.json   the bus's visual parts (§5)
buses/bus0/p0.bmsh…     binary meshes for the parts (§7)
buses/bus0/t0.png…      livery textures for the parts (§8)
map/m0.bmsh…            every unique mesh in the map scene (§7)
map/t0.png / t0.jpg…    every unique texture in the map scene (§8)
map/terrain.bmsh        terrain heightmap mesh, when extractable (§7, §11)
map/heights.bin         raw u16 ground-height grid (§10)
audio/horn.wav          horn sound (§8)
audio/engine.wav        engine loop (§8)
```

File names inside `buses/` and `map/` are **not** semantic — the manifest and
the JSON sections reference them by their exact archive path. Only the paths
listed in JSON are ever read; unreferenced entries are dead weight (the
reference tool writes only referenced files).

## 3. manifest.json

The pack's root document. Every field the engine reads:

| Key | Type | Meaning |
| --- | --- | --- |
| `format` | int | **2** (this spec). The engine does not currently gate on it, but builders must write it for future compatibility. |
| `name` | string | Pack display name (shown on the title screen manifest). |
| `source` | string | Free-form provenance (the input file the pack was built from). |
| `created` | string | Free-form creation timestamp. |
| `packer` | string | Builder identity + version, e.g. `"bussid_pack.py 0.6"`. |
| `unity_version` | string | Provenance: the source engine version, if any. |
| `buses` | string[] | Bus directory paths, e.g. `["buses/bus0"]`. Only the **first** entry is loaded. Legacy packs may write the bare id `"bus0"` — the engine normalizes both. |
| `map` | object | The map section (§4). May be `{}` for a bus-only pack. |
| `audio` | object | `{ "horn": <path>, "engine": <path> }`; either key may be missing. |
| `gameplay` | string | Path to the gameplay JSON (usually `"gameplay.json"`); optional. |

Unknown keys are ignored — forward-compatible by convention.

The `map` object may also be **absent or `null`** (JSON `null`): the engine
treats that as "no scene" and the pack cannot be driven (a bus without a
world).

## 4. The map section

`manifest.json` → `"map"`. All positions are in **source-world coordinates**
(§9). Every key is optional unless marked required.

| Key | Type | Meaning |
| --- | --- | --- |
| `name` | string | Map display name (title screen, HUD). |
| `sky_color` | float[3] | Linear sRGB background color, 0..1+. Default `[0.55, 0.72, 0.94]`. |
| `ambient_color` | float[3] | Ambient light color. Default `[1.0, 0.98, 0.92]`. |
| `instances` | object[] | The scene: every placed object (below). **Required** for a drivable map (or `terrain`). |
| `stops` | object[] | Bus stop zones (below). Legacy key: `haltes`. |
| `fuel_stations` | object[] | Refuel points (below). Legacy key: `spbu`. |
| `solids` | object[] | Invisible collision circles (below). |
| `terrain` | object | Terrain (below). |
| `heightmap` | object | Ground-height grid (§10). |
| `traffic` | object[] | AI traffic vehicle models (below). |
| `spawn` | object | Player bus spawn placement (below). |
| `grass_texture` | string | Fallback ground texture path (used when `terrain` has no texture). |
| `stop_names` | string[] | Legacy name pool for stops without names (§14). |
| `scene_stats` | object | Builder statistics; ignored by the engine. |

### 4.1 `instances[]` — the scene

```json
{
  "name": "Rumah_12",             // informational; also feeds road-marker
                                  // detection (§11) and collider naming
  "mesh": "map/m17.bmsh",         // required: archive path of a BMSH mesh
  "texture": "map/t9.jpg",         // optional: archive path of a texture
  "color": [1.0, 0.9, 0.8, 1.0],   // optional: flat albedo (used when no
                                   // texture resolves); r,g,b[,a]
  "transform": { "pos": [x, y, z], "rot": [qx, qy, qz, qw], "scale": [sx, sy, sz] },
  "solid": true,                   // participates in collision
  "radius": 2.5                    // collision circle radius (m), 0 = none
}
```

`transform.rot` is a quaternion in source-world space (§9). Missing
sub-keys default to identity (`pos` 0,0,0; `rot` 0,0,0,1; `scale` 1,1,1).
`solid: true` with `radius > 0` makes the instance's origin a blocking
circle — the rules that keep roads drivable are in §11. Instances sharing a
`(mesh, texture)` pair are batched into one multi-mesh draw; instance count
in the reference packs runs to ~8,000 (the tool caps with `--max-instances`).

### 4.2 `stops[]` and `fuel_stations[]`

```json
{ "name": "Terminal Kampung Rambutan", "pos": [x, y, z] }
```

A stop is a boarding zone: stop the bus inside its radius (§11) to board
passengers and collect fares. A fuel station refuels the bus when stopped
within 8 m of it. Names are free-form pack content — the engine displays
them verbatim (and uppercases them for the HUD LED strip).

### 4.3 `solids[]`

```json
{ "pos": [x, y, z], "radius": 4.0 }
```

Static collision circles: the bus bounces off a solid when its nose enters
`radius + 2.2 m` while moving toward the center. `radius >= 9` solids near
road markers are treated as over-broad building footprints and never block
(§11).

### 4.4 `terrain`

```json
{ "mesh": "map/terrain.bmsh", "texture": "map/grass.png",
  "size": [2000.0, 50.0, 2000.0], "pos": [0.0, 0.0, 0.0] }
```

Either a real heightmap mesh (`mesh` + optional `texture`, placed at `pos`,
rendered as-is) or — when `mesh` is absent — a ground plane of `size` with
the `texture` (or the map's `grass_texture`). A pack without `terrain` gets
the engine's neutral ground.

### 4.5 `traffic[]`

```json
{ "mesh": "map/m240.bmsh", "texture": "map/t12.png", "color": [1, 0, 0, 1] }
```

Car models the engine drives itself along the road network (§11): the model
is placed, steered and recycled by the engine; the pack contributes nothing
but geometry and looks. `texture`/`color` resolve like an instance's.

### 4.6 `spawn`

```json
{ "pos": [x, y, z], "rot": [0.0, sin(yaw/2), 0.0, cos(yaw/2)] }
```

The player bus's start placement. Yaw is around the source world's up axis,
`0` facing +Z. Pitch and roll are ignored (the engine flattens the bus).
Without `spawn`, the engine starts the bus at its config fallback.

## 5. Bus definition

`manifest.buses[0]` points at a bus directory with two JSON files.

### 5.1 `bus.json`

| Key | Type | Meaning |
| --- | --- | --- |
| `name` | string | Display name (title screen manifest). |
| `dims` | object | `{ "length": m, "width": m, "height": m, "center": [x,y,z] }` — used for camera framing, collision and wheel estimation. |
| `max_speed_kmh` | float | Top speed in km/h (clamped to ≥ 20 km/h by the engine). |
| `wheels` | object[] | `[{ "pos": [x,y,z], "radius": m, "steered": bool, "driven": bool }]` in **source** coordinates (mirrored like everything else, §9). `driven` is accepted and currently unused. Fewer than 4 entries → the engine estimates 4 wheels from `dims` instead. |

### 5.2 `parts.json`

An array of visual parts, composed by the engine in the bus's local space:

```json
[ { "mesh": "buses/bus0/p0.bmsh", "texture": "buses/bus0/t0.png",
    "color": null, "transform": { ...instance transform... } } ]
```

Parts with a missing/corrupt mesh file are skipped. **Collider-gizmo
spotting:** a part whose scaled bounding box dwarfs the bus
(`width × 1.35`, `length × 1.35`, `height × 2.5`) is a physics gizmo riding
along in the source data, not bodywork — the engine skips it. Do not
pre-filter such parts in a builder; the rule is engine-side.

## 6. gameplay.json

Plain JSON at the path named by `manifest.gameplay`. All keys optional;
engine defaults shown. These values become the run's economy.

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `fare` | int | `3500` | Money per boarded passenger. |
| `crash_cost` | int | `10000` | Money lost per collision. |
| `start_money` | int | `50000` | Starting cash. |
| `board_batch` | int | `6` | Max passengers boarding per stop. |
| `fuel_refill_cost` | int | `2000` | Cost of refueling to full. Legacy key: `spbu_refill_cost`. |
| `currency_symbol` | string | `""` | Optional display symbol, e.g. `"Rp"` — the *engine* is currency-agnostic; the symbol is pack content. Format: `"Rp 21,000"` / `"21,000"`. |

Two engine-side values (not pack-overridable today): `traffic_count` (12)
and `traffic_speed_kmh` (40.0). The reference tool also writes
`--fare/--crash-cost/--start-money/--fuel-cost` here.

## 7. BMSH binary mesh format

Little-endian throughout. One mesh per file.

```
offset  size  field
0       4     magic  = "BMSH" (u32 LE 0x48534D42)
4       4     version = 1
8       4     flags   bit 0 (1) = normals present
                      bit 1 (2) = uv0 present
12      4     vertex_count  (u32, must be > 0)
16      4     index_count   (u32, must be > 0 and divisible by 3)
20      12×N  positions   f32 x, y, z  (source-world space, §9)
+       12×N  normals     f32 x, y, z  (only if flags & 1; zero-length
                                        normals are replaced with UP)
+       8×N   uv0         f32 u, v     (only if flags & 2)
+       4×M   indices     u32 (each < vertex_count)
```

Triangulated only (`index_count % 3 == 0`). Vertex attributes must carry
exactly `vertex_count` entries — pad with defaults rather than truncating
(the reference tool pads normals to `(0,1,0)` and uvs to `(0.5, 0.5)`).
Submeshes are flattened into one index list in order.

**Winding:** the pack stores indices wound for **counter-clockwise front
faces** (as a right-handed engine's mesh importers expect). Godot renders
clockwise fronts, so the engine flips the winding at parse time. A mesh
without normals is expanded to per-face vertices with flat-computed normals
(no lighting artifacts on hard-edged geometry).

## 8. Textures, materials and audio

**Textures** are PNG (with alpha, e.g. liveries) or JPEG (opaque map
textures — 3–5× smaller). The engine picks the decoder from the file's
magic bytes, **not** the extension. Resolution is the builder's choice; the
reference tool caps at 512 px (`--max-tex`) and pre-mirrors images on X to
stay readable after the world mirror (§9). Materials are simple albedo:
texture when the file exists, else the part's `color`, else neutral gray
(0.8); roughness fixed at 0.72.

**Audio** is WAV (PCM; `AudioStreamWAV`-loadable). `manifest.audio.horn`
plays on the horn key; `manifest.audio.engine` loops continuously with
pitch scaled to the bus speed. Both are optional.

## 9. Coordinate system

Source worlds are typically **left-handed** (Unity: +Y up, +Z forward); the
engine is **right-handed** (Godot: +Y up, −Z forward, but the port keeps
the old engine's +Z-forward bus convention). The pack stores everything in
**source-world space**, and the engine applies exactly three conversions —
never mirror anything yourself in gameplay code:

1. **Meshes** (`parse_bmsh` reads): positions stored with **X negated**
   and winding reversed by the builder (right-handed import convention);
   the engine flips the winding once more for Godot's clockwise fronts.
2. **Transforms** (`BspkPack.to_transform`): `pos' = (−x, y, z)`,
   quaternion `(qx, −qy, −qz, qw)` (i.e. mirroring the X axis), scale
   applied to the basis, in that order.
3. **UVs** (`Bmsh.parse`): stored in Unity's bottom-left origin (V up);
   the engine samples from the top-left (V down), so the parser flips V
   (`v' = 1 − v`). Together with the builder's X image pre-mirror, both
   texture axes come out correct.

The bus model's nose is local **+Z**; forward is `(sin(yaw), 0, cos(yaw))`,
rebuilt from `yaw` every frame. The bus's `spawn.rot` is reduced to yaw
only (pitch/roll flattened). Traffic keeps left-hand lanes (2.4–3.3 m
offset), matching the source material.

## 10. The ground height grid

`map.heightmap` gives the engine a dense, cheap ground-following sample
source — denser and cheaper than ray-casting mesh soup:

```json
{ "file": "map/heights.bin", "w": 640, "h": 640,
  "x0": -3200.0, "z0": -3200.0, "cell": 10.0,
  "y_min": 0.0, "y_scale": 0.0023 }
```

- `file` — raw `u16` little-endian heights, **row-major**, `w × h` entries:
  index `iz * w + ix` (the file must hold at least `w*h*2` bytes).
- `x0`, `z0` — world position of cell (0,0)'s **top-left corner** in
  source coordinates.
- `cell` — cell size in meters.
- `y_min`, `y_scale` — height = `y_min + sample * y_scale`.

The engine samples bilinearly with the X mirror applied
(`fx = (−x − x0)/cell − 0.5`, `fz = (z − z0)/cell − 0.5`), clamping to the
grid edges. The bus follows the sampled height with an exponential ease —
no snapping on cell boundaries. Build the grid by sampling the **top
surface** of every instance mesh (the reference tool rasterizes each
instance's triangles into the grid).

## 11. Roads, stops and gameplay zones

**Road markers.** The road network is traced from scene instances whose
`name` contains (case-insensitive) any of: `roadfence`, `roadcrack`,
`signrute`, `signpertigaan`, `barikade`. Each marker contributes
`(x, z, yaw)`; the engine buckets them into 16 m grid cells. Traffic steers
toward the local marker centroid and heading — markers define drivable
road, nothing else does. A map needs **≥ 8 markers** for AI traffic to spawn.

**Marker yaw ambiguity.** A fence line's heading is ambiguous by 180°; the
engine resolves every marker toward a reference yaw at sample time, so a
single line never flips the perceived direction.

**Stop zones.** A stop's boarding radius comes from the map's own collider:
a `solids[]` entry within **2.5 m** of a stop's position is that stop's
interaction zone (up to ~15 m); without one the default radius is 9.5 m.
Board when the bus is inside the radius at < 0.6 m/s; boarding takes 1.1 s,
then `min(waiting, board_batch)` passengers board at `fare` each. When
every stop has been served, the route restarts (all stops become unserved
again).

**Fuel stations.** Stop within 8 m of one at < 0.6 m/s with fuel < 99% to
refuel to full for `fuel_refill_cost`.

**Collision exceptions.** All `solids[]` block the bus **except**:
a solid within 2.5 m of a stop or fuel station (it is their zone), and a
`radius >= 9` solid whose circle comes within `radius + 6` of any road
marker (an over-broad building footprint that would cover the road).

**Traffic behavior (engine-side).** `traffic_count` cars distributed over
the `traffic[]` models, spawned on the road near the player's spawn; cars
drive `traffic_speed_kmh` ±10%, keep a 2.4–3.3 m left lane offset, and are
recycled (deterministically, §14) to a fresh road spot 90–240 m from the
bus when left ~300 m behind or off-road for 1.5 s.

## 12. A complete minimal pack

The engine's own test fixture (a working, drivable pack in ~20 entries —
also the reference for hand-built packs):

```
manifest.json:
{
  "format": 2, "name": "Synthetic Test Pack", "packer": "fixture_pack",
  "buses": ["bus0"], "gameplay": "gameplay.json", "audio": {},
  "map": {
    "name": "testmap",
    "sky_color": [0.1, 0.2, 0.3], "ambient_color": [1.0, 1.0, 1.0],
    "instances": [
      { "name": "RoadFence-1", "mesh": "map/m1.bmsh", "texture": "map/t1.png",
        "transform": {"pos": [1,0,1], "rot": [0,0,0,1], "scale": [1,1,1]},
        "solid": true, "radius": 2.0 }
    ],
    "stops":         [{ "name": "Depot Stop", "pos": [5, 0, 5] }],
    "fuel_stations": [{ "name": "Depot Fuel", "pos": [-5, 0, -5] }],
    "solids":   [{ "pos": [5, 0, 5], "radius": 3.0 }],
    "traffic":  [{ "mesh": "map/car.bmsh", "color": [1, 0, 0, 1] }],
    "grass_texture": "map/grass.png",
    "terrain":  { "size": [200, 10, 200], "pos": [0, 0, 0], "texture": "map/grass.png" },
    "heightmap": { "file": "map/heights.bin", "w": 2, "h": 2,
                   "x0": 0, "z0": 0, "cell": 10, "y_min": 0, "y_scale": 1 },
    "spawn": { "pos": [2, 0, 10], "rot": [0, 0.7071, 0, 0.7071] }
  }
}
gameplay.json:
{ "fare": 4200, "crash_cost": 9000, "start_money": 60000,
  "board_batch": 5, "fuel_refill_cost": 2500, "currency_symbol": "$" }
buses/bus0/bus.json:
{ "name": "Test Bus", "max_speed_kmh": 80,
  "dims": { "length": 10, "width": 2.5, "height": 3, "center": [0, 1.5, 0] },
  "wheels": [ {"pos": [1.1,0.5,3.5], "radius": 0.5, "steered": true, "driven": true}, ... ] }
buses/bus0/parts.json:
[ { "mesh": "buses/bus0/p1.bmsh", "texture": "buses/bus0/t1.png",
    "transform": {"pos": [0,1,0], "rot": [0,0,0,1], "scale": [1,1,1]} } ]
+ the referenced .bmsh / .png / heights.bin entries
```

(The full working code for this pack is `game/tests/helpers/
fixture_pack.gd` — with the STORED-zip writer, the BMSH writer and the
CRC32 in `tests/helpers/zip_writer.gd` / `bmsh_builder.gd`, i.e.
everything needed to build packs without the reference tool; the checks
that drive it are `game/tests/test_pack_pipeline.gd`.)

## 13. Loading pipeline and validation

1. The engine stages the pack to `user://_loaded_pack.zip` (unless the path
   already ends in `.zip`/`.pck`) and calls `load_resource_pack` — the
   `res://` overlay persists for the process lifetime, but files are only
   ever read through the **current** manifest's paths, so staleness is
   harmless in practice. One pack per process run is the supported pattern.
2. `manifest.json` must exist and parse as a JSON object.
3. **Structural validation** (below) — the load **fails with a reason**
   before anything is consumed.
4. Every referenced file (instance meshes/textures, terrain, traffic,
   audio, heightmap, bus parts) is preloaded into memory; missing files
   degrade gracefully (a skipped part, a gray material) and never fail the
   pack.
5. The pack **can drive** when it has a bus (`buses[0]` resolves to a valid
   `bus.json` object + `parts.json` array) **and** a scene
   (`instances` non-empty **or** `terrain` present).
6. A successful load: fires `pack_changed`, remembers the pack as "last"
   and "recent" (settings), and the Load Content screen closes itself. A
   rejected load never crashes: the Load Content screen stays open with
   the reason in its status line, and a `--bspack=` boot failure shows a
   toast + the reason on the title screen.

### Validation rules

An invalid or old pack is **rejected with a player-readable reason**
(`BspkPack.last_load_error`; the load screen shows it verbatim) — the engine
never crashes on malformed content. The rules, in evaluation order:

| Rejection | Reason string |
| --- | --- |
| file does not exist | `no such file: <path>` |
| not a ZIP / corrupt archive | `not a valid .bspk (ZIP) archive` |
| no `manifest.json` entry | `no manifest.json inside — not a .bspk pack` |
| manifest is not a JSON object | `manifest.json is not a JSON object` |
| `buses` is not a list (or entries not strings) | `manifest 'buses' must be a list of bus directories` |
| `map` / `audio` not an object, `gameplay` not a path string | `manifest '<key>' must be an object / a path string` |
| `instances` not a list, an entry not an object, a `mesh` not a string | `map instances[<i>] is not an object`, … |
| a transform's `pos`/`rot`/`scale` missing numbers (≥3/≥4/≥3) | `<where>: 'pos' must be an array of 3 numbers` |
| zone lists (`stops`/`haltes`, `fuel_stations`/`spbu`, `solids`) not lists or an entry lacks a 3-number `pos` | `map 'stops'[<i>] … must be an array of 3 numbers` |
| `traffic`/`terrain`/`heightmap` wrong type, heightmap scalars not numbers | `map 'terrain' must be an object`, … |
| `sky_color` / `ambient_color` not ≥3 numbers | `map: 'sky_color' must be an array of 3 numbers` |
| `spawn` not an object with ≥3 `pos` + ≥4 `rot` numbers | `map 'spawn': 'rot' must be an array of 4 numbers` |
| declared bus whose `bus.json`/`parts.json` is missing or not JSON | `bus 'buses/bus0': bus.json is missing or not a JSON object` |
| `dims` not an object, `wheels` not a list (entries need ≥3-number `pos`) | `bus '<name>': 'wheels' must be a list` |
| a parts entry not an object, or its transform malformed | `bus '<name>': parts[<i>] is not an object` |
| `gameplay.json` not a JSON object, or a value not a number / symbol not a string | `gameplay 'fare' must be a number` |

Two conventions keep old packs loadable:

- **JSON `null` means "absent"**: the reference packer writes `null` where a
  section has no data (real packs carry `"terrain": null`, `"spawn": null`,
  `"sky_color": null`). Null-valued keys are treated as missing — never as
  malformed.
- **Missing keys are fine** — the documented defaults apply. Only keys that
  are *present with the wrong shape* (wrong type, truncated arrays,
  non-numeric values) are rejected.

The full battery of these rejections is
`game/tests/test_invalid_packs.gd` (21 malformed variants written by
tests/helpers/invalid_pack.gd, plus the bare-`"buses"`-string and
JSON-null compatibility checks), which runs in every CI gate.

## 14. Legacy keys and versioning

The format is English-canonical; a few keys from older builders (≤ 0.5)
remain accepted as **read-only aliases**, so existing packs keep loading:

| Canonical | Legacy alias | Since |
| --- | --- | --- |
| `map.stops` | `map.haltes` | format 2 / packer 0.6 |
| `map.fuel_stations` | `map.spbu` | format 2 / packer 0.6 |
| `gameplay.fuel_refill_cost` | `gameplay.spbu_refill_cost` | format 2 / packer 0.6 |
| `manifest.buses[i] = "buses/bus0"` | `"bus0"` | format 2 / packer 0.5 |
| `map.stop_names[]` stop-name pool | (no canonical) | format 1 |

`stop_names` pools names for stops that lack one — the engine cycles
`stop_names[index % pool.size()]`. New packs should simply name their stops.
Stop fallback display name when neither exists: `"Stop <index+1>"`.

**Determinism note (multiplayer):** traffic placement and recycling stream
from a fixed linear congruential generator (golden-ratio increment, Knuth
multipliers, 32-bit window over the u32 range) shared by every peer —
builders don't touch it, but pack *content* order (instance order, stop
order) feeds world construction and must be stable for future synchronized
sessions. Keep builder output deterministic (no dict-order or random
iteration in builders).

## 15. Building packs with the reference tool

`tools/bussid_pack.py` converts a bus-simulator **XAPK** (also: APK, a
folder of APKs, or a URL) into a pack:

```sh
pip install UnityPy                       # pulls Pillow/numpy
python3 tools/bussid_pack.py pack GameName_4.7.1.xapk
python3 tools/bussid_pack.py pack src.xapk -o my.bspk --bus "Jetbus 2" \
    --scene level7 --max-instances 4000 --fare 3500 --fuel-cost 2000
python3 tools/bussid_pack.py inspect my.bspk     # dump the manifest + files
python3 tools/bussid_pack.py serve my.bspk        # http://localhost:8080 for --url=
```

What it extracts: the real map scene (every instance with its real
transform, terrain + height grid, stops at their real positions, fuel
stations, AI-traffic vehicle models), the chosen bus (mesh parts + livery
textures + wheel spec), the source game's sky/ambient colors, horn/engine
sounds, and gameplay values. Key options:

| Option | Effect |
| --- | --- |
| `--bus NAME` / `--all-buses` | pick a bus family by name / export every candidate (`--list-buses` lists them) |
| `--scene NAME` / `--map-apk NAME` | which level file / which APK holds the map (`--list-scenes` lists them) |
| `--max-instances N` | cap map instances, biggest meshes first (0 = all; default 0) |
| `--max-tex N` | texture resolution cap in px (default 512) |
| `--max-parts N` | visual parts per bus (default 40) |
| `--height-cell M` | ground-grid cell size in meters (default 8) |
| `--no-audio` / `--no-traffic` / `--no-heightmap` | skip those sections |
| `--fare`, `--crash-cost`, `--start-money`, `--board-batch`, `--fuel-cost` | gameplay values written into `gameplay.json` (`--fuel-cost` also answers to its old spelling `--spbu-cost`) |

The tool writes `"currency_symbol": "Rp"` for Indonesian source maps —
currency is map content, the engine itself is currency-agnostic.
