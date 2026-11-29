#!/usr/bin/env python3
"""BUSSID asset extraction worker for the BusSimulator Windows port.

Extracts game assets from Bus Simulator Indonesia (BUSSID) XAPK/APK files into
PNG / OBJ / WAV / JSON files you can import into the Unity port project.

What it reads:
  - .xapk  : the whole XAPK - finds every split APK inside. Asset-pack APKs
             (assets/assetpack/<name>) are UnityFS AssetBundles built with the
             same Unity version as this project (2022.3.62f2); base_assets APK
             (assets/bin/Data) is the classic Unity player data.
  - .apk   : a single split APK (same handling as above).
  - any other file is loaded directly (AssetBundle or serialized file).

Usage examples:
  python extract_assets.py --input BusSimulatorIndonesia_4.7.1.xapk --list-packs
  python extract_assets.py --input game.xapk --packs default --types tex,mesh
  python extract_assets.py --input game.xapk --packs d_bali --out Assets/_BusSim/Content
  python extract_assets.py --input game.xapk --include-data --packs default
  python extract_assets.py --input game.xapk --inventory --packs default,d_jatim
  python extract_assets.py --input game.xapk --packs default --limit 40   # quick test

Requires: pip install "UnityPy>=1.25"

IMPORTANT: only use this with your own legally obtained copy of the game, for
personal study and interoperability. Never commit extracted game assets to the
repository (Assets/_BusSim/Content is excluded by .gitignore).
"""
import argparse
import collections
import io
import json
import re
import sys
import tempfile
import wave
import zipfile
from pathlib import Path

try:
    import UnityPy
except ImportError:
    print("ERROR: UnityPy is not installed. Run:  pip install \"UnityPy>=1.25\"")
    sys.exit(2)

RATE_LIMIT_WARN = 240_000  # objects per input above which we warn


def safe_name(name: str) -> str:
    name = re.sub(r"[^A-Za-z0-9_.\- ]+", "_", (name or "").strip())
    return name[:80] or "unnamed"


# ---------------------------------------------------------------------------
# input discovery
# ---------------------------------------------------------------------------
def iter_zip_inputs(path: Path):
    """Yield (label, apk_zip) for every APK inside a container, or the file
    itself when it is not a zip. Yields (label, None, raw_path) for raw files."""
    if path.suffix.lower() in (".xapk", ".zip", ".apks", ".apk"):
        with zipfile.ZipFile(path) as z:
            for info in z.infolist():
                if info.filename.lower().endswith(".apk"):
                    with zipfile.ZipFile(io.BytesIO(z.read(info))) as inner:
                        yield info.filename, inner
    else:
        yield path.name, None


def pack_entries(apk_zip):
    """Yield asset-pack bundle entry names inside a split APK."""
    if apk_zip is None:
        return []
    return [n for n in apk_zip.namelist() if n.startswith("assets/assetpack/")]


def has_player_data(apk_zip):
    if apk_zip is None:
        return False
    return any(n.startswith("assets/bin/Data/") for n in apk_zip.namelist())


# ---------------------------------------------------------------------------
# extraction
# ---------------------------------------------------------------------------
def write_wav(path: Path, frequency, channels, samples):
    import numpy as np
    arr = np.asarray(samples)
    if arr.ndim == 1:
        arr = arr.reshape(-1, 1)
    if arr.dtype.kind == "f":
        arr = np.clip(arr, -1.0, 1.0)
        arr = (arr * 32767.0).astype("<i2")
    elif arr.dtype != "<i2":
        arr = arr.astype("<i2")
    if channels and arr.shape[1] != channels:
        channels = arr.shape[1]
    with wave.open(str(path), "wb") as w:
        w.setnchannels(channels or 1)
        w.setsampwidth(2)
        w.setframerate(frequency or 22050)
        w.writeframes(arr.tobytes())


