using System.Linq;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Autoloads;

namespace BusSimulator.Tests;

/// <summary>
/// Updater service: manifest parsing/validation, version comparison, the
/// snooze file, checksum verification and the binary swap - everything that
/// runs without a network. The Windows swap branch (park as .old) is
/// exercised on Windows runs; this suite covers the POSIX branch everywhere
/// else. The launch check itself must stay OFF under headless (the CI gate
/// runs offline-deterministic) - that is asserted here too.
/// </summary>
public sealed partial class TestUpdater : TestCase
{
    private const string Payload = "bus simulator update payload";

    /// <summary>sha256(PAYLOAD), cross-checked with `printf ... | sha256sum`.</summary>
    private const string PayloadSha = "79b23d3fe6c0322f12d2e345692f0fd047b58038345ab97e3478e38f2fc45beb";

    public override Task RunAsync()
    {
        GD.Print("=== updater (manifest, versions, snooze, swap) ===");

        // --- version comparison -----------------------------------------------
        Check("update: newer version detected", Updater.IsNewer("0.8.0", "0.7.2"));
        Check("update: same version is not newer", !Updater.IsNewer("0.7.2", "0.7.2"));
        Check("update: older version is not newer", !Updater.IsNewer("0.7.0", "0.7.2"));
        Check("update: numeric compare, not lexicographic", Updater.IsNewer("0.10.0", "0.9.9"));
        Check("update: major bump detected", Updater.IsNewer("1.0.0", "0.9.9"));
        Check("update: shorter version zero-padded", Updater.IsNewer("0.8", "0.7.9"));
        Check("update: v-prefixed tags compare", Updater.IsNewer("v0.8.0", "0.7.2"));
        Check("update: prerelease of a newer version is newer", Updater.IsNewer("0.8.0-beta.1", "0.7.2"));
        Check("update: prerelease of the same version is not newer", !Updater.IsNewer("0.7.2-beta.1", "0.7.2"));
        Check("update: release beats its own prerelease", Updater.IsNewer("0.7.2", "0.7.2-rc.1"));
        Check("update: garbage is never newer", !Updater.IsNewer("soon", "0.7.2"));

        // --- manifest parsing + validation ------------------------------------
        Updater.UpdateInfo? info = Updater.ParseManifest(Manifest(new Godot.Collections.Dictionary
        {
            ["url"] = "https://example.com/new",
            ["sha256"] = Repeat("cd", 32),
            ["size"] = 300,
        }));
        Check("update: manifest parses", info != null);
        Check("update: version read", info?.Version == "0.8.0");
        Check("update: this platform's asset picked", info?.Url == "https://example.com/new");
        Check("update: size coerced from the json float", info?.Size == 300);
        Check("update: checksum carried", info?.Sha256 == Repeat("cd", 32));
        Check("update: notes url carried", info?.NotesUrl == "https://example.com/notes");
        Check("update: snooze hours carried", info?.DelayHours == 24);

        Check("update: garbage json rejected", Updater.ParseManifest("{not json") == null);
        Check("update: json array rejected", Updater.ParseManifest("[]") == null);
        Check("update: missing version rejected", Updater.ParseManifest("{\"platforms\": {}}") == null);
        Check("update: missing this platform rejected", Updater.ParseManifest(ManifestMissingSelf()) == null);
        Check("update: short checksum rejected", Updater.ParseManifest(
            Manifest(new Godot.Collections.Dictionary { ["url"] = "u", ["sha256"] = "abcd", ["size"] = 5 })) == null);
        Check("update: non-hex checksum rejected", Updater.ParseManifest(
            Manifest(new Godot.Collections.Dictionary { ["url"] = "u", ["sha256"] = Repeat("zz", 32), ["size"] = 5 })) == null);
        Check("update: zero size rejected", Updater.ParseManifest(
            Manifest(new Godot.Collections.Dictionary { ["url"] = "u", ["sha256"] = Repeat("ab", 32), ["size"] = 0 })) == null);
        Check("update: empty url rejected", Updater.ParseManifest(
            Manifest(new Godot.Collections.Dictionary { ["url"] = "", ["sha256"] = Repeat("ab", 32), ["size"] = 5 })) == null);

        // --- the snooze file ---------------------------------------------------
        ClearSnooze();
        Check("update: no snooze by default", !Updater.Instance.IsDelayed());
        Write(Updater.DelayPath, ((long)Time.GetUnixTimeFromSystem() + 3600).ToString());
        Check("update: future timestamp snoozes", Updater.Instance.IsDelayed());
        Write(Updater.DelayPath, ((long)Time.GetUnixTimeFromSystem() - 10).ToString());
        Check("update: past timestamp does not snooze", !Updater.Instance.IsDelayed());
        Write(Updater.DelayPath, "not a timestamp");
        Check("update: garbage timestamp does not snooze", !Updater.Instance.IsDelayed());
        Updater.Instance.DelayUpdate(24);
        Check("update: delay_update writes the future",
            Updater.Instance.IsDelayed()
            && Updater.Instance.DelayUntil() > (long)Time.GetUnixTimeFromSystem() + 23 * 3600);
        ClearSnooze();

        // --- checksum verification ---------------------------------------------
        string staged = "user://test_updater_payload.bin";
        Write(staged, Payload);
        Check("update: checksum verifies", Updater.VerifySha256(staged, PayloadSha));
        Check("update: checksum is case-insensitive", Updater.VerifySha256(staged, PayloadSha.ToUpperInvariant()));
        Check("update: wrong checksum rejected", !Updater.VerifySha256(staged, Repeat("00", 32)));
        Check("update: missing file rejected", !Updater.VerifySha256("user://test_updater_missing.bin", PayloadSha));
        ClearFile("test_updater_payload.bin");

        // --- the binary swap (real files; the staged download stands in) --------
        string fakeTarget = "user://test_updater_game.bin";
        string fakeStaged = "user://test_updater_new.bin";
        Write(fakeTarget, "OLD GAME");
        Write(fakeStaged, "NEW GAME");
        string reason = Updater.Instance.ApplyBinary(
            ProjectSettings.GlobalizePath(fakeTarget),
            ProjectSettings.GlobalizePath(fakeStaged));
        Check("update: binary swap applies", reason == "");
        string swapped = "";
        using (FileAccess? rf = FileAccess.Open(fakeTarget, FileAccess.ModeFlags.Read))
        {
            if (rf != null)
                swapped = rf.GetAsText();
        }
        Check("update: swapped file has the new content", swapped == "NEW GAME");
        if (OS.HasFeature("windows"))
            Check("update: previous binary parked as .old", FileAccess.FileExists(fakeTarget + ".old"));
        string bad = Updater.Instance.ApplyBinary(
            ProjectSettings.GlobalizePath(fakeTarget),
            ProjectSettings.GlobalizePath("user://test_updater_missing.bin"));
        Check("update: a broken swap reports a reason", bad != "");
        ClearFile("test_updater_game.bin");
        ClearFile("test_updater_game.bin.old");
        ClearFile("test_updater_new.bin");

        // --- the launch-check gate ----------------------------------------------
        // headless (this suite) must never start a network check - the CI gate
        // stays offline-deterministic
        Check("update: no self-update check under headless", !Updater.Instance.CheckAllowed());
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // fixtures
    // ---------------------------------------------------------------------------

    /// <summary>
    /// A full manifest for both platforms with THIS platform's entry overridden
    /// by `entry` (bad values exercise the validation paths).
    /// </summary>
    private static string Manifest(Godot.Collections.Dictionary entry)
    {
        Godot.Collections.Dictionary platforms = new()
        {
            ["windows"] = new Godot.Collections.Dictionary
            {
                ["url"] = "https://example.com/win.exe",
                ["sha256"] = Repeat("ab", 32),
                ["size"] = 100,
            },
            ["linux"] = new Godot.Collections.Dictionary
            {
                ["url"] = "https://example.com/lin",
                ["sha256"] = Repeat("ab", 32),
                ["size"] = 200,
            },
        };
        string key = OS.HasFeature("windows") ? "windows" : "linux";
        platforms[key] = entry;
        return Json.Stringify(new Godot.Collections.Dictionary
        {
            ["version"] = "0.8.0",
            ["notes_url"] = "https://example.com/notes",
            ["delay_hours"] = 24,
            ["platforms"] = platforms,
        });
    }

    /// <summary>A manifest that only ships the OTHER platform - nothing for this one.</summary>
    private static string ManifestMissingSelf()
    {
        string other = OS.HasFeature("windows") ? "linux" : "windows";
        return Json.Stringify(new Godot.Collections.Dictionary
        {
            ["version"] = "0.8.0",
            ["platforms"] = new Godot.Collections.Dictionary
            {
                [other] = new Godot.Collections.Dictionary
                {
                    ["url"] = "https://example.com/x",
                    ["sha256"] = Repeat("ab", 32),
                    ["size"] = 9,
                },
            },
        });
    }

    private static string Repeat(string s, int n)
    {
        return string.Concat(Enumerable.Repeat(s, n));
    }

    private static void Write(string path, string text)
    {
        using FileAccess f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        f.StoreString(text);
    }

    private static void ClearFile(string name)
    {
        using DirAccess? d = DirAccess.Open("user://");
        if (d != null && d.FileExists(name))
            d.Remove(name);
    }

    private static void ClearSnooze()
    {
        ClearFile(Updater.DelayPath.GetFile());
    }
}
