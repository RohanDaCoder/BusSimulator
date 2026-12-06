"""Bake letter tracking into a font: add `units` to every glyph advance.

Godot 4.7.2 has no letter-spacing property on FontFile/Label, and the LED
roll-sign look needs tracked-out caps. The Condensed SemiBold is dedicated
to LED strips, so every glyph advance is widened once at font-build time
(+40/1000 em  =  4px at 100px em  ~= the roll-sign look).

Used by tools/font_build.py; also runnable standalone on a .ttf.
"""
from __future__ import annotations

import sys

from fontTools.ttLib import TTFont


# fonttools stamps head.modified with the save time - pin it so builds are
# reproducible (same sources + same ops = identical bytes).
def _pin_head(font: TTFont) -> None:
    font.recalcTimestamp = False
    font["head"].modified = 0


def track_tt(font: TTFont, units: int) -> None:
    hmtx = font["hmtx"]
    n = 0
    for g in hmtx.metrics:
        adv, lsb = hmtx.metrics[g]
        hmtx.metrics[g] = (adv + units, lsb)
        n += 1
    fam = font["name"].getDebugName(1) or "Saira"
    for nid in (1, 4, 6, 16):
        try:
            font["name"].setName(f"{fam} LED", nid, 3, 1, 0x409)
        except Exception:
            pass
    print(f"[track] +{units} on {n} glyph advances")


def track(path: str, units: int) -> None:
    font = TTFont(path)
    track_tt(font, units)
    _pin_head(font)
    font.save(path)
    print(f"[track] {path} rewritten")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit("usage: font_tracking.py FONT.ttf UNITS")
    track(sys.argv[1], int(sys.argv[2]))
