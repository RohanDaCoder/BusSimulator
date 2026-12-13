#!/usr/bin/env python3
"""bsn_geo.py - terrain sampling and polygon helpers for tools/bsn_pack.py.

The BSN source map stores elevations on road/prefab/building nodes, not as a
global heightmap. `HeightGrid` turns those scattered samples into a regular
field (nearest-neighbour fill for gaps, light smoothing), and `GridField`
rasterizes that field into the u16 grid `map.heightmap` expects and samples it
with EXACTLY the engine's bilinear convention - the generated terrain mesh and
the bus's ground follow therefore agree by construction.

Also here: convex hulls with a disc offset (prefab junction patches) and the
road-width table. SCS road Kdop bounds include the side terrain band; the
band's perpendicular extent still ranks a motorway above an alley, so the
packer buckets it into three widths instead of pretending it is the tarmac.
"""

from __future__ import annotations

import array
import math
import sys
from collections import defaultdict, deque
from typing import Iterable, Sequence

Point = tuple[float, float]


class HeightGrid:
    """Scattered (x, z, y) samples -> a filled, smoothed regular field."""

    def __init__(self, x0: float, z0: float, size: float, cell: float = 50.0) -> None:
        self.x0 = x0
        self.z0 = z0
        self.cell = cell
        self.nx = int(math.ceil(size / cell)) + 1
        self.nz = self.nx
        self._sum = [0.0] * (self.nx * self.nz)
        self._cnt = [0.0] * (self.nx * self.nz)
        self.height: list[float] = []

    def add(self, x: float, z: float, y: float) -> None:
        ix = int(math.floor((x - self.x0) / self.cell))
        iz = int(math.floor((z - self.z0) / self.cell))
        if 0 <= ix < self.nx and 0 <= iz < self.nz and math.isfinite(y):
            k = iz * self.nx + ix
            self._sum[k] += y
            self._cnt[k] += 1.0

    def build(self, fallback: float) -> None:
        n = self.nx * self.nz
        h = [self._sum[i] / self._cnt[i] if self._cnt[i] > 0.0 else math.nan
             for i in range(n)]
        queue: deque[int] = deque()
        for i in range(n):
            if not math.isnan(h[i]):
                queue.append(i)
        if not queue:  # no samples at all: a flat field at the fallback
            self.height = [fallback] * n
            return
        while queue:
            i = queue.popleft()
            ix, iz = i % self.nx, i // self.nx
            for jx, jz in ((ix - 1, iz), (ix + 1, iz), (ix, iz - 1), (ix, iz + 1)):
                if 0 <= jx < self.nx and 0 <= jz < self.nz:
                    j = jz * self.nx + jx
                    if math.isnan(h[j]):
                        h[j] = h[i]
                        queue.append(j)
        # two light box-blur passes: road nodes are noisy +/- a few decimetres
        for _ in range(2):
            src = h
            out = list(src)
            for iz in range(self.nz):
                z0 = max(0, iz - 1)
                z1 = min(self.nz - 1, iz + 1)
                for ix in range(self.nx):
                    x0 = max(0, ix - 1)
                    x1 = min(self.nx - 1, ix + 1)
                    total = 0.0
                    count = 0
                    for jz in range(z0, z1 + 1):
                        base = jz * self.nx
                        for jx in range(x0, x1 + 1):
                            total += src[base + jx]
                            count += 1
                    out[iz * self.nx + ix] = total / count
            h = out
        self.height = h

    def at(self, x: float, z: float) -> float:
        if not self.height:
            raise RuntimeError("HeightGrid.build() first")
        fx = (x - self.x0) / self.cell - 0.5
        fz = (z - self.z0) / self.cell - 0.5
        ix = min(max(int(math.floor(fx)), 0), self.nx - 1)
        iz = min(max(int(math.floor(fz)), 0), self.nz - 1)
        tx = min(max(fx - ix, 0.0), 1.0)
        tz = min(max(fz - iz, 0.0), 1.0)
        ix1 = min(ix + 1, self.nx - 1)
        iz1 = min(iz + 1, self.nz - 1)
        h = self.height
        h00 = h[iz * self.nx + ix]
        h10 = h[iz * self.nx + ix1]
        h01 = h[iz1 * self.nx + ix]
        h11 = h[iz1 * self.nx + ix1]
        return (h00 * (1.0 - tx) * (1.0 - tz) + h10 * tx * (1.0 - tz)
                + h01 * (1.0 - tx) * tz + h11 * tx * tz)


