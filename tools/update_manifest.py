#!/usr/bin/env python3
"""Write bs_update.json, the self-updater's manifest (release.yml export job).

The in-game updater (game/autoload/updater.gd) refuses to talk to the GitHub
API - api.github.com is rate-limited and blocked on some networks. Instead
every release ships this static manifest as a release asset, and the game
fetches a plain HTTPS URL that always resolves to the newest non-prerelease:

    https://github.com/<repo>/releases/latest/download/bs_update.json

(Prerelease tags therefore never reach players through the updater - the
`latest` shortcut only serves stable releases; download those by hand.)

The manifest names the bare single-file executables (the export presets
embed the .pck and the .NET publish output, so one binary IS the whole
game), their SHA-256 and size,
the release-notes URL and how many hours "Remind me later" snoozes the
update board.

Run from the repo root after the export step:

    python3 tools/update_manifest.py --builds game/builds \
        --tag v0.7.2 --repo RohanDaCoder/BusSimulator
"""

import argparse
import hashlib
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

# platform key (updater.gd picks by OS feature) -> bare export file name
ASSETS = {
    "windows": "BusSimulator-Windows-x86_64.exe",
    "linux": "BusSimulator-Linux-x86_64",
}
DELAY_HOURS = 24  # how long "Remind me later" hides the board


def sha256_of(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--builds", type=Path, required=True,
                        help="directory holding the exported builds")
    parser.add_argument("--tag", required=True, help="release tag, e.g. v0.7.2")
    parser.add_argument("--repo", required=True, help="owner/name slug")
    args = parser.parse_args()

    version = args.tag[1:] if args.tag.startswith("v") else args.tag
    base_url = f"https://github.com/{args.repo}/releases/download/{args.tag}"
    platforms = {}
    for key, name in ASSETS.items():
        path = args.builds / name
        if not path.is_file():
            print(f"missing export: {path}", file=sys.stderr)
            return 1
        platforms[key] = {
            "url": f"{base_url}/{name}",
            "sha256": sha256_of(path),
            "size": path.stat().st_size,
        }

    manifest = {
        "schema": 1,
        "product": "Bus Simulator",
        "version": version,
        "tag": args.tag,
        "channel": "prerelease" if "-" in args.tag else "stable",
        "date": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "notes_url": f"https://github.com/{args.repo}/releases/tag/{args.tag}",
        "delay_hours": DELAY_HOURS,
        "platforms": platforms,
    }
    out = args.builds / "bs_update.json"
    out.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {out}:")
    print(json.dumps(manifest, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
