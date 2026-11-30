#!/usr/bin/env python3
"""bussid_pack.py — convert your own Bussid XAPK into a compact .bspk asset pack.

The generated pack contains NO executable code and is meant for personal use
with the fan-made web port of Bus Simulator Indonesia: you upload the pack in
the browser (or link it with ?url=...) and the game uses its meshes,
textures and sounds. Nothing copyrighted is shipped with the game itself.

USAGE
  python3 bussid_pack.py pack <xapk|apk|folder|url> [options]
  python3 bussid_pack.py inspect <pack.bspk>
  python3 bussid_pack.py serve <pack.bspk> [--port 8080]

PACK COMMAND OPTIONS
  -o, --out FILE       output pack (default: bussid.bspk)
  --bus NAME           bus family to extract (default: best match), use
                       --list-buses to see candidates
  --list-buses         list bus candidates found in the source and exit
  --no-audio           skip horn/engine sound extraction
  --max-parts N        cap visual parts per bus (default 40)

EXAMPLES
  python3 bussid_pack.py pack BusSimulatorIndonesia_4.7.1.xapk
  python3 bussid_pack.py pack https://example.com/bussid.xapk -o my.bspk
  python3 bussid_pack.py serve my.bspk        # then open the game with
      ?url=http://localhost:8080/my.bspk
"""

from __future__ import annotations

import argparse
import io
import json
import math
import os
import re
import struct
import sys
import tempfile
import time
import urllib.request
import zipfile
from collections import defaultdict

try:
    import UnityPy
    from UnityPy.export import AudioClipConverter
    from UnityPy.helpers.MeshHelper import MeshHandler
except ImportError:
    print("Missing dependency: pip install UnityPy  (it pulls Pillow/numpy)", file=sys.stderr)
    raise SystemExit(1)


# ---------------------------------------------------------------------------
# input handling: XAPK / zip / folder / single APK / URL
# ---------------------------------------------------------------------------

def http_download(url: str, dest: str) -> str:
    print(f"downloading {url}")
    req = urllib.request.Request(url, headers={"User-Agent": "bussid-pack/1.0"})
    with urllib.request.urlopen(req, timeout=60) as resp, open(dest, "wb") as f:
        total = int(resp.headers.get("content-length") or 0)
        got = 0
        while True:
            chunk = resp.read(1 << 20)
            if not chunk:
                break
            f.write(chunk)
            got += len(chunk)
            if total:
                print(f"\r  {got/1e6:.1f}/{total/1e6:.1f} MB", end="", flush=True)
    print()
    return dest


def collect_apks(source: str, tmpdir: str) -> dict[str, str]:
    """Return {logical name: apk path} from an XAPK/zip/folder/URL source."""
    if re.match(r"^https?://", source):
        local = os.path.join(tmpdir, "download.bin")
        http_download(source, local)
        source = local

    apks: dict[str, str] = {}
    if os.path.isdir(source):
        for fn in sorted(os.listdir(source)):
            if fn.lower().endswith(".apk"):
                apks[os.path.splitext(fn)[0]] = os.path.join(source, fn)
        return apks

    with zipfile.ZipFile(source) as zf:
        names = zf.namelist()
        if any(n.endswith(".apk") for n in names):
            for n in names:
                if n.endswith(".apk"):
                    base = os.path.basename(n)[:-4]
                    out = os.path.join(tmpdir, base + ".apk")
                    with zf.open(n) as src, open(out, "wb") as dst:
                        dst.write(src.read())
                    apks[base] = out
        else:
            # a single APK
            out = os.path.join(tmpdir, "single.apk")
            with zf.open(names[0]) if False else open(source, "rb") as src, open(out, "wb") as dst:
                dst.write(src.read())
            apks["input"] = out
    return apks


def pick_base_apk(apks: dict[str, str]) -> tuple[str, str]:
    """Choose the APK holding the game objects (base_assets by preference)."""
    for key in ("base_assets", "base", "split_config.arm64_v8a", "main"):
        for name in apks:
            if name.lower() == key:
                return name, apks[name]
    # largest apk
    name = max(apks, key=lambda k: os.path.getsize(apks[k]))
    return name, apks[name]


