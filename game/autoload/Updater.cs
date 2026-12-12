using System;
using System.Linq;
using System.Collections.Generic;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Autoloads;

/// <summary>
/// Updater service (autoload): the launch-time update check and the
/// verified self-install of a new build.
///
/// Why a static manifest instead of the GitHub API: api.github.com is
/// rate-limited (60 requests/hour anonymous) and blocked on some networks,
/// while `releases/latest/download/bs_update.json` is a plain HTTPS fetch of
/// a static release asset - no auth, no API, no rate limit. release.yml
/// writes that manifest with tools/update_manifest.py (asset URL, SHA-256,
/// size, notes URL, snooze hours), so the game never talks to the API.
///
/// Install model (single-file swap - the export presets embed their .pck
/// and the .NET publish output, so one executable IS the whole game):
///   Windows: the running .exe is RENAMED to &lt;exe&gt;.old (a running exe can
///            be renamed, just not deleted), the staged download is copied
///            to the original name, and the next boot deletes the stale
///            .old. No CLI helper, no elevation prompt.
///   Linux:   the running binary is DELETED (POSIX keeps the inode alive
///            for the running process), the staged download is copied to
///            the same path and chmod 755.
/// Both then restart into the new file: the exe path is captured at boot
/// and the new process spawned directly - NOT via OS.set_restart_on_exit,
/// which on Linux re-reads /proc/self/exe and gets "&lt;path&gt; (deleted)"
/// after the unlink (found by the end-to-end test; see AGENTS.md §4).
///
/// Nothing here may ever crash or block the game: no network, a bad
/// manifest, or an unwritable game directory all degrade to "play the
/// current version" with the reason in the debug log. The delay file
/// (user://bs_update_delay) holds a unix timestamp until which the update
/// board stays hidden ("Remind me later").
///
/// Dev/verification hooks (like --scs=): `--update-url=&lt;manifest url&gt;`
/// overrides the release URL and also lifts the editor/headless guards so
/// the flow can be driven end-to-end against a local server;
/// `--update-auto` installs a found update without waiting for a click.
/// </summary>
public sealed partial class Updater : Node
{
    public static Updater Instance { get; private set; } = null!;

    public const string ManifestUrl =
        "https://github.com/RohanDaCoder/BusSimulator/releases/latest/download/bs_update.json";
    public const string DelayPath = "user://bs_update_delay";
    public const string StagePath = "user://bs_update_staged.bin";

    /// <summary>The release can retune how long "Remind me later" snoozes (hours).</summary>
    public const int DefaultDelayHours = 24;

    /// <summary>Windows: where the previous version's executable is parked during a swap.</summary>
    public const string OldSuffix = ".old";

    /// <summary>rwxr-xr-x (493 in decimal - C# has no 0o numeric literals).</summary>
    private const FileAccess.UnixPermissionFlags ExecBits =
        FileAccess.UnixPermissionFlags.ReadOwner | FileAccess.UnixPermissionFlags.WriteOwner
        | FileAccess.UnixPermissionFlags.ExecuteOwner | FileAccess.UnixPermissionFlags.ReadGroup
        | FileAccess.UnixPermissionFlags.ExecuteGroup | FileAccess.UnixPermissionFlags.ReadOther
        | FileAccess.UnixPermissionFlags.ExecuteOther;

    // Parameterless by design: signal arguments must be Variant-compatible,
    // so the board reads the parsed payload from Updater.Info (the GDScript
    // version passed the same object it had already stored in `info`).
    [Signal] public delegate void UpdateAvailableEventHandler();
    [Signal] public delegate void InstallFailedEventHandler(string reason);

    /// <summary>The update payload in ParseManifest's shape.</summary>
    public sealed class UpdateInfo
    {
        public string Version = "";
        public string Url = "";
        public string Sha256 = "";
        public long Size;
        public string NotesUrl = "";
        public int DelayHours = DefaultDelayHours;
    }

    /// <summary>The available update, null until a check finds one. The update board only opens with this filled.</summary>
    public UpdateInfo? Info;

    /// <summary>Install phase: "" | "download" | "verify" | "apply" (the board polls it).</summary>
    public string Phase = "";

    public bool Installing;

    private string _manifestUrl = "";
    private HttpRequest? _http;

    /// <summary>
    /// The running executable, captured at boot. On Linux GetExecutablePath()
    /// is a LIVE /proc/self/exe read - after the swap it would report
    /// "&lt;path&gt; (deleted)" - so the swap target and the relaunch both use this.
    /// </summary>
    private string _exePath = "";

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _Ready()
    {
        // A download must survive SceneTree.paused - the player can close the
        // board and start driving while the update streams in.
        ProcessMode = ProcessModeEnum.Always;
        _manifestUrl = Game.Instance.ArgValue("--update-url=");
        _exePath = OS.GetExecutablePath();
    }

