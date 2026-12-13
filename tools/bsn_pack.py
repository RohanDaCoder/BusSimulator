#!/usr/bin/env python3
"""bsn_pack.py - build a .bspk pack from a dumped BSN map (ETS2 map mod).

The BSN map is an SCS/ETS2 map: 772 sectors of binary nodes and items. It is
NOT a game map in the engine's sense - there are no meshes in it, only item
lines (roads, prefabs, building frontages) and city markers. This tool turns
that skeleton into a self-contained regional pack:

  * map.roads   - the real road centerlines (source coordinates), used by
                  RoadNetwork.from_polylines (docs/PACK_SPEC.md section 11)
  * map.heightmap - a u16 ground grid sampled from the road/prefab/building
                  node elevations, GROUND-FOLLOW source for the bus
  * terrain.bmsh - a generated grass grid that follows that height grid
  * roads.bmsh  - one asphalt ribbon mesh over every centerline
  * prefabs.bmsh - asphalt aprons from the prefab node hulls
  * walls.bmsh  - one box per building item (frontage line + solved depth,
                  height from the building model's own measured bounds),
                  split by facade variation, plus a roof mesh
  * stops/fuel_stations - cities snapped to the nearest road, gas stations
  * spawn       - on the road at the stop nearest the region center

The bus, audio, AI traffic and gameplay numbers are copied from a base pack
(`--base`), because SCS model archives (HashFS v2) are not readable here -
the look is approximated, not extracted. That is the honest scope: geometry
and road network are real, facades/road surfaces are generated.

USAGE
  python3 tools/bsn_pack.py --dump dump.json --base sample.bspk -o bsn.bspk
  python3 tools/bsn_pack.py --dump dump.json --center -45010,-118290 \
      --radius 6000 --name "BSN Dhaka" --base sample.bspk

The dump comes from `tools/bsn_dump` (TruckLib map 898); see
docs/BSN_PORT.md for the source pipeline and the port's limitations.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import struct
import sys
import time
import zipfile
import zlib
from collections import defaultdict

import bsn_geo
import bsn_mesh

# Region defaults: Mohakhali, Dhaka. The playable circle is 6 km across
# (12 km), the visual terrain square adds a 1 km green margin on each side.
DEFAULT_CENTER = (-45010.0, -118290.0)
DEFAULT_RADIUS = 6000.0
TERRAIN_MARGIN = 1000.0

HEIGHT_CELL = 30.0      # scattered-elevation raster cell (source metres)
GRID_CELL = 10.0        # packed u16 height grid cell (engine sampling)
TERRAIN_STEP = 80.0     # generated terrain vertex spacing
ROAD_STEP = 24.0        # road ribbon longitudinal sampling
ROAD_LIFT = 0.03        # road above the ground grid (m)
PREFAB_LIFT = 0.025
TERRAIN_DROP = 0.12

TEXTURES = {
    "road": "map/bsn/road.png",
    "asphalt": "map/bsn/asphalt.png",
    "grass": "map/bsn/grass.png",
    "roof": "map/bsn/roof.png",
    "facade0": "map/bsn/facade0.png",
    "facade1": "map/bsn/facade1.png",
    "facade2": "map/bsn/facade2.png",
    "facade3": "map/bsn/facade3.png",
}

SKY = [0.61, 0.71, 0.82]
AMBIENT = [0.78, 0.75, 0.70]


# ---------------------------------------------------------------------------
# small helpers
# ---------------------------------------------------------------------------

def median(values: list[float], fallback: float) -> float:
    if not values:
        return fallback
    values = sorted(values)
    return values[len(values) // 2]


def clamp(v: float, lo: float, hi: float) -> float:
    return lo if v < lo else (hi if v > hi else v)


def title_name(raw: str) -> str:
    """City names are lower-case tokens in the sources - title-case them."""
    return " ".join(part[:1].upper() + part[1:] for part in raw.split("_") if part)


def in_region(x: float, z: float, cx: float, cz: float, radius: float) -> bool:
    return (x - cx) ** 2 + (z - cz) ** 2 <= radius * radius


class RoadIndex:
    """Nearest sampled road point, bucketed on a 50 m grid (source space)."""

    CELL = 50.0

    def __init__(self) -> None:
        self.cells: dict[tuple[int, int], list[tuple[float, float]]] = defaultdict(list)

    def add(self, x: float, z: float) -> None:
        self.cells[(int(math.floor(x / self.CELL)), int(math.floor(z / self.CELL)))].append((x, z))

    def nearest(self, x: float, z: float) -> tuple[float, float, float]:
        """(distance, px, pz) of the nearest indexed point, or (inf, x, z)."""
        ix, iz = int(math.floor(x / self.CELL)), int(math.floor(z / self.CELL))
        best = (float("inf"), x, z)
        for r in range(1, 13):
            found = False
            for jz in range(iz - r, iz + r + 1):
                for jx in range(ix - r, ix + r + 1):
                    if max(abs(jx - ix), abs(jz - iz)) != r:
                        continue
                    for px, pz in self.cells.get((jx, jz), ()):
                        d = math.hypot(px - x, pz - z)
                        if d < best[0]:
                            best = (d, px, pz)
                            found = True
            if found and best[0] <= r * self.CELL:
                break
        return best


# ---------------------------------------------------------------------------
# source analysis
# ---------------------------------------------------------------------------

def height_table(buildings: list[dict]) -> dict[str, float]:
    """Per building model name: its measured vertical extent (m).

    Kdop bounds are the model's own ranges - the same name always measures
    the same height (`tsm237` 57.2 m, `tsmrn13` 2.3 m, ...), so one median per
    name is a far better look than a random box.
    """
    samples: dict[str, list[float]] = defaultdict(list)
    for b in buildings:
        box = b.get("box")
        if not box:
            continue
        h = box["max"][1] - box["min"][1]
        if 0.5 < h < 400.0:
            samples[b["name"]].append(h)
    return {name: median(vals, 6.0) for name, vals in samples.items()}


def building_height(name: str, table: dict[str, float]) -> float:
    h = table.get(name)
    if h is None:
        h = 5.0 + (zlib.crc32(name.encode("utf-8")) % 5) * 1.5
    return clamp(h, 2.2, 140.0)


def road_widths(roads: list[dict]) -> dict[str, float]:
    return bsn_geo.width_table(roads)


# ---------------------------------------------------------------------------
# ground field
# ---------------------------------------------------------------------------

def build_height_grid(dump: dict, cx: float, cz: float, half: float) -> bsn_geo.HeightGrid:
    grid = bsn_geo.HeightGrid(cx - half, cz - half, half * 2.0, cell=HEIGHT_CELL)
    reach = half + 500.0
    for r in dump["roads"]:
        a, b = r["a"], r["b"]
        if in_region(a["x"], a["z"], cx, cz, reach) or in_region(b["x"], b["z"], cx, cz, reach):
            grid.add(a["x"], a["z"], a["y"])
            grid.add(b["x"], b["z"], b["y"])
            # roads define the driving surface: weight them over the rest
            grid.add(a["x"], a["z"], a["y"])
            grid.add(b["x"], b["z"], b["y"])
    for p in dump["prefabs"]:
        for n in p["nodes"]:
            if in_region(n["x"], n["z"], cx, cz, reach):
                grid.add(n["x"], n["z"], n["y"])
    for b in dump["buildings"]:
        a = b["a"]
        if in_region(a["x"], a["z"], cx, cz, reach):
            grid.add(a["x"], a["z"], a["y"])
            grid.add(b["b"]["x"], b["b"]["z"], b["b"]["y"])
    for c in dump["cities"]:
        if in_region(c["x"], c["z"], cx, cz, reach):
            grid.add(c["x"], c["z"], c["y"])
    for s in dump["services"]:
        if in_region(s["x"], s["z"], cx, cz, reach):
            grid.add(s["x"], s["z"], s["y"])
    grid.build(fallback=median([r["a"]["y"] for r in dump["roads"][:2000]], 0.0))
    return grid


# ---------------------------------------------------------------------------
# meshes
# ---------------------------------------------------------------------------

def build_terrain(field: bsn_geo.GridField, cx: float, cz: float, half: float) -> bsn_mesh.Mesh:
    mesh = bsn_mesh.Mesh()
    n = max(2, int(round(half * 2.0 / TERRAIN_STEP)))
    step = half * 2.0 / n
    rows = []
    for iz in range(n + 1):
        zs = cz - half + iz * step
        row = []
        for ix in range(n + 1):
            xs = cx - half + ix * step
            row.append((xs, zs, field.at(xs, zs) - TERRAIN_DROP))
        rows.append(row)
    for iz in range(n):
        for ix in range(n):
            a, b = rows[iz][ix], rows[iz][ix + 1]
            c, d = rows[iz + 1][ix + 1], rows[iz + 1][ix]
            face = [((-a[0], a[2], a[1]), (a[0] / 32.0, a[1] / 32.0)),
                    ((-b[0], b[2], b[1]), (b[0] / 32.0, b[1] / 32.0)),
                    ((-c[0], c[2], c[1]), (c[0] / 32.0, c[1] / 32.0)),
                    ((-d[0], d[2], d[1]), (d[0] / 32.0, d[1] / 32.0))]
            mesh.add_quad(face, (0.0, 1.0, 0.0))
    return mesh


def build_road_mesh(roads: list[dict], widths: dict[str, float],
                    field: bsn_geo.GridField) -> bsn_mesh.Mesh:
    mesh = bsn_mesh.Mesh()
    for r in roads:
        ax, az = r["a"]["x"], r["a"]["z"]
        bx, bz = r["b"]["x"], r["b"]["z"]
        dx, dz = bx - ax, bz - az
        length = math.hypot(dx, dz)
        if length < 1.0:
            continue
        width = widths.get(r["type"], 12.0) * 0.5
        ex, ez = -dx / length, dz / length          # engine-space direction
        px, pz = ez, -ex                            # right of travel
        steps = max(1, int(math.ceil(length / ROAD_STEP)))
        samples = []
        for k in range(steps + 1):
            t = k / steps
            xs = ax + dx * t
            zs = az + dz * t
            y = field.at(xs, zs) + ROAD_LIFT
            cx_e, cz_e = -xs, zs
            v = t * length / 8.0
            samples.append((((cx_e + px * width, y, cz_e + pz * width), (0.0, v)),
                            ((cx_e - px * width, y, cz_e - pz * width), (1.0, v))))
        for k in range(steps):
            q0, q1 = samples[k], samples[k + 1]
            mesh.add_quad([q0[0], q0[1], q1[1], q1[0]], (0.0, 1.0, 0.0))
    return mesh


def build_prefab_mesh(prefabs: list[dict], field: bsn_geo.GridField,
                      cx: float, cz: float, radius: float) -> bsn_mesh.Mesh:
    mesh = bsn_mesh.Mesh()
    for p in prefabs:
        nodes = p["nodes"]
        if not nodes:
            continue
        mx = sum(n["x"] for n in nodes) / len(nodes)
        mz = sum(n["z"] for n in nodes) / len(nodes)
        if not in_region(mx, mz, cx, cz, radius + 100.0):
            continue
        if len(nodes) >= 3:
            poly = bsn_geo.offset_convex(bsn_geo.convex_hull([(n["x"], n["z"]) for n in nodes]), 13.0)
        else:
            poly = bsn_geo.offset_convex([(mx, mz)], 15.0)
        if len(poly) < 3:
            continue
        cy = field.at(mx, mz) + PREFAB_LIFT
        fan = [((-mx, cy, mz), (mx / 12.0, mz / 12.0))]
        for x, z in poly:
            y = field.at(x, z) + PREFAB_LIFT
            fan.append(((-x, y, z), (x / 12.0, z / 12.0)))
        for i in range(1, len(fan)):
            a, b = fan[i], fan[(i % (len(fan) - 1)) + 1]
            mesh.add_tri([fan[0], a, b], (0.0, 1.0, 0.0))
    return mesh


def build_buildings(buildings: list[dict], heights: dict[str, float],
                    field: bsn_geo.GridField, cx: float, cz: float,
                    radius: float) -> tuple[list[bsn_mesh.Mesh], bsn_mesh.Mesh]:
    walls = [bsn_mesh.Mesh() for _ in range(4)]
    roofs = bsn_mesh.Mesh()
    for b in buildings:
        a, b2 = b["a"], b["b"]
        mx, mz = (a["x"] + b2["x"]) * 0.5, (a["z"] + b2["z"]) * 0.5
        if not in_region(mx, mz, cx, cz, radius + 50.0):
            continue
        raw_length = math.hypot(b2["x"] - a["x"], b2["z"] - a["z"])
        if raw_length < 0.5:
            continue
        length = clamp(raw_length, 3.0, 70.0)
        box = b.get("box")
        depth = 8.0
        if box:
            w = bsn_geo.band_extent(box["max"][0] - box["min"][0],
                                    box["max"][2] - box["min"][2],
                                    raw_length, math.atan2(b2["z"] - a["z"], b2["x"] - a["x"]))
            if w is not None:
                depth = w
        depth = clamp(depth, 3.5, 30.0)
        height = building_height(b["name"], heights)
        base = field.at(mx, mz) - 0.12
        yaw = math.atan2(-(b2["x"] - a["x"]), b2["z"] - a["z"])
        variant = zlib.crc32(b["name"].encode("utf-8")) % 4
        bsn_mesh.add_building(walls[variant], roofs, -mx, mz, yaw,
                              length, depth, height, base)
    return walls, roofs


# ---------------------------------------------------------------------------
# gameplay zones
# ---------------------------------------------------------------------------

def build_stops(dump: dict, field: bsn_geo.GridField, index: RoadIndex,
                roads: list[dict], cx: float, cz: float, radius: float
                ) -> tuple[list[dict], list[dict], dict]:
    cities = []
    for c in dump["cities"]:
        if not in_region(c["x"], c["z"], cx, cz, radius - 150.0):
            continue
        dist, px, pz = index.nearest(c["x"], c["z"])
        if dist > 900.0:
            continue
        cities.append((dist, title_name(c["name"]), px, pz))
    cities.sort(key=lambda e: (e[1] != "Mohakhali", e[0]))
    stops = []
    for _dist, name, px, pz in cities[:14]:
        y = field.at(px, pz) + 0.05
        stops.append({"name": name, "pos": [round(px, 2), round(y, 2), round(pz, 2)]})
    solids = [{"pos": s["pos"], "radius": 12.0} for s in stops]

    # spawn on the road at Mohakhali (or the nearest stop), facing +route
    if stops:
        sx, sz = stops[0]["pos"][0], stops[0]["pos"][2]
        best = None
        for r in roads:
            ax, az, bx, bz = r["a"]["x"], r["a"]["z"], r["b"]["x"], r["b"]["z"]
            dx, dz = bx - ax, bz - az
            l2 = dx * dx + dz * dz
            if l2 < 1e-6:
                continue
            t = clamp(((sx - ax) * dx + (sz - az) * dz) / l2, 0.0, 1.0)
            d = math.hypot(ax + dx * t - sx, az + dz * t - sz)
            if best is None or d < best[0]:
                best = (d, ax, az, dx, dz)
        if best is not None:
            _d, ax, az, dx, dz = best
            length = math.hypot(dx, dz)
            dx, dz = dx / length, dz / length
            px, pz = sx - dx * 18.0, sz - dz * 18.0
            yaw = math.atan2(dx, dz)
            spawn = {"pos": [round(px, 2), round(field.at(px, pz) + 0.05, 2), round(pz, 2)],
                     "rot": [0.0, round(math.sin(yaw * 0.5), 4), 0.0, round(math.cos(yaw * 0.5), 4)]}
            return stops, solids, spawn
    return stops, solids, {}


def build_fuel(dump: dict, field: bsn_geo.GridField, cx: float, cz: float, radius: float) -> list[dict]:
    out = []
    for s in dump["services"]:
        if s["type"] != "GasStation" or not in_region(s["x"], s["z"], cx, cz, radius):
            continue
        y = field.at(s["x"], s["z"]) + 0.05
        out.append({"name": "Fuel station",
                    "pos": [round(s["x"], 2), round(y, 2), round(s["z"], 2)]})
    return out


def build_building_solids(buildings: list[dict], index: RoadIndex, field: bsn_geo.GridField,
                          cx: float, cz: float, radius: float) -> list[dict]:
    """Blocking circles only where they cannot reach the road corridor.

    The engine already clears over-broad circles near markers (radius >= 9,
    docs/PACK_SPEC.md section 11), but those all pass through a per-frame
    distance test - and a circle that clears is a circle that never mattered.
    Emitting only the clear ones keeps the bus's road free by construction.
    """
    solids = []
    for b in buildings:
        a, b2 = b["a"], b["b"]
        mx, mz = (a["x"] + b2["x"]) * 0.5, (a["z"] + b2["z"]) * 0.5
        if not in_region(mx, mz, cx, cz, radius):
            continue
        length = math.hypot(b2["x"] - a["x"], b2["z"] - a["z"])
        box = b.get("box")
        depth = 8.0
        if box:
            depth = clamp(box["max"][0] - box["min"][0], 4.0, 30.0)
        rad = clamp(0.5 * max(length, depth), 4.0, 14.0)
        dist, _px, _pz = index.nearest(mx, mz)
        # keep the circle clear of the widest tarmac plus the nose clearance;
        # a solid that merely touches the tarmac would stop the bus on the
        # road, which is exactly what this filter exists to prevent
        if dist > rad + 20.0:
            solids.append({"pos": [round(mx, 2), round(field.at(mx, mz) + 0.05, 2), round(mz, 2)],
                           "radius": round(rad, 1)})
    return solids


# ---------------------------------------------------------------------------
# base pack (bus, audio, traffic)
# ---------------------------------------------------------------------------

def read_base(path: str) -> tuple[dict, dict[str, bytes]]:
    with zipfile.ZipFile(path) as z:
        manifest = json.loads(z.read("manifest.json"))
        files = {info.filename: z.read(info.filename) for info in z.infolist()}
    return manifest, files


def base_assets(base_manifest: dict, base_files: dict[str, bytes],
                entries: list[tuple[str, bytes]]) -> tuple[list[str], dict, list[dict]]:
    """Copy the bus, its audio and the traffic models into the new pack."""
    buses = [str(b) for b in base_manifest.get("buses", [])][:1]
    if not buses:
        raise SystemExit("base pack has no bus - the result could not drive")
    for name in base_files:
        if name == buses[0] or name.startswith(buses[0].rstrip("/") + "/"):
            entries.append((name, base_files[name]))
    audio = {}
    for key in ("horn", "engine"):
        rel = str(base_manifest.get("audio", {}).get(key, ""))
        if rel and rel in base_files:
            audio[key] = rel
            entries.append((rel, base_files[rel]))
    traffic = []
    for model in base_manifest.get("map", {}).get("traffic", []):
        mesh = str(model.get("mesh", ""))
        tex = str(model.get("texture", ""))
        if mesh not in base_files:
            continue
        if not any(n == mesh for n, _ in entries):
            entries.append((mesh, base_files[mesh]))
        if tex and tex in base_files and not any(n == tex for n, _ in entries):
            entries.append((tex, base_files[tex]))
        traffic.append(dict(model))
    return buses, audio, traffic


# ---------------------------------------------------------------------------
# pack assembly
# ---------------------------------------------------------------------------

def pack(args: argparse.Namespace) -> int:
    started = time.time()
    with open(args.dump, "r", encoding="utf-8") as f:
        dump = json.load(f)
    cx, cz = args.center
    radius = args.radius
    half = radius + TERRAIN_MARGIN
    base_manifest, base_files = read_base(args.base)

    print(f"dump: {len(dump['roads'])} roads, {len(dump['buildings'])} buildings, "
          f"{len(dump['prefabs'])} prefabs, {len(dump['cities'])} cities")
    heights = height_table(dump["buildings"])
    widths = road_widths(dump["roads"])
    roads = [r for r in dump["roads"]
             if in_region(r["a"]["x"], r["a"]["z"], cx, cz, radius + 60.0)
             or in_region(r["b"]["x"], r["b"]["z"], cx, cz, radius + 60.0)]
    prefabs = [p for p in dump["prefabs"] if p["nodes"]]
    region_prefabs = sum(1 for p in prefabs
                         if in_region(sum(n["x"] for n in p["nodes"]) / len(p["nodes"]),
                                      sum(n["z"] for n in p["nodes"]) / len(p["nodes"]),
                                      cx, cz, radius + 100.0))
    buildings = dump["buildings"]
    print(f"region: {len(roads)} roads, {region_prefabs} prefabs, "
          f"{sum(1 for b in buildings if in_region((b['a']['x'] + b['b']['x']) / 2, (b['a']['z'] + b['b']['z']) / 2, cx, cz, radius))} buildings")

    print("sampling ground heights …")
    grid = build_height_grid(dump, cx, cz, half)
    field = bsn_geo.GridField.from_height_grid(grid, cx - half, cz - half, half * 2.0, cell=GRID_CELL)
    print(f"  height grid {field.nx}x{field.nz} @ {GRID_CELL} m, "
          f"y {field.y_min:.1f}..{field.y_min + 65535 * field.y_scale:.1f}")

    print("building meshes …")
    terrain = build_terrain(field, cx, cz, half)
    road_mesh = build_road_mesh(roads, widths, field)
    prefab_mesh = build_prefab_mesh(prefabs, field, cx, cz, radius)
    walls, roofs = build_buildings(buildings, heights, field, cx, cz, radius)

    index = RoadIndex()
    polylines = []
    for r in roads:
        ax, az, bx, bz = r["a"]["x"], r["a"]["z"], r["b"]["x"], r["b"]["z"]
        polylines.append([[round(ax, 2), round(az, 2)], [round(bx, 2), round(bz, 2)]])
        steps = max(1, int(math.ceil(math.hypot(bx - ax, bz - az) / 25.0)))
        for k in range(steps + 1):
            t = k / steps
            index.add(ax + (bx - ax) * t, az + (bz - az) * t)

    stops, solids, spawn = build_stops(dump, field, index, roads, cx, cz, radius)
    fuel = build_fuel(dump, field, cx, cz, radius)
    solids.extend(build_building_solids(buildings, index, field, cx, cz, radius))
    print(f"  stops {len(stops)}, fuel {len(fuel)}, solids {len(solids)}, "
          f"roads {len(polylines)} polylines, terrain {terrain.vertex_count()} verts")

    entries: list[tuple[str, bytes]] = []
    buses, audio, traffic = base_assets(base_manifest, base_files, entries)

    entries.append((TEXTURES["road"], bsn_mesh.texture_asphalt_road()))
    entries.append((TEXTURES["asphalt"], bsn_mesh.texture_asphalt_plain()))
    entries.append((TEXTURES["grass"], bsn_mesh.texture_grass()))
    entries.append((TEXTURES["roof"], bsn_mesh.texture_roof()))
    for i in range(4):
        entries.append((TEXTURES[f"facade{i}"], bsn_mesh.texture_facade(i)))
    entries.append(("map/bsn/heights.bin", field.bin_bytes()))

    meshes = [("map/bsn/terrain.bmsh", terrain), ("map/bsn/roads.bmsh", road_mesh),
              ("map/bsn/prefabs.bmsh", prefab_mesh), ("map/bsn/roofs.bmsh", roofs)]
    meshes.extend((f"map/bsn/walls{i}.bmsh", wall) for i, wall in enumerate(walls))
    mesh_names = set()
    for name, mesh in meshes:
        if mesh.vertex_count() > 0:
            entries.append((name, mesh.to_bytes()))
            mesh_names.add(name)

    def instance(name: str, mesh: str, texture: str) -> dict:
        return {"name": name, "mesh": mesh, "texture": texture,
                "transform": {"pos": [0.0, 0.0, 0.0], "rot": [0.0, 0.0, 0.0, 1.0],
                              "scale": [1.0, 1.0, 1.0]}}

    instances = []
    for name, mesh_path, texture in (
            ("roads", "map/bsn/roads.bmsh", TEXTURES["road"]),
            ("prefabs", "map/bsn/prefabs.bmsh", TEXTURES["asphalt"]),
            ("roofs", "map/bsn/roofs.bmsh", TEXTURES["roof"])):
        if mesh_path in mesh_names:
            instances.append(instance(name, mesh_path, texture))
    for i in range(4):
        mesh_path = f"map/bsn/walls{i}.bmsh"
        if mesh_path in mesh_names:
            instances.append(instance(f"facades{i}", mesh_path, TEXTURES[f"facade{i}"]))

    map_json = {
        "name": args.name,
        "sky_color": SKY,
        "ambient_color": AMBIENT,
        "instances": instances,
        "roads": polylines,
        "stops": stops,
        "fuel_stations": fuel,
        "solids": solids,
        "terrain": {"mesh": "map/bsn/terrain.bmsh", "texture": TEXTURES["grass"],
                    "size": [half * 2.0, 0.0, half * 2.0], "pos": [0.0, 0.0, 0.0]},
        "heightmap": {"file": "map/bsn/heights.bin", "w": field.nx, "h": field.nz,
                      "x0": field.x0, "z0": field.z0, "cell": field.cell,
                      "y_min": round(field.y_min, 3), "y_scale": field.y_scale},
        "traffic": traffic,
        "spawn": spawn,
        "scene_stats": {
            "roads": len(roads), "road_km": round(sum(math.hypot(r["b"]["x"] - r["a"]["x"],
                                                                  r["b"]["z"] - r["a"]["z"])
                                                      for r in roads) / 1000.0, 1),
            "buildings": sum(1 for b in buildings if in_region((b["a"]["x"] + b["b"]["x"]) / 2,
                                                               (b["a"]["z"] + b["b"]["z"]) / 2,
                                                               cx, cz, radius)),
            "prefabs": region_prefabs, "stops": len(stops), "fuel_stations": len(fuel),
            "region": {"center": [cx, cz], "radius": radius},
            "source": "BSN map 898 (SCS sectors), regional port",
        },
    }
    gameplay = {"fare": 3500, "crash_cost": 10000, "start_money": 50000,
                "board_batch": 6, "fuel_refill_cost": 6000, "currency_symbol": "Tk"}
    manifest = {
        "format": 2,
        "name": f"BSN \u2014 {args.name}",
        "source": "BSN MAP.scs (map 898) regional port",
        "created": time.strftime("%Y-%m-%d %H:%M:%S"),
        "packer": "bsn_pack.py 0.1",
        "buses": buses,
        "map": map_json,
        "audio": audio,
        "gameplay": "gameplay.json",
    }
    entries.append(("gameplay.json", json.dumps(gameplay, indent=1).encode("utf-8")))
    entries.append(("manifest.json", json.dumps(manifest, indent=1).encode("utf-8")))

    out = args.out
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for name, data in entries:
            info = zipfile.ZipInfo(name, date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            z.writestr(info, data)
    print(f"\nwrote {out} ({os.path.getsize(out) / 1e6:.1f} MB) in {time.time() - started:.0f}s")
    print(f"  spawn at {spawn.get('pos')} / stops from {len(stops)} cities")
    return 0


def inspect(args: argparse.Namespace) -> int:
    with zipfile.ZipFile(args.pack) as z:
        manifest = json.loads(z.read("manifest.json"))
        print(f"{args.pack}: {len(z.infolist())} entries")
        print(json.dumps(manifest.get("map", {}).get("scene_stats", {}), indent=1))
    return 0


def main() -> None:
    ap = argparse.ArgumentParser(description="Build a .bspk pack from a dumped BSN map.")
    sub = ap.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("pack", help="build a pack")
    p.add_argument("--dump", required=True, help="dump.json from tools/bsn_dump")
    p.add_argument("--base", required=True, help="base pack to copy the bus/audio/traffic from")
    p.add_argument("-o", "--out", default="bsn.bspk")
    p.add_argument("--center", default=f"{DEFAULT_CENTER[0]:.0f},{DEFAULT_CENTER[1]:.0f}",
                   help="region center x,z in source coordinates")
    p.add_argument("--radius", type=float, default=DEFAULT_RADIUS, help="playable radius (m)")
    p.add_argument("--name", default="Dhaka \u2014 Mohakhali", help="map display name")
    p.set_defaults(fn=pack)
    p = sub.add_parser("inspect", help="print a pack's stats")
    p.add_argument("pack")
    p.set_defaults(fn=inspect)
    args = ap.parse_args()
    if args.cmd == "pack":
        try:
            x, z = args.center.split(",")
            args.center = (float(x), float(z))
        except ValueError:
            raise SystemExit("--center must be x,z")
    raise SystemExit(args.fn(args))


if __name__ == "__main__":
    main()
