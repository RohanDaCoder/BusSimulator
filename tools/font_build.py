#!/usr/bin/env python3
"""Build the game's UI fonts (game/fonts/) - generated, never committed.

The repo ships no binaries: the Saira fonts (Google Fonts, OFL) are
downloaded from pinned google/fonts sources and transformed once into the
exact cuts the HUD theme loads (game/scenes/hud/ui_theme.gd):

  Saira-Regular / -Medium / -SemiBold   instanced from the variable font
                                        (wght 400/500/600, wdth 100) with
                                        TABULAR FIGURES baked in
                                        (font_tnum.py - Godot 4.7 has no
                                        per-label tnum toggle)
  SairaCondensed-Regular / -Bold        used as downloaded
  SairaCondensed-SemiBold               + roll-sign letter tracking baked in
                                        (font_tracking.py - Godot 4.7 has NO
                                        letter-spacing property at all)
  OFL.txt                               the license, redistributed with the
                                        fonts it covers

Usage:
  pip install fonttools
  python3 tools/font_build.py            # skips if game/fonts/ is complete
  python3 tools/font_build.py --force    # rebuild from the pinned sources

CI (game.yml) runs this before `--import`. A fresh clone needs it once or
every Label falls back to Godot's default font (and the test gate's
"app: hud fonts loaded" check fails loudly).
"""
from __future__ import annotations

import argparse
import hashlib
import io
import os
import sys
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # font_tnum / font_tracking helpers
import font_tnum          # noqa: E402
import font_tracking      # noqa: E402
from font_tnum import _pin_head  # noqa: E402 - keep head.modified pinned: reproducible builds

RAW = "https://raw.githubusercontent.com/google/fonts/main/ofl"
FONTS_DIR = os.path.join(HERE, "..", "game", "fonts")

# Pinned upstream sources (sha256) - a moved/changed upstream must fail
# loudly here, not render subtly differently in the game.
SOURCES = {
    f"{RAW}/saira/Saira%5Bwdth,wght%5D.ttf": (
        "9d050fc5a01c85f74c4257c207d50b55d1e40c37308c642f974a2c5003231dde",
        "Saira-VF.ttf",
    ),
    f"{RAW}/sairacondensed/SairaCondensed-Regular.ttf": (
        "8f26edd9f227794818b66f936037dc35bd22674b287087d5d19a93d554d9a6f6",
        "SairaCondensed-Regular.ttf",
    ),
    f"{RAW}/sairacondensed/SairaCondensed-SemiBold.ttf": (
        "30f8ed4d078211003a9715c80c51ce031bab5c9a17e8771182e4c4599205634b",
        "SairaCondensed-SemiBold.ttf",
    ),
    f"{RAW}/sairacondensed/SairaCondensed-Bold.ttf": (
        "560297e4bccfb8c6e643095e716b5ea2ea9d7289801ddd79ab901698ffb0dee6",
        "SairaCondensed-Bold.ttf",
    ),
    f"{RAW}/saira/OFL.txt": (
        "f2665d4718b452b3818a877191355ac884a6b9b419d35408fe7ee487e9e8f30f",
        "OFL.txt",
    ),
}

OUTPUTS = [
    "Saira-Regular.ttf",
    "Saira-Medium.ttf",
    "Saira-SemiBold.ttf",
    "SairaCondensed-Regular.ttf",
    "SairaCondensed-SemiBold.ttf",
    "SairaCondensed-Bold.ttf",
    "OFL.txt",
]


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def fetch(url: str, want_sha: str) -> bytes:
    print(f"[fonts] fetch {url}")
    with urllib.request.urlopen(url, timeout=60) as r:
        data = r.read()
    got = sha256(data)
    if got != want_sha:
        sys.exit(f"[fonts] SOURCE HASH MISMATCH for {url}\n  want {want_sha}\n  got  {got}\n"
                 "Upstream moved - re-pin SOURCES after reviewing the change.")
    return data


def write(path: str, data: bytes) -> None:
    with open(path, "wb") as f:
        f.write(data)
    print(f"[fonts] wrote {os.path.relpath(path, HERE + '/..')} ({len(data)} bytes, sha256 {sha256(data)[:12]}…)")


def complete() -> bool:
    return all(os.path.isfile(os.path.join(FONTS_DIR, n)) for n in OUTPUTS)


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--force", action="store_true", help="rebuild even if game/fonts/ is complete")
    args = ap.parse_args()

    os.makedirs(FONTS_DIR, exist_ok=True)
    if complete() and not args.force:
        print("[fonts] game/fonts/ is complete - nothing to do (use --force to rebuild)")
        return

    cache: dict[str, bytes] = {}
    for url, (want, name) in SOURCES.items():
        cache[name] = fetch(url, want)

    from fontTools import ttLib
    from fontTools.varLib import instancer

    # Saira statics from the variable font + baked tabular figures.
    for wght, out in ((400, "Saira-Regular.ttf"), (500, "Saira-Medium.ttf"), (600, "Saira-SemiBold.ttf")):
        buf = io.BytesIO(cache["Saira-VF.ttf"])
        font = instancer.instantiateVariableFont(ttLib.TTFont(buf), {"wght": wght, "wdth": 100})
        font_tnum.bake_tt(font)          # tnum alternates become the default digits
        _pin_head(font)
        blob = io.BytesIO()
        font.save(blob)
        write(os.path.join(FONTS_DIR, out), blob.getvalue())

    # Condensed cuts as downloaded...
    write(os.path.join(FONTS_DIR, "SairaCondensed-Regular.ttf"), cache["SairaCondensed-Regular.ttf"])
    write(os.path.join(FONTS_DIR, "SairaCondensed-Bold.ttf"), cache["SairaCondensed-Bold.ttf"])

    # ...except the LED cut, which gets roll-sign tracking baked in.
    led = io.BytesIO(cache["SairaCondensed-SemiBold.ttf"])
    led_font = ttLib.TTFont(led)
    font_tracking.track_tt(led_font, 40)  # +40/1000 em tracking, LED strips only
    _pin_head(led_font)
    blob = io.BytesIO()
    led_font.save(blob)
    write(os.path.join(FONTS_DIR, "SairaCondensed-SemiBold.ttf"), blob.getvalue())

    write(os.path.join(FONTS_DIR, "OFL.txt"), cache["OFL.txt"])
    print("[fonts] done - run `godot --headless --path game --import` to register them")


if __name__ == "__main__":
    main()
