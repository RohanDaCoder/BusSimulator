# Vendored TruckLib

Upstream: https://github.com/sk-zk/TruckLib
Pinned commit: `cec604956d8df53be9fcdc7351b7fcdf76ac25ff`
("Fix ActionBase serializing strings incorrectly", 2024-01-16) — the last
commit of the map-format-**898** era (ETS2/ATS **1.47–1.48**), before the
library moved on to format 900+. This project targets BSN content built for
ETS2 1.48, so the reader is pinned to the last commit whose item layouts
match map format 898.

License: **GPL-2.0** (`LICENSE`, unchanged). TruckLib is kept as vendored
source (not a submodule) so `dotnet restore`/`dotnet build` work from a
plain clone without extra flags. The GPL-2.0 obligation for this repository
is recorded in `docs/CONTENT.md` and in the PR description: the BusSimulator
game code that links TruckLib must be distributed under GPL-2.0-compatible
terms, and the TruckLib source (including this folder) must accompany any
binary distribution.

## What was vendored

- `TruckLib/` — the main library (ScsMap map reader/writer, Model PMD/PMG/PMC
  reader/writer, Sii parser, Tobj parser).
- `TruckLib.HashFs/` — the HashFS (.scs) archive reader.
- `LICENSE` — the upstream GPL-2.0 license text.

Upstream folders NOT vendored: `Samples/`, `TruckLibTests/`, `docfx/`.

## Local adjustments (all marked in the files they touch)

1. `TruckLib/TruckLib.csproj`, `TruckLib.HashFs/TruckLib.HashFs.csproj`:
   retargeted `net6.0` -> `net8.0` (the Godot 4.7.2 .NET project targets
   net8.0); dropped the `Microsoft.CodeAnalysis.Common` and
   `System.Numerics.Vectors` package references (unused by any source file);
   removed the `..\.editorconfig` link that does not exist in this tree.
2. `TruckLib.HashFs/HashFsReader.cs` — two robustness patches for real-world
   mod archives, marked `// BSN patch:`:
   - duplicate hashes in the entry table no longer crash the open (the
     upstream `Dictionary.Add` throws); directory-listing fragments with the
     same hash are MERGED into one listing, and for a duplicated FILE entry
     the last occurrence wins;
   - a missing directory entry no longer throws from `GetDirectoryListing`
     (many mod archives ship bare file entries without directory listings;
     an empty listing is returned instead).

3. `TruckLib/Model/Model.cs`, `TruckLib/Model/Tobj.cs` — added a
   stream-based `Model.Open(Stream, Stream, string)` and
   `Tobj.Open(Stream)` overload (marked `// BSN patch:`): the game's models
   and texture objects live inside .scs archives and must be readable
   without temporary files on disk.

4. `TruckLib/Model/Model.cs` (WritePmd) — upstream wrote `Parts.Count` into
   the header's attribs-count field while the sections below contain
   `Variants[0].Attributes` entries; the desynchronizing count corrupted
   every following section (material paths truncated on write/read
   round-trip). The patch writes the actual attribute count.

5. `TruckLib/Model/Tobj.cs` — a newly constructed Tobj now serializes with
   the supported version (upstream left the field at 0, so files written by
   the library itself failed to load).

6. `TruckLib.HashFs/HashFsReader.cs` (Open) — the archive stream is opened
   `FileAccess.Read` + `FileShare.Read` instead of the plain
   `FileStream(path, FileMode.Open)` constructor, which requests ReadWrite
   access: any second open of the same archive (a reload while the previous
   set is still open, ETS2 itself, an antivirus scan) then failed on
   Windows with a sharing violation ("being used by another process",
   even though nobody else was using the file). Marked `// BSN patch:`.

7. `TruckLib/ScsMap/Map.cs` (ReadSectors) — a sector whose items include a
   type this snapshot has no serializer for (real BSN mod content carries
   e.g. item type 0xA3000001) no longer aborts the whole `Map.Open` with
   `NotImplementedException`: that one sector is dropped (recorded in the
   new `Map.DroppedSectors` list for the game to report) and the rest of
   the map loads. Map items have no length prefix, so the reader cannot
   resync mid-file — the sector is the smallest safe drop unit. Dangling
   UID (`KeyNotFoundException`), corrupt (`FormatException`/
   `InvalidDataException`) and truncated (`IOException`) sectors get the
   same treatment. Marked `// BSN patch:`.

No other source file was modified.