    // ---------------------------------------------------------------------------
    // the launch check
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Fetch the manifest and, if it names a newer version that is not
    /// snoozed, emit UpdateAvailable (ui opens the board; --update-auto
    /// installs).
    /// </summary>
    public void Check()
    {
        CleanupStaleOld();
        if (!CheckAllowed())
            return;
        string url = _manifestUrl != "" ? _manifestUrl : ManifestUrl;
        Debug.Instance.Dlog($"[update] checking {url}");
        if (!Request(url, OnManifestDone))
            Debug.Instance.Dlog("[update] cannot start the check - playing on");
    }

    /// <summary>
    /// Where self-updates may run at all. The editor binary must never
    /// replace itself, and CI (headless) must stay offline-deterministic;
    /// --update-url is the explicit opt-out for both (local end-to-end
    /// verification).
    /// </summary>
    public bool CheckAllowed()
    {
        if (_manifestUrl != "")
            return true;
        if (OS.HasFeature("editor") || !OS.HasFeature("template"))
            return false;
        if (DisplayServer.GetName() == "headless")
            return false;
        return true;
    }

    private void OnManifestDone(long result, long code, string[] headers, byte[] body)
    {
        FreeHttp();
        if (result != (long)HttpRequest.Result.Success || code != 200)
        {
            Debug.Instance.Dlog($"[update] manifest fetch failed (result {result}, code {code}) - playing on");
            return;
        }
        UpdateInfo? parsed = ParseManifest(body.GetStringFromUtf8());
        if (parsed == null)
        {
            Debug.Instance.Dlog("[update] manifest rejected - playing on");
            return;
        }
        if (!IsNewer(parsed.Version, Game.Instance.Version()))
        {
            Debug.Instance.Dlog($"[update] up to date (v{Game.Instance.Version()})");
            return;
        }
        Info = parsed;
        if (IsDelayed())
        {
            Debug.Instance.Dlog($"[update] v{parsed.Version} available, snoozed until {DelayUntil()}");
            return;
        }
        Debug.Instance.Dlog($"[update] v{parsed.Version} available");
        EmitSignal(SignalName.UpdateAvailable);
        if (Game.Instance.Args.Contains("--update-auto"))
            Install();
    }

    // ---------------------------------------------------------------------------
    // manifest parsing + version comparison (pure - the test suite drives these)
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Validate the manifest and pick this platform's asset. Returns the
    /// update info, or null when anything is off - a malformed manifest must
    /// never install anything. Every field is typeof-guarded: JSON hands
    /// back Variants (and doubles for numbers).
    /// </summary>
    public static UpdateInfo? ParseManifest(string text)
    {
        Variant parsed = Json.ParseString(text);
        if (parsed.VariantType != Variant.Type.Dictionary)
            return null;
        Godot.Collections.Dictionary root = parsed.AsGodotDictionary();
        string version = root.Get("version", "").AsString();
        if (version == "")
            return null;
        Variant platforms = root.Get("platforms", new Godot.Collections.Dictionary());
        if (platforms.VariantType != Variant.Type.Dictionary)
            return null;
        string platformKey = OS.HasFeature("windows") ? "windows" : "linux";
        Variant entry = platforms.AsGodotDictionary().Get(platformKey, new Godot.Collections.Dictionary());
        if (entry.VariantType != Variant.Type.Dictionary)
            return null;
        Godot.Collections.Dictionary e = entry.AsGodotDictionary();
        string url = e.Get("url", "").AsString();
        string sha = e.Get("sha256", "").AsString().ToLowerInvariant();
        if (url == "" || sha.Length != 64 || !sha.IsValidHexNumber())
            return null;
        long size = e.Get("size", 0).AsInt64();
        if (size <= 0)
            return null;
        return new UpdateInfo
        {
            Version = version,
            Url = url,
            Sha256 = sha,
            Size = size,
            NotesUrl = root.Get("notes_url", "").AsString(),
            DelayHours = Mathf.Max(root.Get("delay_hours", DefaultDelayHours).AsInt32(), 1),
        };
    }

