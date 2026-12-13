#!/usr/bin/env python3
"""bsn_mesh.py - binary writers and face geometry for tools/bsn_pack.py.

Two pieces, both pure stdlib:

- BMSH (docs/PACK_SPEC.md section 7): the pack's mesh container. Positions are
  stored in ENGINE space (the packer mirrors the source world's X once, here,
  never in gameplay code) and triangles are wound counter-clockwise from the
  outside - the engine flips that once more for Godot's clockwise fronts.
- PNG: map textures are generated (asphalt, facades, grass, roofs) so a pack
  build needs no image library. RGB8, filter 0 - enough for albedo maps.

`Mesh` is a plain accumulator: append vertices/faces, then `to_bytes()`.
Every face helper takes its outward normal and fixes the winding itself, so
callers never have to reason about which rotation of a quad is front-facing.
"""

from __future__ import annotations

import array
import math
import random
import struct
import sys
import zlib
from typing import Sequence

Vec3 = tuple[float, float, float]
Vec2 = tuple[float, float]
Face = Sequence[tuple[Vec3, Vec2]]

BMSH_MAGIC = 0x48534D42  # "BMSH" as a little-endian u32


def _floats(values: Sequence[float]) -> bytes:
    a = array.array("f", values)
    if sys.byteorder != "little":
        a.byteswap()
    return a.tobytes()


def _uints(values: Sequence[int]) -> bytes:
    a = array.array("I", values)
    if sys.byteorder != "little":
        a.byteswap()
    return a.tobytes()


def bmsh_bytes(positions: Sequence[float], normals: Sequence[float],
               uvs: Sequence[float], indices: Sequence[int]) -> bytes:
    """BMSH v1 with normals and UVs (flags 3)."""
    vertex_count = len(positions) // 3
    if vertex_count == 0 or len(indices) == 0 or len(indices) % 3 != 0:
        raise ValueError("BMSH needs vertices and complete triangles")
    if len(normals) != len(positions) or len(uvs) != vertex_count * 2:
        raise ValueError("BMSH attribute counts disagree")
    header = struct.pack("<5I", BMSH_MAGIC, 1, 3, vertex_count, len(indices))
    return header + _floats(positions) + _floats(normals) + _floats(uvs) + _uints(indices)


def _cross(a: Vec3, b: Vec3) -> Vec3:
    return (a[1] * b[2] - a[2] * b[1],
            a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0])


def _sub(a: Vec3, b: Vec3) -> Vec3:
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _dot(a: Vec3, b: Vec3) -> float:
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _normalize(v: Vec3) -> Vec3:
    n = math.sqrt(_dot(v, v))
    return (v[0] / n, v[1] / n, v[2] / n) if n > 1e-9 else (0.0, 1.0, 0.0)


class Mesh:
    """Vertex/index accumulator with outward-normal face helpers."""

    def __init__(self) -> None:
        self.positions: list[float] = []
        self.normals: list[float] = []
        self.uvs: list[float] = []
        self.indices: list[int] = []

    def vertex_count(self) -> int:
        return len(self.positions) // 3

    def add_vertex(self, p: Vec3, n: Vec3, uv: Vec2) -> int:
        i = self.vertex_count()
        self.positions.extend(p)
        self.normals.extend(n)
        self.uvs.extend(uv)
        return i

    def add_tri(self, face: list[tuple[Vec3, Vec2]], normal: Vec3) -> None:
        if _dot(_cross(_sub(face[1][0], face[0][0]), _sub(face[2][0], face[0][0])), normal) < 0.0:
            face = [face[0], face[2], face[1]]
        i = [self.add_vertex(p, normal, uv) for p, uv in face]
        self.indices.extend(i)

    def add_quad(self, face: list[tuple[Vec3, Vec2]], normal: Vec3) -> None:
        if _dot(_cross(_sub(face[1][0], face[0][0]), _sub(face[2][0], face[0][0])), normal) < 0.0:
            face = [face[0], face[3], face[2], face[1]]
        i = [self.add_vertex(p, normal, uv) for p, uv in face]
        self.indices.extend((i[0], i[1], i[2], i[0], i[2], i[3]))

    def to_bytes(self) -> bytes:
        # author UVs with a top-left origin (v=0 at the top); the pack stores
        # Unity's bottom-left origin, so flip V here, once (Bmsh.parse flips
        # it back - docs/PACK_SPEC.md section 9)
        uvs = list(self.uvs)
        for i in range(1, len(uvs), 2):
            uvs[i] = 1.0 - uvs[i]
        return bmsh_bytes(self.positions, self.normals, uvs, self.indices)