def dump_bundle(label, data, out_root, args, manifest, summary):
    """Extract assets from one UnityFS bundle / serialized file (bytes)."""
    env = UnityPy.load(data)
    counters = collections.Counter()
    exported = 0
    out_dir = out_root / safe_name(label)
    objects_lines = []

    types = set(t.strip() for t in args.types.split(","))

    for obj in env.objects:
        t = obj.type.name if hasattr(obj.type, "name") else str(obj.type)
        counters[t] += 1

        if args.limit and exported >= args.limit:
            continue
        if args.inventory:
            continue

        try:
            d = obj.read()
        except Exception as e:  # noqa: BLE001
            manifest["failures"].append({"label": label, "type": t,
                                         "error": f"read: {type(e).__name__}: {e}"})
            continue
        name = getattr(d, "m_Name", None) or getattr(d, "name", "") or ""
        pid = getattr(obj, "path_id", "")
        base = safe_name(name)
        if pid != "":
            base = f"{base}_{pid}"

        try:
            if t == "Texture2D" and "tex" in types:
                img = d.image
                if img is not None:
                    p = out_dir / "textures" / f"{base}.png"
                    p.parent.mkdir(parents=True, exist_ok=True)
                    img.save(p)
                    manifest["files"].append({"label": label, "type": t,
                                              "name": name, "out": str(p)})
                    exported += 1

            elif t == "AudioClip" and "audio" in types:
                samples = getattr(d, "samples", None) or {}
                freq = getattr(d, "m_Frequency", 0) or 22050
                ch = getattr(d, "m_Channels", 0) or 1
                for nm, payload in samples.items():
                    p = out_dir / "audio" / f"{safe_name(nm)}_{pid}.wav"
                    p.parent.mkdir(parents=True, exist_ok=True)
                    if isinstance(payload, tuple):
                        f2, arr = payload
                        write_wav(p, f2 or freq, ch, arr)
                    else:
                        write_wav(p, freq, ch, payload)
                    manifest["files"].append({"label": label, "type": "AudioClip",
                                              "name": nm, "out": str(p)})
                    exported += 1

            elif t == "Mesh" and "mesh" in types:
                try:
                    from UnityPy.export import MeshExporter
                    obj_text = MeshExporter.export_mesh(d, "obj")
                    p = out_dir / "meshes" / f"{base}.obj"
                    p.parent.mkdir(parents=True, exist_ok=True)
                    p.write_text(obj_text, encoding="utf-8")
                    manifest["files"].append({"label": label, "type": t,
                                              "name": name, "out": str(p)})
                    exported += 1
                except ImportError:
                    if not manifest.get("mesh_warned"):
                        manifest["mesh_warned"] = True
                        print("NOTE: this UnityPy version cannot export meshes; "
                              "upgrade with:  pip install -U UnityPy")

            elif t == "TextAsset" and "text" in types:
                raw = getattr(d, "m_Script", b"")
                if isinstance(raw, str):
                    raw = raw.encode("utf-8", "surrogateescape")
                p = out_dir / "text" / f"{base}.bin"
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_bytes(raw)
                manifest["files"].append({"label": label, "type": t,
                                          "name": name, "out": str(p)})
                exported += 1

            elif t == "MonoBehaviour" and "mono" in types:
                try:
                    tree = obj.read_typetree()
                    p = out_dir / "monobehaviour" / f"{base}.json"
                    p.parent.mkdir(parents=True, exist_ok=True)
                    p.write_text(json.dumps(tree, indent=1, default=str), encoding="utf-8")
                    manifest["files"].append({"label": label, "type": t,
                                              "name": name, "out": str(p)})
                    exported += 1
                except Exception as e:  # noqa: BLE001
                    manifest["failures"].append({"label": label, "type": t,
                                                "error": f"typetree: {type(e).__name__}"})

            elif t == "GameObject" and "objects" in types:
                if name:
                    objects_lines.append(name)

        except Exception as e:  # noqa: BLE001
            manifest["failures"].append({"label": label, "type": t,
                                         "error": f"{type(e).__name__}: {e}"})

    if objects_lines and not args.inventory:
        p = out_dir / "gameobjects.txt"
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text("\n".join(sorted(set(objects_lines))), encoding="utf-8")
        manifest["files"].append({"label": label, "type": "GameObjectList",
                                  "name": f"{len(set(objects_lines))} names", "out": str(p)})

    total = sum(counters.values())
    summary.append({"label": label, "objects": total,
                    "exported": exported,
                    "types": dict(counters.most_common())})
    print(f"  {label}: {total:,} objects, {exported} exported "
          f"({', '.join(f'{k}={v}' for k, v in list(counters.most_common(4)))} ...)")
    if total > RATE_LIMIT_WARN:
        print(f"  NOTE: {label} is a huge bundle; use --types / --limit / --packs "
              "to keep the output small.")


def dump_player_data(label, apk_zip, tmp_dir, out_root, args, manifest, summary):
    """Process assets/bin/Data of the base_assets APK: extract the data tree
    (needed for .resource resolution) and dump the selected serialized files."""
    prefix = "assets/bin/Data/"
    zout = tmp_dir / "data"
    entries = [n for n in apk_zip.namelist() if n.startswith(prefix)]
    print(f"  extracting {len(entries)} player-data files "
          f"({sum(i.file_size for i in apk_zip.infolist() if i.filename.startswith(prefix)) / 1e6:.0f} MB)...")
    for info in apk_zip.infolist():
        if not info.filename.startswith(prefix):
            continue
        target = zout / Path(info.filename).relative_to("assets")
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(apk_zip.read(info))

    data_dir = zout / "bin" / "Data"
    if args.data_all:
        files = sorted(data_dir.glob("*"))
    else:
        files = []
        for pattern in ("globalgamemanagers*", "level*", "sharedassets*"):
            files += sorted(data_dir.glob(pattern))
    for f in files:
        if f.is_dir() or f.name.endswith(".resource"):
            continue
        dump_bundle(f"{label}/{f.name}", f.read_bytes(), out_root, args, manifest, summary)