    /// <summary>
    /// True when `remote` is a newer version than `current` ("0.8.0" &gt; "0.7.1",
    /// "0.10.0" &gt; "0.9.9", "v"-prefixed tags accepted). A pre-release
    /// ("0.8.0-beta.1") is OLDER than its own release ("0.8.0"); two
    /// pre-releases compare their suffixes as text, which orders the tags this
    /// repo uses (beta.1 &lt; beta.2 &lt; rc.1).
    /// </summary>
    public static bool IsNewer(string remote, string current)
    {
        int[] r = CoreNums(remote);
        if (r.Length == 0)
            return false;
        int[] c = CoreNums(current);
        if (c.Length == 0)
            return true;
        for (int i = 0; i < Math.Max(r.Length, c.Length); i++)
        {
            int rv = i < r.Length ? r[i] : 0;
            int cv = i < c.Length ? c[i] : 0;
            if (rv != cv)
                return rv > cv;
        }
        string rpre = Prerelease(remote);
        string cpre = Prerelease(current);
        if (rpre == "" && cpre == "")
            return false;
        if (cpre == "")
            return false;   // remote is a pre-release of the version we run
        if (rpre == "")
            return true;    // remote is the release of the pre-release we run
        return string.CompareOrdinal(rpre, cpre) > 0;
    }

    /// <summary>"v0.7.1-beta.1" -> [0, 7, 1]; [] when the numeric core is malformed.</summary>
    private static int[] CoreNums(string v)
    {
        string core = v.StripEdges();
        if (core.StartsWith("v") || core.StartsWith("V"))
            core = core.Substring(1);
        int dash = core.Find("-");
        if (dash >= 0)
            core = core.Substring(0, dash);
        List<int> result = new();
        foreach (string part in core.Split("."))
        {
            if (part.Length == 0 || !part.IsValidInt())
                return Array.Empty<int>();
            result.Add(int.Parse(part));
        }
        return result.ToArray();
    }

    /// <summary>"v0.7.1-beta.1" -> "beta.1"; "" when there is no pre-release suffix.</summary>
    private static string Prerelease(string v)
    {
        string core = v.StripEdges();
        int dash = core.Find("-");
        if (dash < 0)
            return "";
        return core.Substring(dash + 1);
    }

    // ---------------------------------------------------------------------------
    // the snooze file (user://bs_update_delay - a bare unix timestamp)
    // ---------------------------------------------------------------------------

    public bool IsDelayed()
    {
        return DelayUntil() > (long)Time.GetUnixTimeFromSystem();
    }

    public long DelayUntil()
    {
        if (!FileAccess.FileExists(DelayPath))
            return 0;
        using FileAccess? f = FileAccess.Open(DelayPath, FileAccess.ModeFlags.Read);
        if (f == null)
            return 0;
        string raw = f.GetAsText().StripEdges();
        f.Close();
        if (!raw.IsValidInt())
            return 0;
        return long.Parse(raw);
    }

    /// <summary>Snooze the update board for `hours` ("Remind me later").</summary>
    public void DelayUpdate(int hours)
    {
        long until = (long)Time.GetUnixTimeFromSystem() + Math.Max(hours, 1) * 3600;
        using FileAccess? f = FileAccess.Open(DelayPath, FileAccess.ModeFlags.Write);
        if (f != null)
        {
            f.StoreString(until.ToString());
            f.Close();
        }
        Debug.Instance.Dlog($"[update] snoozed until {until} ({Math.Max(hours, 1)}h)");
    }

    // ---------------------------------------------------------------------------
    // install: download -> verify -> swap -> restart
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Install the found update (the board's "Update now"). Progress is
    /// polled by the board through Phase / ProgressBytes() / ProgressTotal();
    /// anything wrong emits InstallFailed and the board re-enables itself.
    /// </summary>
    public void Install()
    {
        if (Info == null || Installing)
            return;
        Installing = true;
        Phase = "download";
        Debug.Instance.Dlog($"[update] installing v{Info.Version} from {Info.Url}");
        if (!Request(Info.Url, OnBinaryDone, StagePath))
            Fail("Cannot start the download - check your connection and try again.");
    }

    private void OnBinaryDone(long result, long code, string[] headers, byte[] body)
    {
        FreeHttp();
        if (result != (long)HttpRequest.Result.Success || code != 200)
        {
            Fail($"Download failed (result {result}, code {code}) - try again.");
            return;
        }
        Phase = "verify";
        if (!VerifySha256(StagePath, Info!.Sha256))
        {
            Fail("The downloaded file does not match its checksum - try again.");
            return;
        }
        Phase = "apply";
        string reason = ApplyBinary(_exePath, ProjectSettings.GlobalizePath(StagePath));
        if (reason != "")
        {
            Fail(reason);
            return;
        }
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(StagePath));
        Debug.Instance.Dlog($"[update] v{Info.Version} installed over {_exePath} - restarting");
        Relaunch();
    }

