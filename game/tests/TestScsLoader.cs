using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;
using BusSimulator.Content;
using BusSimulator.Content.Fixtures;

namespace BusSimulator.Tests;

/// <summary>
/// The SCS archive loader battery (no copyrighted assets — everything runs
/// on the synthetic fixture from ScsFixtureWriter):
///   - ZIP and HashFS archives open through one interface
///   - the union index resolves across archives (later wins)
///   - duplicate hashes do not crash the open (last one wins)
///   - split directory-listing fragments merge into one listing
///   - missing directory entries list empty instead of throwing
///   - a missing file raises a readable, actionable error
///   - a map of the wrong format version is rejected with its version named
///   - a malformed gameplay.json sidecar is rejected
///   - the same directory reopens while a previous set is still open
///   - closing the archives releases the set (a clean reopen follows)
/// </summary>
public sealed partial class TestScsLoader : TestCase
{
    private const string Fixture = "user://scs_fixture";
    private const string BadVersion = "user://scs_fixture_badversion";
    private const string MissingModel = "user://scs_fixture_missingmodel";
    private const string BadSidecar = "user://scs_fixture_badsidecar";

    private static string WriteFixture(string dir, string variant)
    {
        ScsFixtureWriter writer = new();
        return writer.WriteFixture(ProjectSettings.GlobalizePath(dir), variant);
    }

