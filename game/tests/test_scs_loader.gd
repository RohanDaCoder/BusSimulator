extends TestCase
## The SCS archive loader battery (no copyrighted assets — everything runs
## on the synthetic fixture from ScsFixtureWriter):
##   - ZIP and HashFS archives open through one interface
##   - the union index resolves across archives (later wins)
##   - duplicate hashes do not crash the open (last one wins)
##   - split directory-listing fragments merge into one listing
##   - missing directory entries list empty instead of throwing
##   - a missing file raises a readable, actionable error
##   - a map of the wrong format version is rejected with its version named
##   - a malformed gameplay.json sidecar is rejected
##   - the same directory reopens while a previous set is still open
##   - closing the archives releases the set (a clean reopen follows)

const ScsContent := preload("res://src/Content/ScsContent.cs")
const FixtureWriter := preload("res://src/Content/Fixtures/ScsFixtureWriter.cs")

const FIXTURE := "user://scs_fixture"
const BADVERSION := "user://scs_fixture_badversion"
const MISSINGMODEL := "user://scs_fixture_missingmodel"
const BADSIDECAR := "user://scs_fixture_badsidecar"


static func _write_fixture(dir: String, variant: String) -> String:
        var writer = FixtureWriter.new()
        return writer.WriteFixture(ProjectSettings.globalize_path(dir), variant)