    public long ProgressBytes()
    {
        return _http != null && Phase == "download" ? _http.GetDownloadedBytes() : 0;
    }

    public long ProgressTotal()
    {
        return _http != null && Phase == "download" ? _http.GetBodySize() : 0;
    }

    /// <summary>
    /// SHA-256 of a file (streamed in 1 MiB chunks) as lowercase hex, against
    /// an expected hex digest. The only trust gate between download and swap.
    /// </summary>
    public static bool VerifySha256(string path, string expected)
    {
        using FileAccess? f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f == null)
            return false;
        HashingContext ctx = new();
        ctx.Start(HashingContext.HashType.Sha256);
        const int chunk = 1 << 20;
        while (true)
        {
            byte[] buf = f.GetBuffer(chunk);
            if (buf.Length == 0)
                break;
            ctx.Update(buf);
        }
        f.Close();
        return ctx.Finish().HexEncode() == expected.ToLowerInvariant();
    }

    /// <summary>
    /// Replace the running executable with the staged download. Returns "" on
    /// success, otherwise a player-readable reason (the board shows it).
    /// </summary>
    public string ApplyBinary(string target, string staged)
    {
        if (OS.HasFeature("windows"))
        {
            // a running exe can be RENAMED but not deleted: park it, then
            // write the new file under the original name (next boot cleans up)
            string old = target + OldSuffix;
            if (FileAccess.FileExists(old))
                DirAccess.RemoveAbsolute(old);
            Error err = DirAccess.RenameAbsolute(target, old);
            if (err != Error.Ok)
                return $"Cannot move the running game aside (error {(int)err}) - install the new version from the releases page.";
            err = DirAccess.CopyAbsolute(staged, target);
            if (err != Error.Ok)
            {
                DirAccess.RenameAbsolute(old, target);    // put it back
                return $"Cannot write the new game file (error {(int)err}) - install the new version from the releases page.";
            }
        }
        else
        {
            // POSIX keeps the deleted inode alive for the running process:
            // just unlink and write the new file under the same path
            Error err = DirAccess.RemoveAbsolute(target);
            if (err != Error.Ok)
                return $"Cannot remove the running game file (error {(int)err}) - install the new version from the releases page.";
            err = DirAccess.CopyAbsolute(staged, target);
            if (err != Error.Ok)
                return $"Cannot write the new game file (error {(int)err}) - install the new version from the releases page.";
            FileAccess.SetUnixPermissions(target, ExecBits);
        }
        return "";
    }

    /// <summary>
    /// Windows only: delete the .old binary a previous update left behind. It
    /// legitimately fails while that older instance is still quitting - the
    /// next boot simply tries again.
    /// </summary>
    private void CleanupStaleOld()
    {
        if (!OS.HasFeature("windows"))
            return;
        string old = _exePath + OldSuffix;
        if (FileAccess.FileExists(old))
            DirAccess.RemoveAbsolute(old);
    }

    /// <summary>
    /// Restart the game: spawn the (already replaced) binary at the path
    /// captured at boot, then quit. OS.SetRestartOnExit is unusable here: on
    /// Linux it re-reads /proc/self/exe, which after the swap resolves to
    /// "&lt;path&gt; (deleted)" and the exec fails silently.
    /// </summary>
    public void Relaunch()
    {
        OS.CreateProcess(_exePath, Array.Empty<string>());
        GetTree().Quit();
    }

    // ---------------------------------------------------------------------------
    // HTTP plumbing (one request at a time; the manifest then the binary)
    // ---------------------------------------------------------------------------

    private bool Request(string url, HttpRequest.RequestCompletedEventHandler onDone,
        string downloadTo = "")
    {
        if (_http != null)
            _http.QueueFree();
        _http = new HttpRequest();
        // the manifest is tiny (fail fast); a multi-MB build gets room to
        // finish on slow links (the board shows progress meanwhile)
        _http.Timeout = downloadTo == "" ? 15.0 : 300.0;
        if (downloadTo != "")
            _http.DownloadFile = downloadTo;
        AddChild(_http);
        _http.RequestCompleted += onDone;
        Error err = _http.Request(url);
        if (err != Error.Ok)
        {
            Debug.Instance.Dlog($"[update] cannot start request: {err}");
            FreeHttp();
            return false;
        }
        return true;
    }

    private void FreeHttp()
    {
        if (_http != null)
        {
            _http.QueueFree();
            _http = null;
        }
    }

    private void Fail(string reason)
    {
        Phase = "";
        Installing = false;
        Debug.Instance.Dlog($"[update] install failed: {reason}");
        EmitSignal(SignalName.InstallFailed, reason);
    }
}