# ---------------------------------------------------------------------------
# generated textures (all deterministic - rebuilding a pack gives the same bytes)
# ---------------------------------------------------------------------------

def _noise(rng: random.Random, amount: int) -> int:
    return rng.randint(-amount, amount)


def _clamp_byte(v: int) -> int:
    return 0 if v < 0 else (255 if v > 255 else v)


def png_bytes(width: int, height: int, rows: Sequence[bytes]) -> bytes:
    """RGB8 PNG, one `rows` entry per scanline (3*width bytes each)."""
    if len(rows) != height or any(len(r) != width * 3 for r in rows):
        raise ValueError("PNG rows disagree with the image size")

    def chunk(tag: bytes, data: bytes) -> bytes:
        return (struct.pack(">I", len(data)) + tag + data
                + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF))

    raw = b"".join(b"\x00" + row for row in rows)
    ihdr = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr)
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def texture_asphalt_plain(size: int = 64) -> bytes:
    rng = random.Random(0xA5FA17)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            v = 66 + _noise(rng, 7)
            row.extend((_clamp_byte(v), _clamp_byte(v), _clamp_byte(v + 2)))
        rows.append(bytes(row))
    return png_bytes(size, size, rows)


def texture_asphalt_road(width: int = 64, height: int = 256) -> bytes:
    """One tile = the full road width by 8 m: a dashed centre line."""
    rng = random.Random(0x0AD5EED)
    rows = []
    for y in range(height):
        row = bytearray()
        dash = y < height // 2
        for x in range(width):
            v = 64 + _noise(rng, 6)
            # tyre-polished strips either side of the centre
            if 8 <= x < 22 or width - 22 <= x < width - 8:
                v += 3
            if dash and abs(x - width // 2) <= 1:
                v = 196 + _noise(rng, 12)
            row.extend((_clamp_byte(v), _clamp_byte(v), _clamp_byte(v + 2)))
        rows.append(bytes(row))
    return png_bytes(width, height, rows)


def texture_grass(size: int = 128) -> bytes:
    rng = random.Random(0x6A55)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            n = _noise(rng, 10)
            if (x * 7 + y * 11) % 97 < 3:
                n -= 14
            row.extend((_clamp_byte(74 + n), _clamp_byte(108 + n), _clamp_byte(56 + n // 2)))
        rows.append(bytes(row))
    return png_bytes(size, size, rows)


def texture_roof(size: int = 64) -> bytes:
    rng = random.Random(0x300F)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            v = 52 + _noise(rng, 5)
            if x % 16 == 0 or y % 16 == 0:
                v -= 10
            row.extend((_clamp_byte(v), _clamp_byte(v), _clamp_byte(v + 1)))
        rows.append(bytes(row))
    return png_bytes(size, size, rows)


def texture_pavement(size: int = 64) -> bytes:
    """Footpath / road verge: light concrete with paving joints."""
    rng = random.Random(0x5DEA)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            v = 148 + _noise(rng, 7)
            if y % 16 == 0:
                v -= 18
            if x % 32 == 0:
                v -= 12
            row.extend((_clamp_byte(v), _clamp_byte(v - 2), _clamp_byte(v - 7)))
        rows.append(bytes(row))
    return png_bytes(size, size, rows)


def texture_plot(size: int = 64) -> bytes:
    """Building plot: packed earth / gravel, so blocks do not float in grass."""
    rng = random.Random(0x9A55)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            v = 116 + _noise(rng, 9)
            if (x * 13 + y * 7) % 53 < 2:
                v -= 12
            row.extend((_clamp_byte(v), _clamp_byte(v - 8), _clamp_byte(v - 24)))
        rows.append(bytes(row))
    return png_bytes(size, size, rows)


# facade variations: (base rgb, window rgb, sill rgb)
_FACADES = [
    ((196, 184, 164), (54, 66, 82), (150, 138, 120)),   # beige concrete
    ((172, 172, 170), (48, 58, 70), (132, 132, 130)),   # grey concrete
    ((150, 92, 74), (44, 50, 58), (112, 66, 54)),        # brick
    ((122, 134, 148), (70, 96, 120), (96, 106, 118)),    # glazed block
]


def texture_facade(variation: int, size: int = 128) -> bytes:
    """8 m x 8 m tile: two 4 m floors, two windows per floor."""
    base, glass, sill = _FACADES[variation % len(_FACADES)]
    rng = random.Random(0xFACADE + variation * 97)
    windows = [(10, 46), (74, 110)]
    rows = []
    for y in range(size):
        row = bytearray()
        floor_y = y % (size // 2)
        for x in range(size):
            c = [base[0] + _noise(rng, 6), base[1] + _noise(rng, 6), base[2] + _noise(rng, 6)]
            if floor_y < 5 or floor_y >= size // 2 - 2:
                c = [sill[0] + _noise(rng, 5), sill[1] + _noise(rng, 5), sill[2] + _noise(rng, 5)]
            for x0, x1 in windows:
                if x0 <= x < x1 and 12 <= floor_y < 42:
                    c = [glass[0] + _noise(rng, 5), glass[1] + _noise(rng, 5), glass[2] + _noise(rng, 6)]
                    # a diagonal reflection streak on each pane
                    if (x - x0) + (floor_y - 12) == 18 or (x - x0) + (floor_y - 12) == 19:
                        c = [min(255, c[0] + 40), min(255, c[1] + 44), min(255, c[2] + 48)]
                    if x == x0 or x == x1 - 1 or floor_y == 12 or floor_y == 41:
                        c = [sill[0], sill[1], sill[2]]
            row.extend((_clamp_byte(c[0]), _clamp_byte(c[1]), _clamp_byte(c[2])))
        rows.append(bytes(row))
    return png_bytes(size, size, rows)


# ---------------------------------------------------------------------------
# high-level faces
# ---------------------------------------------------------------------------

def add_building(walls: Mesh, roofs: Mesh, cx: float, cz: float, yaw: float,
                 length: float, depth: float, height: float, base_y: float,
                 foundation: float = 3.0) -> None:
    """One oriented box: four textured walls plus a roof quad.

    Positions are ENGINE space (x already mirrored by the caller). The box is
    centred on the building item's node line, which is where the SCS AABB
    centre sits (measured across the BSN dump: median offset 0.2 m). The
    walls start `foundation` metres below the terrain so a slope never opens
    a gap under a building.
    """
    fx, fz = math.sin(yaw), math.cos(yaw)   # forward
    rx, rz = math.cos(yaw), -math.sin(yaw)  # right
    hl, hd = length * 0.5, depth * 0.5
    bottom = base_y - foundation
    top = base_y + height

    def corner(along: float, across: float) -> tuple[float, float]:
        return (cx + fx * along + rx * across, cz + fz * along + rz * across)

    fl = corner(hl, -hd)
    fr = corner(hl, hd)
    br = corner(-hl, hd)
    bl = corner(-hl, -hd)

    def wall(a: tuple[float, float], b: tuple[float, float], normal: Vec3) -> None:
        run = math.hypot(b[0] - a[0], b[1] - a[1])
        u1 = run / 8.0
        # ground level is v=0: the underground foundation takes negative V so
        # the facade's ground floor / windows always land on the visible wall
        v0 = -foundation / 8.0
        v1 = height / 8.0
        face = [((a[0], bottom, a[1]), (0.0, v0)),
                ((b[0], bottom, b[1]), (u1, v0)),
                ((b[0], top, b[1]), (u1, v1)),
                ((a[0], top, a[1]), (0.0, v1))]
        walls.add_quad(face, normal)

    wall(fl, fr, (fx, 0.0, fz))            # front
    wall(fr, br, (rx, 0.0, rz))            # right
    wall(br, bl, (-fx, 0.0, -fz))          # back
    wall(bl, fl, (-rx, 0.0, -rz))          # left

    roof = [((bl[0], top, bl[1]), (0.0, 0.0)),
            ((br[0], top, br[1]), (1.0, 0.0)),
            ((fr[0], top, fr[1]), (1.0, 1.0)),
            ((fl[0], top, fl[1]), (0.0, 1.0))]
    roofs.add_quad(roof, (0.0, 1.0, 0.0))