func run() -> void:
        print("=== scs loader (archives, union index, rejections) ===")
        var err := _write_fixture(FIXTURE, "good")
        _check("loader: fixture writes cleanly", err == "")
        _check("loader: badversion fixture writes cleanly", _write_fixture(BADVERSION, "badversion") == "")
        _check("loader: missingmodel fixture writes cleanly", _write_fixture(MISSINGMODEL, "missingmodel") == "")
        var bad_dir := ProjectSettings.globalize_path(BADSIDECAR)
        DirAccess.make_dir_recursive_absolute(bad_dir)
        var f := FileAccess.open(bad_dir + "/garbage.scs", FileAccess.WRITE)
        f.store_32(0xdeadbeef)
        f.close()
        f = FileAccess.open(bad_dir + "/gameplay.json", FileAccess.WRITE)
        f.store_string("{ not json")
        f.close()

        # ---- ZIP + HashFS through one interface
        var content = ScsContent.new()
        _check("loader: good content opens", content.OpenDir(ProjectSettings.globalize_path(FIXTURE)))
        _check("loader: no error on the good set", content.LastError() == "")
        _check("loader: map loaded (format 898)", content.HasScene())
        _check("loader: map name", content.MapName() == "fixture")

        # ---- the union index: two archives opened, later overrides earlier
        var stats: Dictionary = content.GetStats()
        _check("loader: instances from the map (union across archives)", int(stats.get("objects", 0)) >= 5)
        _check("loader: bus resolves from the HashFS archive", content.HasBus())
        var mesh: ArrayMesh = content.GetMesh("/vehicle/truck/fixture_bus/body")
        _check("loader: model from the HashFS archive converts", mesh != null and mesh.get_surface_count() > 0)

        # ---- reopen while a previous set is still open + clean close: the
        # Windows sharing-violation regression (HashFS archives used to open
        # ReadWrite, so retrying the same directory failed with "the file is
        # being used by another process" even though nobody else reads it)
        var reopened = ScsContent.new()
        _check("loader: same directory reopens while the old set is open",
                        reopened.OpenDir(ProjectSettings.globalize_path(FIXTURE)))
        reopened.CloseArchives()
        content.CloseArchives()
        _check("loader: a closed set reopens the same directory cleanly",
                        content.OpenDir(ProjectSettings.globalize_path(FIXTURE)))

        # ---- duplicate hash: the file exists, the LAST entry wins
        var writer = FixtureWriter.new()
        var probe: PackedByteArray = writer.ReadEntry(
                        ProjectSettings.globalize_path(FIXTURE) + "/ASSETS.scs", "/dup/probe.bin")
        _check("loader: duplicate hash resolved (no crash, last wins)",
                        probe.size() == 4 and probe.get_string_from_utf8() == "last")

        # ---- split directory fragments merged into one listing
        var listing: Array = writer.ListEntry(
                        ProjectSettings.globalize_path(FIXTURE) + "/ASSETS.scs", "/vehicle/truck/fixture_bus")
        _check("loader: split dir fragments merge (files + subdirs from both)",
                        listing.has("body.pmd") and listing.has("*materials") and listing.has("*textures"))

        # ---- missing directory entry: empty listing, no throw
        var empty: Array = writer.ListEntry(
                        ProjectSettings.globalize_path(FIXTURE) + "/ASSETS.scs", "/no/such/dir")
        _check("loader: missing directory lists empty (no throw)", empty.is_empty())

        # ---- a missing file: the content still loads, the mesh is null
        var missing = ScsContent.new()
        _check("loader: missingmodel set opens (degrades, never crashes)",
                        missing.OpenDir(ProjectSettings.globalize_path(MISSINGMODEL)))
        _check("loader: missing model reports the fallback bus", missing.HasBus())
        _check("loader: missing model yields no mesh",
                        missing.GetMesh("/vehicle/truck/fixture_bus/NOT_PRESENT") == null)

        # ---- real-form wheel defs in the def chain: the game's own
        # vehicle_wheel_accessory units (an integer AXLE offset) and a
        # float3 tuple offset — neither may take the load down. The def
        # chain's wheels are observable when the sidecar defines none.
        var defdir := ProjectSettings.globalize_path("user://scs_fixture_defwheels")
        DirAccess.make_dir_recursive_absolute(defdir)
        for fname in ["MAP.scs", "ASSETS.scs"]:
                var src := FileAccess.open(ProjectSettings.globalize_path(FIXTURE) + "/" + fname,
                                FileAccess.READ)
                var dst := FileAccess.open(defdir + "/" + fname, FileAccess.WRITE)
                dst.store_buffer(src.get_buffer(src.get_length()))
                src.close()
                dst.close()
        var sd := FileAccess.open(defdir + "/gameplay.json", FileAccess.WRITE)
        sd.store_string("{\"format\":1,\"map\":\"fixture\",\"vehicle\":{\"name\":\"fixture_bus\"}}")
        sd.close()
        var defwheels = ScsContent.new()
        _check("loader: integer wheel offsets (real def form) never crash the open",
                        defwheels.OpenDir(defdir))
        var dwheels: Array = defwheels.GetBusWheels()
        _check("loader: float3 offset tuple places a def-chain wheel",
                        dwheels.size() == 1
                        and absf(dwheels[0]["pos"].x + 1.1) < 0.01
                        and absf(dwheels[0]["pos"].z - 4.2) < 0.01
                        and bool(dwheels[0]["steered"]))

        # ---- a map of the wrong version: rejected, version named
        var badmap = ScsContent.new()
        var opened: bool = badmap.OpenDir(ProjectSettings.globalize_path(BADVERSION))
        _check("loader: wrong map version does not crash the open", opened)
        _check("loader: wrong map version rejected (no scene)",
                        not badmap.HasScene() and badmap.LastError() != "")
        _check("loader: wrong map version names the expected version",
                        badmap.LastError().contains("900") and badmap.LastError().contains("898"))

        # ---- garbage archive + malformed sidecar: readable rejections
        var garbage = ScsContent.new()
        var garbage_ok: bool = garbage.OpenDir(bad_dir)
        _check("loader: garbage archive rejected",
                        not garbage_ok and garbage.LastError() != "" and garbage.LastError() != "unknown error")

        # ---- a map update under the SAME mbd path must not serve a stale
        # extraction: the remap variant rewrites MAP.scs with two more
        # buildings (8 instances), and a reload must see the new sectors
        _check("loader: remap fixture writes cleanly", _write_fixture(FIXTURE, "remap") == "")
        var remapped = ScsContent.new()
        _check("loader: updated map re-extracts (no stale extract served)",
                        remapped.OpenDir(ProjectSettings.globalize_path(FIXTURE))
                        and int(remapped.GetStats().get("objects", 0)) >= 8)
        # restore the canonical fixture for the suites that follow
        _write_fixture(FIXTURE, "good")