# ---------------------------------------------------------------------------
# Unity helpers
# ---------------------------------------------------------------------------

LIVERY_RE = re.compile(r"liver|_body$|^body$|kabin|exterior", re.I)
WHEEL_RE = re.compile(r"^(roda|wheel|ban[-_ 0-9]|ban$|tire|velg)", re.I)
COLLIDER_RE = re.compile(r"coll(ider)?$|_col\b|collider", re.I)


def go_components(go):
    out = []
    for comp in getattr(go, "m_Components", []):
        c = getattr(comp, "component", comp)
        try:
            out.append((c, c.read()))
        except Exception:
            pass
    return out


def go_transform(go):
    for c, d in go_components(go):
        if c.type.name == "Transform":
            return d
    return None


def go_mesh(go):
    for c, d in go_components(go):
        if c.type.name == "MeshFilter" and d is not None:
            try:
                m = d.m_Mesh.read()
                if m is not None:
                    return m
            except Exception:
                return None
    return None


def go_materials(go):
    mats = []
    for c, d in go_components(go):
        if c.type.name == "MeshRenderer" and d is not None:
            for m in getattr(d, "m_Materials", []):
                try:
                    mat = m.read()
                    if mat is not None:
                        mats.append(mat)
                except Exception:
                    pass
    return mats


def mat_texture(mat):
    sp = getattr(mat, "m_SavedProperties", None)
    if not sp:
        return None
    for name, tex in sp.m_TexEnvs:
        if name in ("_MainTex",):
            t = getattr(tex, "m_Texture", None)
            if t and getattr(t, "path_id", 0):
                try:
                    return t.read()
                except Exception:
                    pass
    return None


def mat_color(mat):
    sp = getattr(mat, "m_SavedProperties", None)
    if not sp:
        return None
    for name, col in sp.m_Colors:
        if name in ("_Color", "_TintColor"):
            vals = [getattr(col, a, None) for a in ("r", "g", "b", "a")]
            if None in vals:
                try:
                    vals = [float(col[i]) for i in range(4)]
                except Exception:
                    return None
            return [float(v) for v in vals]
    return None


def transform_data(tr):
    p = tr.m_LocalPosition
    q = tr.m_LocalRotation
    s = tr.m_LocalScale
    return {
        "pos": [p.x, p.y, p.z],
        "rot": [q.x, q.y, q.z, q.w],
        "scale": [s.x, s.y, s.z],
    }


def transform_point(t, pt):
    """Rotate/scale/translate a point by a {pos, rot(xyzw), scale} transform."""
    qx, qy, qz, qw = t["rot"]
    v = s_mult(t["scale"], pt)
    # v' = v + 2qw*(q × v) + 2*(q × (q × v))
    tx = 2.0 * (qy * v[2] - qz * v[1])
    ty = 2.0 * (qz * v[0] - qx * v[2])
    tz = 2.0 * (qx * v[1] - qy * v[0])
    return [
        v[0] + qw * tx + qy * tz - qz * ty + t["pos"][0],
        v[1] + qw * ty + qz * tx - qx * tz + t["pos"][1],
        v[2] + qw * tz + qx * ty - qy * tx + t["pos"][2],
    ]


def s_mult(a, b):
    return [a[0] * b[0], a[1] * b[1], a[2] * b[2]]


def quat_mul(a, b):
    """Quaternion multiply, xyzw order."""
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return [
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    ]


def compose(parent, local):
    """local TRS expressed in parent's frame -> combined TRS."""
    return {
        "pos": transform_point(parent, local["pos"]),
        "rot": quat_mul(parent["rot"], local["rot"]),
        "scale": s_mult(parent["scale"], local["scale"]),
    }


