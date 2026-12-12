#!/usr/bin/env python3
"""Assert an exported Godot .NET executable embeds the .NET publish output.

Godot's .NET exporter is easy to misconfigure in a way that still produces a
file but no runnable game: without ``game/BusSimulator.sln`` (generated, not
committed) or with ``dotnet/embed_build_outputs`` disabled, the exporter
writes the publish output to a ``data_<project>_<platform>_<arch>/`` folder
next to the executable. Copy only the executable and the game dies with
``0xC0000005`` when the first C# script loads - that was the v0.8.0 release.

The template binary itself contains the string ``.dotnet-publish-manifest``,
so grepping the executable proves nothing. This script opens the embedded
PCK, reads its directory and requires the actual publish files
(``BusSimulator.dll`` plus the CLR) to be present.

Run after the export step:

    python3 tools/check_export.py game/builds/BusSimulator-Windows-x86_64.exe \
        game/builds/BusSimulator-Linux-x86_64
"""

import argparse
import struct
import sys
from pathlib import Path

PACK_HEADER_MAGIC = 0x43504447  # "GDPC"
PACK_FORMAT_V2 = 2
PACK_FORMAT_V3 = 3
PACK_FORMAT_V4 = 4
PACK_DIR_ENCRYPTED = 1 << 0
PUBLISH_ROOT = ".godot/mono/publish/"
CLR_NAMES = {"coreclr.dll", "libcoreclr.so"}


class PackError(Exception):
    """The file does not contain a readable, unencrypted PCK directory."""


def _u32(data: bytes, offset: int) -> int:
    return struct.unpack_from("<I", data, offset)[0]


def _u64(data: bytes, offset: int) -> int:
    return struct.unpack_from("<Q", data, offset)[0]


def find_embedded_pack(data: bytes) -> int:
    """Return the offset of the game PCK appended to the executable."""
    if len(data) < 16:
        raise PackError("file is too small to be a Godot executable")
    magic = _u32(data, len(data) - 4)
    if magic != PACK_HEADER_MAGIC:
        raise PackError("no embedded PCK footer (not a self-contained export?)")
    # Footer: uint64 data_size, uint32 magic. data_size counts the PCK and the
    # footer's first 8 bytes, but not the magic itself.
    data_size = _u64(data, len(data) - 12)
    start = len(data) - data_size - 12
    if start < 0 or _u32(data, start) != PACK_HEADER_MAGIC:
        raise PackError("PCK footer points outside the file")
    return start


def read_directory(data: bytes, start: int) -> tuple[int, dict[str, int]]:
    """Return (format version, {path: uncompressed size}) for a PCK."""
    version = _u32(data, start + 4)
    if version not in (PACK_FORMAT_V2, PACK_FORMAT_V3, PACK_FORMAT_V4):
        raise PackError(f"unsupported PCK format version {version}")

    pos = start + 20  # magic, version, engine major/minor/patch
    pack_flags = _u32(data, pos)
    pos += 4
    pos += 8  # file_base (unused: only directory metadata is inspected)

    if version in (PACK_FORMAT_V3, PACK_FORMAT_V4):
        pos = start + _u64(data, pos)
    else:
        pos += 64  # reserved V2 header words

    if pack_flags & PACK_DIR_ENCRYPTED:
        raise PackError("PCK directory is encrypted; cannot verify contents")

    file_count = _u32(data, pos)
    pos += 4
    entries: dict[str, int] = {}
    for _ in range(file_count):
        path_len = _u32(data, pos)
        pos += 4
        # Godot pads directory paths to a 4-byte boundary; the padding is
        # part of path_len, so trim it before comparing names.
        path = data[pos:pos + path_len].decode("utf-8", "replace")
        pos += path_len
        pos += 8  # offset
        size = _u64(data, pos)
        pos += 8
        pos += 16  # md5
        pos += 4  # flags
        entries[path.rstrip("\x00 ")] = size
    return version, entries


def check_executable(path: Path, assembly: str) -> list[str]:
    problems: list[str] = []
    data = path.read_bytes()
    try:
        start = find_embedded_pack(data)
        version, entries = read_directory(data, start)
    except PackError as exc:
        return [str(exc)]

    publish = {name: size for name, size in entries.items()
               if name.startswith(PUBLISH_ROOT)}
    print(f"{path}: PCK v{version}, {len(entries)} files, "
          f"{len(publish)} embedded .NET publish files")

    if not publish:
        problems.append(
            "the .NET publish output is not embedded - it was exported as a "
            "sidecar data_*/ folder. Check that game/BusSimulator.sln exists "
            "before exporting and that dotnet/embed_build_outputs=true is set "
            "in game/export_presets.cfg")
        return problems

    if not any(name.endswith("/.dotnet-publish-manifest") for name in publish):
        problems.append("missing .dotnet-publish-manifest in the publish output")

    assembly_entries = [name for name in publish
                        if name.endswith(f"/{assembly}.dll")]
    if not assembly_entries:
        problems.append(f"missing {assembly}.dll in the publish output")
    elif not any(publish[name] for name in assembly_entries):
        problems.append(f"{assembly}.dll is empty")

    clr_entries = [name for name in publish
                   if name.rsplit("/", 1)[-1] in CLR_NAMES]
    if not clr_entries:
        problems.append("missing the .NET runtime (coreclr/libcoreclr) in the "
                        "publish output")
    return problems


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("executables", nargs="+", type=Path,
                        help="exported executables to verify")
    parser.add_argument("--assembly", default="BusSimulator",
                        help="expected project assembly name (default: %(default)s)")
    args = parser.parse_args()

    failed = False
    for path in args.executables:
        if not path.is_file():
            print(f"{path}: not found", file=sys.stderr)
            failed = True
            continue
        problems = check_executable(path, args.assembly)
        for problem in problems:
            print(f"{path}: ERROR: {problem}", file=sys.stderr)
        failed = failed or bool(problems)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