class GridField:
    """A u16 ground grid sampled exactly like BspkPack.ground_height."""

    def __init__(self, values: list[int], nx: int, nz: int, x0: float, z0: float,
                 cell: float, y_min: float, y_scale: float) -> None:
        self.values = values
        self.nx = nx
        self.nz = nz
        self.x0 = x0
        self.z0 = z0
        self.cell = cell
        self.y_min = y_min
        self.y_scale = y_scale

    @classmethod
    def from_height_grid(cls, grid: HeightGrid, x0: float, z0: float,
                         size: float, cell: float = 10.0) -> "GridField":
        nx = int(math.ceil(size / cell)) + 1
        nz = nx
        lo = min(grid.height)
        hi = max(grid.height)
        y_min = lo - 0.5
        y_scale = (hi - lo + 1.0) / 60000.0
        if y_scale <= 0.0:
            y_scale = 1.0
        values: list[int] = []
        for iz in range(nz):
            z = z0 + (iz + 0.5) * cell
            for ix in range(nx):
                x = x0 + (ix + 0.5) * cell
                v = (grid.at(x, z) - y_min) / y_scale
                values.append(0 if v < 0.0 else (65535 if v > 65535.0 else int(round(v))))
        return cls(values, nx, nz, x0, z0, cell, y_min, y_scale)

    def at(self, x: float, z: float) -> float:
        fx = (x - self.x0) / self.cell - 0.5
        fz = (z - self.z0) / self.cell - 0.5
        ix = min(max(int(math.floor(fx)), 0), self.nx - 1)
        iz = min(max(int(math.floor(fz)), 0), self.nz - 1)
        tx = min(max(fx - ix, 0.0), 1.0)
        tz = min(max(fz - iz, 0.0), 1.0)
        ix1 = min(ix + 1, self.nx - 1)
        iz1 = min(iz + 1, self.nz - 1)
        h = self.values
        w = self.nx
        h00 = h[iz * w + ix]
        h10 = h[iz * w + ix1]
        h01 = h[iz1 * w + ix]
        h11 = h[iz1 * w + ix1]
        g = (h00 * (1.0 - tx) * (1.0 - tz) + h10 * tx * (1.0 - tz)
             + h01 * (1.0 - tx) * tz + h11 * tx * tz)
        return self.y_min + g * self.y_scale

    def bin_bytes(self) -> bytes:
        a = array.array("H", self.values)
        if sys.byteorder != "little":
            a.byteswap()
        return a.tobytes()


# ---------------------------------------------------------------------------
# polygons
# ---------------------------------------------------------------------------

def convex_hull(points: Iterable[Point]) -> list[Point]:
    """Andrew's monotone chain, counter-clockwise, no duplicate points."""
    pts = sorted(set((round(x, 3), round(z, 3)) for x, z in points))
    if len(pts) <= 2:
        return pts

    def cross(o: Point, a: Point, b: Point) -> float:
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower: list[Point] = []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0.0:
            lower.pop()
        lower.append(p)
    upper: list[Point] = []
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0.0:
            upper.pop()
        upper.append(p)
    return lower[:-1] + upper[:-1]


def offset_convex(poly: Sequence[Point], radius: float, segments: int = 12) -> list[Point]:
    """Minkowski sum of a convex polygon with a disc, approximated by a 12-gon.

    The result contains the original polygon grown by `radius` in every
    direction, with rounded corners - exactly the "asphalt apron" a prefab
    junction needs where its road ends connect.
    """
    if not poly:
        return []
    pts: list[Point] = []
    for x, z in poly:
        for k in range(segments):
            a = math.tau * k / segments
            pts.append((x + radius * math.cos(a), z + radius * math.sin(a)))
    return convex_hull(pts)


# ---------------------------------------------------------------------------
# road widths
# ---------------------------------------------------------------------------

def _median(values: list[float]) -> float:
    values = sorted(values)
    return values[len(values) // 2] if values else 0.0


def band_extent(dx: float, dz: float, length: float, theta: float) -> float:
    """Perpendicular extent of an axis-aligned box around a road segment.

    For a straight band of length L at angle theta the AABB is
    `dx = L|cos| + W|sin|`, `dz = L|sin| + W|cos|`; solve both for W and
    average the estimates that are conditioned well.
    """
    c, s = abs(math.cos(theta)), abs(math.sin(theta))
    vals: list[float] = []
    if s > 0.2:
        vals.append((dx - length * c) / s)
    if c > 0.2:
        vals.append((dz - length * s) / c)
    vals = [v for v in vals if v > -1.0]
    return sum(vals) / len(vals) if vals else 0.0


def width_table(roads: Sequence[dict]) -> dict[str, float]:
    """Road look -> tarmac width (m), bucketed from the global band medians."""
    samples: dict[str, list[float]] = defaultdict(list)
    for r in roads:
        box = r.get("box")
        if not box:
            continue
        a, b = r["a"], r["b"]
        length = math.hypot(b["x"] - a["x"], b["z"] - a["z"])
        if length < 1.0:
            continue
        theta = math.atan2(b["z"] - a["z"], b["x"] - a["x"])
        extent = band_extent(box["max"][0] - box["min"][0],
                             box["max"][2] - box["min"][2], length, theta)
        if 2.0 <= extent <= 500.0:
            samples[r["type"]].append(extent)
    widths: dict[str, float] = {}
    for road_type, vals in samples.items():
        m = _median(vals)
        if m < 38.0:
            widths[road_type] = 10.0
        elif m < 62.0:
            widths[road_type] = 12.0
        elif m < 100.0:
            widths[road_type] = 14.0
        else:
            widths[road_type] = 16.0
    return widths