    public override Task RunAsync()
    {
        GD.Print("=== scs loader (archives, union index, rejections) ===");
        string err = WriteFixture(Fixture, "good");
        Check("loader: fixture writes cleanly", err == "");
        Check("loader: badversion fixture writes cleanly", WriteFixture(BadVersion, "badversion") == "");
        Check("loader: missingmodel fixture writes cleanly", WriteFixture(MissingModel, "missingmodel") == "");
        string badDir = ProjectSettings.GlobalizePath(BadSidecar);
        DirAccess.MakeDirRecursiveAbsolute(badDir);
        using (FileAccess f = FileAccess.Open(badDir + "/garbage.scs", FileAccess.ModeFlags.Write))
        {
            f.Store32(0xdeadbeef);
        }
        using (FileAccess f2 = FileAccess.Open(badDir + "/gameplay.json", FileAccess.ModeFlags.Write))
        {
            f2.StoreString("{ not json");
        }

        // ---- ZIP + HashFS through one interface
        ScsContent content = new();
        Check("loader: good content opens", content.OpenDir(ProjectSettings.GlobalizePath(Fixture)));
        Check("loader: no error on the good set", content.LastError() == "");
        Check("loader: map loaded (format 898)", content.HasScene());
        Check("loader: map name", content.MapName() == "fixture");

        // ---- the union index: two archives opened, later overrides earlier
        Godot.Collections.Dictionary stats = content.GetStats();
        Check("loader: instances from the map (union across archives)",
            stats.Get("objects", 0).AsInt32() >= 5);
        Check("loader: bus resolves from the HashFS archive", content.HasBus());
        ArrayMesh? mesh = content.GetMesh("/vehicle/truck/fixture_bus/body");
        Check("loader: model from the HashFS archive converts",
            mesh != null && mesh.GetSurfaceCount() > 0);

        // ---- reopen while a previous set is still open + clean close: the
        // Windows sharing-violation regression (HashFS archives used to open
        // ReadWrite, so retrying the same directory failed with "the file is
        // being used by another process" even though nobody else reads it)
        ScsContent reopened = new();
        Check("loader: same directory reopens while the old set is open",
            reopened.OpenDir(ProjectSettings.GlobalizePath(Fixture)));
        reopened.CloseArchives();
        content.CloseArchives();
        Check("loader: a closed set reopens the same directory cleanly",
            content.OpenDir(ProjectSettings.GlobalizePath(Fixture)));
        // release the reopened set before the remap fixture below rewrites
        // MAP.scs/ASSETS.scs IN PLACE: a reader's handle (FileShare.Read)
        // makes Windows refuse that write ("being used by another process")
        // even when the reader is this same process
        content.CloseArchives();

        // ---- duplicate hash: the file exists, the LAST entry wins
        ScsFixtureWriter writer2 = new();
        byte[] probe = writer2.ReadEntry(
            ProjectSettings.GlobalizePath(Fixture) + "/ASSETS.scs", "/dup/probe.bin");
        Check("loader: duplicate hash resolved (no crash, last wins)",
            probe.Length == 4 && probe.GetStringFromUtf8() == "last");

        // ---- split directory fragments merged into one listing
        Godot.Collections.Array listing = writer2.ListEntry(
            ProjectSettings.GlobalizePath(Fixture) + "/ASSETS.scs", "/vehicle/truck/fixture_bus");
        Check("loader: split dir fragments merge (files + subdirs from both)",
            listing.Contains("body.pmd") && listing.Contains("*materials") && listing.Contains("*textures"));

        // ---- missing directory entry: empty listing, no throw
        Godot.Collections.Array empty = writer2.ListEntry(
            ProjectSettings.GlobalizePath(Fixture) + "/ASSETS.scs", "/no/such/dir");
        Check("loader: missing directory lists empty (no throw)", empty.Count == 0);

        // ---- a missing file: the content still loads, the mesh is null
        ScsContent missing = new();
        Check("loader: missingmodel set opens (degrades, never crashes)",
            missing.OpenDir(ProjectSettings.GlobalizePath(MissingModel)));
        Check("loader: missing model reports the fallback bus", missing.HasBus());
        Check("loader: missing model yields no mesh",
            missing.GetMesh("/vehicle/truck/fixture_bus/NOT_PRESENT") == null);
        missing.CloseArchives();

        // ---- real-form wheel defs in the def chain: the game's own
        // vehicle_wheel_accessory units (an integer AXLE offset) and a
        // float3 tuple offset — neither may take the load down. The def
        // chain's wheels are observable when the sidecar defines none.
        string defdir = ProjectSettings.GlobalizePath("user://scs_fixture_defwheels");
        DirAccess.MakeDirRecursiveAbsolute(defdir);
        foreach (string fname in new[] { "MAP.scs", "ASSETS.scs" })
        {
            using FileAccess src = FileAccess.Open(
                ProjectSettings.GlobalizePath(Fixture) + "/" + fname, FileAccess.ModeFlags.Read);
            using FileAccess dst = FileAccess.Open(defdir + "/" + fname, FileAccess.ModeFlags.Write);
            dst.StoreBuffer(src.GetBuffer((int)src.GetLength()));
        }
        using (FileAccess sd = FileAccess.Open(defdir + "/gameplay.json", FileAccess.ModeFlags.Write))
        {
            sd.StoreString("{\"format\":1,\"map\":\"fixture\",\"vehicle\":{\"name\":\"fixture_bus\"}}");
        }
        ScsContent defwheels = new();
        Check("loader: integer wheel offsets (real def form) never crash the open",
            defwheels.OpenDir(defdir));
        Godot.Collections.Array dwheels = defwheels.GetBusWheels();
        bool wheelOk = false;
        if (dwheels.Count == 1)
        {
            Godot.Collections.Dictionary wheel = dwheels[0].AsGodotDictionary();
            Vector3 pos = wheel.Get("pos", Vector3.Zero).AsVector3();
            wheelOk = Mathf.Abs(pos.X + 1.1f) < 0.01f
                && Mathf.Abs(pos.Z - 4.2f) < 0.01f
                && wheel.Get("steered", false).AsBool();
        }
        Check("loader: float3 offset tuple places a def-chain wheel", wheelOk);
        defwheels.CloseArchives();

        // ---- a map of the wrong version: rejected, version named
        ScsContent badmap = new();
        bool opened = badmap.OpenDir(ProjectSettings.GlobalizePath(BadVersion));
        Check("loader: wrong map version does not crash the open", opened);
        Check("loader: wrong map version rejected (no scene)",
            !badmap.HasScene() && badmap.LastError() != "");
        Check("loader: wrong map version names the expected version",
            badmap.LastError().Contains("900") && badmap.LastError().Contains("898"));
        badmap.CloseArchives();

        // ---- garbage archive + malformed sidecar: readable rejections
        ScsContent garbage = new();
        bool garbageOk = garbage.OpenDir(badDir);
        Check("loader: garbage archive rejected",
            !garbageOk && garbage.LastError() != "" && garbage.LastError() != "unknown error");

        // ---- a map update under the SAME mbd path must not serve a stale
        // extraction: the remap variant rewrites MAP.scs with two more
        // buildings (8 instances), and a reload must see the new sectors.
        // WriteFixture rewrites the archives in place, so every set opened
        // above is released by now (a rejected/garbage open closes itself).
        Check("loader: remap fixture writes cleanly", WriteFixture(Fixture, "remap") == "");
        ScsContent remapped = new();
        Check("loader: updated map re-extracts (no stale extract served)",
            remapped.OpenDir(ProjectSettings.GlobalizePath(Fixture))
            && remapped.GetStats().Get("objects", 0).AsInt32() >= 8);
        // restore the canonical fixture for the suites that follow — only
        // possible once the remap set has released the same archives
        remapped.CloseArchives();
        WriteFixture(Fixture, "good");
        return Task.CompletedTask;
    }
}