# ---------------------------------------------------------------------------
# main
# ---------------------------------------------------------------------------
def main():
    ap = argparse.ArgumentParser(description="BUSSID asset extractor (UnityPy worker)")
    ap.add_argument("--input", action="append", required=True,
                    help="XAPK / APK / bundle file (repeatable)")
    ap.add_argument("--out", default="Assets/_BusSim/Content",
                    help="output root (default: Assets/_BusSim/Content)")
    ap.add_argument("--packs", default="",
                    help="comma list of asset packs to process (default: all)")
    ap.add_argument("--include-data", action="store_true",
                    help="also process base_assets player data (assets/bin/Data)")
    ap.add_argument("--data-all", action="store_true",
                    help="with --include-data: process every serialized file "
                         "(thousands of hash-named files - slow, huge)")
    ap.add_argument("--types", default="tex,mesh,audio,text,mono,objects",
                    help="asset types to export: tex,mesh,audio,text,mono,objects")
    ap.add_argument("--limit", type=int, default=0,
                    help="max assets exported per input (0 = no limit)")
    ap.add_argument("--inventory", action="store_true",
                    help="only count objects per type, extract nothing")
    ap.add_argument("--list-packs", action="store_true",
                    help="only list the APKs / asset packs found in the inputs")
    args = ap.parse_args()

    out_root = Path(args.out).expanduser().resolve()
    if not args.inventory and not args.list_packs:
        out_root.mkdir(parents=True, exist_ok=True)

    wanted = {p.strip() for p in args.packs.split(",") if p.strip()}
    manifest = {"files": [], "failures": []}
    summary = []
    tmpdirs = []

    for raw in args.input:
        src = Path(raw).expanduser().resolve()
        if not src.exists():
            print(f"ERROR: input not found: {src}")
            sys.exit(2)

        if src.suffix.lower() not in (".xapk", ".zip", ".apks", ".apk"):
            if args.list_packs:
                print(f"{src.name}: raw asset file (not a zip)")
                continue
            print(f"[{src.name}] raw asset file")
            dump_bundle(src.name, src.read_bytes(), out_root, args, manifest, summary)
            continue

        with zipfile.ZipFile(src) as z:
            apk_members = [i for i in z.infolist()
                           if i.filename.lower().endswith(".apk")]
            if not apk_members:
                print(f"ERROR: {src.name} contains no APK members")
                sys.exit(2)

            for info in apk_members:
                apk_name = Path(info.filename).name
                with zipfile.ZipFile(io.BytesIO(z.read(info))) as apk:
                    packs = pack_entries(apk)
                    data = has_player_data(apk)

                    if args.list_packs:
                        role = []
                        if packs:
                            role.append("asset packs: " +
                                        ", ".join(p.rsplit("/", 1)[-1] for p in packs))
                        if data:
                            role.append("player data (assets/bin/Data)")
                        print(f"{apk_name} ({info.file_size / 1e6:.1f} MB): "
                              + ("; ".join(role) or "no game assets"))
                        continue

                    if packs:
                        for entry in packs:
                            pack = entry.rsplit("/", 1)[-1]
                            if wanted and pack not in wanted:
                                continue
                            print(f"[{apk_name} / {pack}]")
                            dump_bundle(f"{pack}", apk.read(entry), out_root,
                                        args, manifest, summary)
                    elif data and (args.include_data or args.data_all):
                        print(f"[{apk_name} / player data]")
                        tmp = tempfile.mkdtemp(prefix="bussid_data_")
                        tmpdirs.append(Path(tmp))
                        dump_player_data(apk_name, apk, Path(tmp), out_root,
                                         args, manifest, summary)

    if args.list_packs:
        return

    if args.inventory:
        p = out_root / "inventory.json"
        out_root.mkdir(parents=True, exist_ok=True)
        p.write_text(json.dumps(summary, indent=1), encoding="utf-8")
        print(f"\nInventory written to {p}")
        return

    p = out_root / "manifest.json"
    p.write_text(json.dumps({"summary": summary,
                             "files": manifest["files"],
                             "failures": manifest["failures"]}, indent=1),
                 encoding="utf-8")
    total = len(manifest["files"])
    fails = len(manifest["failures"])
    print(f"\nDone: {total} files exported to {out_root} "
          f"({fails} non-fatal failures, see manifest.json)")
    print("Reminder: extracted game assets are for personal use only and are")
    print("excluded from the repository by .gitignore - never commit them.")


if __name__ == "__main__":
    main()
