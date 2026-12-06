"""Bake Saira's tnum (tabular figure) alternates in as the DEFAULT digits.

Saira ships proportional digits; the tnum GSUB feature swaps them for
equal-advance .tf glyphs. Godot 4.7 Label has no per-label OpenType feature
toggle, so for stable HUD readouts (speed, money) the digit cmap entries are
remapped to the .tf glyphs once, at font-build time.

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


def bake_tt(font: TTFont) -> None:
    gsub = font["GSUB"].table
    swap: dict[str, str] = {}
    for fr in gsub.FeatureList.FeatureRecord:
        if fr.FeatureTag != "tnum":
            continue
        for idx in fr.Feature.LookupListIndex:
            lookup = gsub.LookupList.Lookup[idx]
            for st in lookup.SubTable:
                if hasattr(st, "mapping"):
                    for k, v in st.mapping.items():
                        swap[k] = v
    if not swap:
        print("[tnum] no tnum feature found - font left as-is")
        return
    cmap = font.getBestCmap()
    n = 0
    for d in "0123456789":
        g = cmap[ord(d)]
        if g in swap:
            cmap[ord(d)] = swap[g]
            n += 1
    # unique family name so Godot's font cache never confuses variants
    fam = font["name"].getDebugName(1) or "Saira"
    wght = font["OS/2"].usWeightClass
    for nid in (1, 4, 6, 16):
        try:
            font["name"].setName(f"{fam} TF {wght}", nid, 3, 1, 0x409)
        except Exception:
            pass
    print(f"[tnum] remapped {n} digits to .tf alternates")


def bake(path: str) -> None:
    font = TTFont(path)
    bake_tt(font)
    _pin_head(font)
    font.save(path)
    print(f"[tnum] {path} rewritten")


if __name__ == "__main__":
    for p in sys.argv[1:]:
        bake(p)