def quat_matrix(q):
    """Quaternion (xyzw) -> 3x3 rotation matrix (row-major nested lists)."""
    x, y, z, w = q
    return [
        [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
        [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
        [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)],
    ]


IDENTITY = {"pos": [0.0, 0.0, 0.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [1.0, 1.0, 1.0]}


def collect_buses(env):
    """Find bus root GameObjects: any GO with a livery-ish mesh attached."""
    candidates = []
    for o in env.objects:
        if o.type.name != "GameObject":
            continue
        try:
            go = o.read()
        except Exception:
            continue
        mesh = go_mesh(go)
        if mesh is None:
            continue
        name = getattr(mesh, "m_Name", "") or ""
        if LIVERY_RE.search(name) and "halter" not in name.lower():
            root = climb_root(go)
            if root is not go:
                candidates.append(root)
    # dedup by name
    seen = set()
    out = []
    for go in candidates:
        key = getattr(go, "m_Name", "") or ""
        if key not in seen:
            seen.add(key)
            out.append(go)
    return out


def climb_root(go):
    tr = go_transform(go)
    root = go
    hops = 0
    while tr is not None and hops < 16:
        father = getattr(tr, "m_Father", None)
        if not father or not father.path_id:
            break
        try:
            ftr = father.read()
            if ftr is None:
                break
            fgo = ftr.m_GameObject.read()
            if fgo is None:
                break
            root = fgo
            tr = ftr
            hops += 1
        except Exception:
            break
    return root


def walk_parts(go, acc, depth=0, tf=None, max_depth=10):
    """Collect (mesh, materials, transform relative to bus root) below `go`."""
    if depth > max_depth:
        return
    tr = go_transform(go)
    if tr is None:
        return
    local = transform_data(tr)
    combined = IDENTITY if tf is None else compose(tf, local)
    mesh = go_mesh(go)
    if mesh is not None and not COLLIDER_RE.search(getattr(go, "m_Name", "") or ""):
        mats = go_materials(go)
        acc.append({"go_name": getattr(go, "m_Name", ""), "mesh": mesh, "mats": mats, "tr": combined})
    for ch in tr.m_Children:
        try:
            ctr = ch.read()
            if ctr is None:
                continue
            cgo = ctr.m_GameObject.read()
            if cgo is not None:
                walk_parts(cgo, acc, depth + 1, combined, max_depth)
        except Exception:
            pass


def bus_world_extent(parts):
    """AABB of the bus in root-local space (rotation-aware, numpy)."""
    import numpy as np

    lo = np.array([1e9] * 3)
    hi = np.array([-1e9] * 3)
    for p in parts:
        try:
            h = MeshHandler(p["mesh"])
            h.process()
            if not h.m_Vertices or len(h.m_Vertices) < 12:
                continue
            pos = np.asarray(h.m_Vertices, dtype="float32").reshape(-1, 3)
            m = np.asarray(quat_matrix(p["tr"]["rot"]), dtype="float32")
            s = np.asarray(p["tr"]["scale"], dtype="float32")
            t = np.asarray(p["tr"]["pos"], dtype="float32")
            pos = (pos * s) @ m.T + t
            lo = np.minimum(lo, pos.min(axis=0))
            hi = np.maximum(hi, pos.max(axis=0))
        except Exception:
            continue
    if lo[0] > 1e8:
        return [0, 0, 0], [11, 2.5, 3.5]
    return lo.tolist(), hi.tolist()


# ---------------------------------------------------------------------------
# export helpers
# ---------------------------------------------------------------------------

def mesh_to_bmsh(mesh) -> bytes | None:
    """Unity mesh -> BMSH v1 binary. Unity(LH) -> Bevy(RH): negate X, flip winding."""
    try:
        h = MeshHandler(mesh)
        h.process()
        verts = h.m_Vertices
        if not verts:
            return None
        pos = [(-v[0], v[1], v[2]) for v in verts]
        normals = h.m_Normals
        nrm = [(-n[0], n[1], n[2]) for n in normals] if normals else None
        uvs = h.m_UV0
        tri_groups = h.get_triangles()
    except Exception:
        return None

    # flatten submeshes into one index list with reversed winding
    indices = []
    for tris in tri_groups:
        for a, b, c in tris:
            indices.extend((c, b, a))
    if not indices:
        return None

    flags = (1 if nrm else 0) | (2 if uvs else 0)
    out = bytearray()
    out += struct.pack("<IIIII", 0x48534D42, 1, flags, len(pos), len(indices))
    for v in pos:
        out += struct.pack("<fff", *v)
    if nrm:
        for n in nrm:
            out += struct.pack("<fff", *n)
    if uvs:
        for uv in uvs:
            out += struct.pack("<ff", uv[0], uv[1])
    for i in indices:
        out += struct.pack("<I", i)
    return bytes(out)


def texture_to_png(tex) -> bytes | None:
    try:
        img = tex.image if hasattr(tex, "image") else tex.read().image
        buf = io.BytesIO()
        img.save(buf, format="PNG")
        return buf.getvalue()
    except Exception:
        return None


# ---------------------------------------------------------------------------
# bus pack building
# ---------------------------------------------------------------------------

def build_bus(env, root_go, zip_out, bus_dir, max_parts) -> dict | None:
    parts = []
    walk_parts(root_go, parts)
    # drop empty/collider parts, cap count
    parts = [p for p in parts if p["mesh"] is not None][:max_parts]
    if not parts:
        return None

    bus_name = getattr(root_go, "m_Name", "bus") or "bus"
    bus_name = re.sub(r"[^\w\- ]", "_", bus_name).strip("_") or "bus"
    files: list[tuple[str, bytes]] = []
    part_defs = []

    for idx, p in enumerate(parts):
        bmsh = mesh_to_bmsh(p["mesh"])
        if bmsh is None:
            continue
        mesh_file = f"{bus_dir}/p{idx}.bmsh"
        files.append((mesh_file, bmsh))

        tex_file = None
        color = None
        for mat in p["mats"][:3]:
            t = mat_texture(mat)
            if t is not None:
                png = texture_to_png(t)
                if png is not None:
                    tex_file = f"{bus_dir}/t{idx}.png"
                    files.append((tex_file, png))
                    break
            if color is None:
                color = mat_color(mat)
        part_defs.append({
            "mesh": mesh_file,
            "texture": tex_file,
            "color": color,
            "transform": p["tr"],
        })

    if not part_defs:
        return None

    # wheels by name (positions composed into bus-root space)
    wheels = []
    def _scan(go, depth, tf):
        if depth > 10 or len(wheels) >= 12:
            return
        tr = go_transform(go)
        if tr is None:
            return
        local = transform_data(tr)
        combined = compose(tf, local) if tf is not None else IDENTITY
        name = getattr(go, "m_Name", "") or ""
        if WHEEL_RE.search(name):
            mesh = go_mesh(go)
            at_origin = all(abs(c) < 0.01 for c in combined["pos"])
            if mesh is not None or not at_origin:
                radius = 0.5
                if mesh is not None:
                    try:
                        h = MeshHandler(mesh)
                        h.process()
                        if h.m_Vertices:
                            ys = [v[1] for v in h.m_Vertices]
                            radius = (max(ys) - min(ys)) * 0.5 * combined["scale"][1]
                    except Exception:
                        pass
                steered = any(k in name.lower() for k in ("depan", "front", "fwd"))
                wheels.append({
                    "pos": [round(c, 3) for c in combined["pos"]],
                    "radius": round(max(radius, 0.2), 3),
                    "steered": bool(steered),
                    "driven": False,
                })
        for ch in tr.m_Children:
            try:
                ctr = ch.read()
                if ctr is None:
                    continue
                cgo = ctr.m_GameObject.read()
                if cgo is not None:
                    _scan(cgo, depth + 1, combined)
            except Exception:
                pass
    _scan(root_go, 0, None)

    lo, hi = bus_world_extent(parts)
    length = float(hi[2] - lo[2]) or 11.0
    width = float(hi[0] - lo[0]) or 2.5
    height = float(hi[1] - lo[1]) or 3.4
    center = [(float(lo[i]) + float(hi[i])) * 0.5 for i in range(3)]

    bus_json = {
        "name": bus_name,
        "dims": {
            "length": round(length, 3),
            "width": round(width, 3),
            "height": round(height, 3),
            "center": [round(c, 3) for c in center],
        },
        "wheels": wheels if len(wheels) >= 4 else [],
        "max_speed_kmh": 90 if length > 10 else 80,
    }
    files.append((f"{bus_dir}/bus.json", json.dumps(bus_json, indent=1).encode()))
    files.append((f"{bus_dir}/parts.json", json.dumps(part_defs, indent=1).encode()))

    for name, data in files:
        zip_out.writestr(name, data)

    return {
        "id": bus_dir.rsplit("/", 1)[-1],
        "name": bus_name,
        "parts": len(part_defs),
        "wheels": len(wheels),
        "dims": [round(length, 1), round(width, 1), round(height, 1)],
    }


# ---------------------------------------------------------------------------
# map + audio
# ---------------------------------------------------------------------------

def build_map(env, zip_out, map_dir) -> dict:
    """Road/grass textures, trees, stop names from the loaded env."""
    textures = {}
    meshes = {}
    materials = {}
    for o in env.objects:
        t = o.type.name
        if t == "Texture2D":
            try:
                d = o.read()
                if d.m_Name:
                    textures[d.m_Name] = d
            except Exception:
                pass
        elif t == "Mesh":
            try:
                d = o.read()
                if d.m_Name:
                    meshes[d.m_Name] = d
            except Exception:
                pass
        elif t == "Material":
            try:
                d = o.read()
                if d.m_Name:
                    materials[d.m_Name] = d
            except Exception:
                pass

    road_names = ["jalan_aspalt", "Tol_Cikampek", "asphalt"]
    grass_names = ["Grass_01", "Forest&Moss", "grass"]

    def find_tex(cands):
        for c in cands:
            for name, tex in textures.items():
                if name.lower() == c.lower():
                    return name, tex
        for c in cands:
            for name, tex in textures.items():
                if c.lower() in name.lower():
                    return name, tex
        return None, None

    map_json = {"name": "Indonesian Roads", "stop_names": []}

    road_name, road_tex = find_tex(road_names)
    if road_tex is not None:
        png = texture_to_png(road_tex)
        if png:
            zip_out.writestr(f"{map_dir}/road.png", png)
            map_json["road_texture"] = f"{map_dir}/road.png"
    grass_name, grass_tex = find_tex(grass_names)
    if grass_tex is not None:
        png = texture_to_png(grass_tex)
        if png:
            zip_out.writestr(f"{map_dir}/grass.png", png)
            map_json["grass_texture"] = f"{map_dir}/grass.png"

    # trees: preferred mesh names, with their material texture
    tree_mesh_names = [n for n in meshes if re.search(
        r"^(pinus|jati|near_tree|palm|kelapa|pohon)", n, re.I)]
    tree_mesh_names = sorted(tree_mesh_names)[:5]
    trees = []
    for i, tname in enumerate(tree_mesh_names):
        bmsh = mesh_to_bmsh(meshes[tname])
        if bmsh is None:
            continue
        tree_file = f"{map_dir}/tree{i}.bmsh"
        zip_out.writestr(tree_file, bmsh)
        tex_file = None
        mat = materials.get(tname) or next(
            (m for n, m in materials.items() if tname.split("_")[0] in n), None)
        if mat is not None:
            t = mat_texture(mat)
            if t is not None:
                png = texture_to_png(t)
                if png:
                    tex_file = f"{map_dir}/tree{i}.png"
                    zip_out.writestr(tex_file, png)
        # estimate height from vertices
        try:
            h = MeshHandler(meshes[tname]); h.process()
            ys = [v[1] for v in (h.m_Vertices or [])]
            height = max(ys) if ys else 8.0
        except Exception:
            height = 8.0
        trees.append({"mesh": tree_file, "texture": tex_file, "height": round(height, 2)})
    map_json["trees"] = trees

    # stop names: distinctive Indonesian POI names from the game data
    poi_pool = []
    for name in list(textures) + list(meshes):
        m = re.match(r"^(Tol_[A-Za-z]+|Desa_\d+|Hutan_\d+|KebunRaya[A-Za-z]*|"
                     r"Sumedang[\w]*|Palimanan[\w]*|Bangkalan|Pantai_[A-Za-z]+|"
                     r"CBN[-_]\w+|Pandawa|Merak)$", name)
        if m:
            pretty = re.sub(r"[_\-]+", " ", m.group(1))
            pretty = re.sub(r"(\d+)$", "", pretty).strip()
            pretty = " ".join(w.capitalize() for w in pretty.split())
            if pretty and pretty not in poi_pool:
                poi_pool.append(pretty)
    stop_kws = ["Minimarket", "Rest Area", "SPBU", "Terminal", "Pasar", "Alun-Alun",
                "Stasiun", "Masjid Agung", "Kecamatan", "Pelabuhan"]
    map_json["stop_names"] = (poi_pool[:14] + stop_kws)[:24]
    return map_json


def build_audio(env, zip_out, audio_dir) -> dict:
    """Horn + engine loop AudioClips as WAV."""
    out = {}
    horn_pref = ["OmTeloletOm", "Horn Hino RK v8", "Horn_1", "default_horn1"]
    engine_pref = ["Bus_Modern_med_on", "Bus_Modern_idle", "Bus_Modern_low_on", "Daf_idle"]
    clips = {}
    for o in env.objects:
        if o.type.name == "AudioClip":
            try:
                d = o.read()
                clips[d.m_Name] = d
            except Exception:
                pass

    def grab(names, out_name):
        for pref in names:
            c = clips.get(pref)
            if c is None:
                continue
            try:
                samples = AudioClipConverter.extract_audioclip_samples(c)
            except Exception:
                continue
            for ext, data in samples.items():
                fname = f"{audio_dir}/{out_name}{ext if ext.startswith('.') else ('.' + ext)}"
                zip_out.writestr(fname, data)
                out[{"horn": "horn", "engine": "engine"}[out_name]] = fname
                return True
        return False

    grab(horn_pref, "horn")
    grab(engine_pref, "engine")
    return out


# ---------------------------------------------------------------------------
# commands
# ---------------------------------------------------------------------------

def cmd_pack(args):
    t0 = time.time()
    tmpdir = tempfile.mkdtemp(prefix="bussid_")
    apks = collect_apks(args.input, tmpdir)
    if not apks:
        print("no APKs found in input", file=sys.stderr)
        return 1
    print(f"input APKs: {', '.join(sorted(apks))}")
    base_name, base_path = pick_base_apk(apks)
    print(f"loading Unity objects from {base_name} ({os.path.getsize(base_path)/1e6:.0f} MB) …")
    env = UnityPy.load(base_path)
    n = len(env.objects)
    print(f"loaded {n} objects in {time.time()-t0:.0f}s")

    if args.list_buses:
        print("bus candidates:")
        for go in collect_buses(env):
            print(f"  - {getattr(go, 'm_Name', '?')}")
        return 0

    # choose bus
    buses = collect_buses(env)
    if not buses:
        print("no bus prefabs found (unexpected for a Bussid XAPK)", file=sys.stderr)
        return 1
    chosen = None
    if args.bus:
        for b in buses:
            if args.bus.lower() in (getattr(b, "m_Name", "") or "").lower():
                chosen = b
                break
    if chosen is None:
        # prefer known bus families by name, then the physically largest
        BUSY_RE = re.compile(r"LGC|arjuna|nakula|sadewa|jb\d|jetbus|bus", re.I)
        def volume(go):
            acc = []
            walk_parts(go, acc, max_depth=12)
            lo, hi = bus_world_extent(acc)
            return max(0.0, (hi[0]-lo[0]) * (hi[1]-lo[1]) * (hi[2]-lo[2]))

        named = [b for b in buses if BUSY_RE.search(getattr(b, "m_Name", "") or "")]
        pool = named if named else buses
        chosen = max(pool, key=volume)
    bus_name = getattr(chosen, "m_Name", "bus")
    print(f"bus: {bus_name}")

    out_path = args.out or "bussid.bspk"
    with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        bus_dir = "buses/bus0"
        info = build_bus(env, chosen, z, bus_dir, args.max_parts)
        if info is None:
            print("failed to export bus geometry", file=sys.stderr)
            return 1
        print(f"  bus exported: {info['parts']} parts, {info['wheels']} wheels, dims {info['dims']}")

        print("extracting map textures / trees / stop names …")
        map_json = build_map(env, z, "map")
        print(f"  road={map_json.get('road_texture')} grass={map_json.get('grass_texture')} "
              f"trees={len(map_json.get('trees', []))} stops={len(map_json.get('stop_names', []))}")

        audio = {}
        if not args.no_audio:
            print("extracting audio …")
            audio = build_audio(env, z, "audio")
            print(f"  audio: {audio or 'none found'}")

        manifest = {
            "format": 1,
            "name": f"BUSSID 4.7.1 — {bus_name}",
            "source": os.path.basename(args.input),
            "created": time.strftime("%Y-%m-%d %H:%M:%S"),
            "buses": ["bus0"],
            "map": map_json,
            "audio": audio,
        }
        z.writestr("manifest.json", json.dumps(manifest, indent=1))
    size = os.path.getsize(out_path)
    print(f"\nwrote {out_path} ({size/1e6:.1f} MB) in {time.time()-t0:.0f}s")
    print("upload it in the game (Load .bspk) or serve it and use ?url= …")
    return 0


def cmd_inspect(args):
    with zipfile.ZipFile(args.pack) as z:
        infos = z.infolist()
        print(f"{args.pack}: {len(infos)} entries, {sum(i.file_size for i in infos)/1e6:.1f} MB raw")
        manifest = json.loads(z.read("manifest.json"))
        print(json.dumps(manifest, indent=2)[:2500])
        print("\nfiles:")
        for i in infos:
            print(f"  {i.file_size/1024:9.1f} KB  {i.filename}")
    return 0


def cmd_serve(args):
    import http.server
    import socketserver

    root = os.path.dirname(os.path.abspath(args.pack)) or "."
    fname = os.path.basename(args.pack)

    class H(http.server.SimpleHTTPRequestHandler):
        def __init__(self, *a, **kw):
            super().__init__(*a, directory=root, **kw)

        def end_headers(self):
            self.send_header("Access-Control-Allow-Origin", "*")
            super().end_headers()

    with socketserver.TCPServer(("", args.port), H) as httpd:
        url = f"http://localhost:{args.port}/{fname}"
        print(f"serving {args.pack}")
        print(f"open the game with:  ?url={url}")
        print("Ctrl+C to stop")
        httpd.serve_forever()
    return 0


def main():
    ap = argparse.ArgumentParser(
        description="Convert a Bussid XAPK into a compact .bspk asset pack "
                    "for the fan-made web port (personal use).")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("pack", help="build a .bspk from an XAPK / APK / folder / URL")
    p.add_argument("input")
    p.add_argument("-o", "--out", default="bussid.bspk")
    p.add_argument("--bus", default=None, help="bus family name to extract")
    p.add_argument("--list-buses", action="store_true")
    p.add_argument("--no-audio", action="store_true")
    p.add_argument("--max-parts", type=int, default=40)
    p.set_defaults(fn=cmd_pack)

    p = sub.add_parser("inspect", help="list the contents of a .bspk")
    p.add_argument("pack")
    p.set_defaults(fn=cmd_inspect)

    p = sub.add_parser("serve", help="serve a pack with CORS for ?url= loading")
    p.add_argument("pack")
    p.add_argument("--port", type=int, default=8080)
    p.set_defaults(fn=cmd_serve)

    args = ap.parse_args()
    raise SystemExit(args.fn(args))


if __name__ == "__main__":
    main()
