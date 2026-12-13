using System;
using System.Linq;
using System.Collections.Generic;
using Godot;
using BusSimulator.Core;
using BusSimulator.Content;

namespace BusSimulator.Autoloads;

/// <summary>
/// Game service (autoload): top-level state machine, gameplay config,
/// settings persistence, audio bus control, InputMap registration, SCS
/// content loading (directory path + URL download) and CLI args.
///
/// The engine ships no content (reVC model): every map, bus, texture and
/// sound comes from a CONTENT DIRECTORY of .scs archives the player
/// provides (BSN ETS2 1.48 mod files) plus the optional gameplay.json
/// sidecar — see docs/CONTENT.md. The loaded set is a ContentSource (the
/// ScsContent implementation); the builders consume the interface, never
/// the format.
///
/// Multiplayer note (see Net autoload + AGENTS.md): this autoload holds
/// SERVICES only (config, state id, content, settings). Per-run gameplay
/// state lives on the World node, so a future host-authoritative session
/// can own it.
/// </summary>
public sealed partial class Game : Node
{
    public static Game Instance { get; private set; } = null!;

    public enum State { Boot, Menu, Drive, Reload }

    public static readonly string[] StateNames = { "boot", "menu", "drive", "reload" };

    [Signal] public delegate void StateChangedEventHandler(int from, int to);
    [Signal] public delegate void ToastEventHandler(string text);
    [Signal] public delegate void ContentChangedEventHandler();
    [Signal] public delegate void ContentLoadFailedEventHandler(string reason);

    public State CurrentState = State.Boot;

    /// <summary>The loaded content source, or null (the engine ships no content).</summary>
    public ContentSource? Content;

    /// <summary>
    /// Gameplay tunables. Defaults are fallbacks; the sidecar's economy
    /// section overrides them at load time.
    /// </summary>
    public GameplayConfig Cfg = new();

    public string[] Args = Array.Empty<string>();
    public bool AutoStart;
    public string UrlPending = "";

    /// <summary>
    /// A load failure that happened before the UI existed (a --scs= that
    /// fails at boot). main replays it when the UI comes up: a short toast
    /// plus the full reason on the title screen's warning line.
    /// </summary>
    public string BootError = "";
    public string BootErrorFile = "";

    private HttpRequest? _http;

    public Game()
    {
        Args = OS.GetCmdlineUserArgs();
        RegisterInput();
    }

    public override void _EnterTree()
    {
        Instance = this;
        // fatal-exception hook: the earliest point a game service exists
        CrashHandler.Install();
    }

    public override void _Ready()
    {
        GameLog.Verbose = Args.Contains("--debug");
        GameLog.Info($"[boot] Bus Simulator {Version()} on {OS.GetName()}");
        // release builds open a cmd window tailing the live log (verbose);
        // headless and editor runs skip it inside
        GameLog.AttachLiveConsole();
        if (Args.Contains("--debug"))
        {
            Debug.Instance.Enabled = true;
            Debug.Instance.OverlayVisible = true;
            Debug.Instance.Dlog("[debug] verbose logging ON (--debug)");
        }
        AutoStart = Args.Contains("--auto-start");
        string scsArg = ArgValue("--scs=");
        UrlPending = ArgValue("--url=");
        if (UrlPending != "")
            DownloadContent(UrlPending);
        else if (scsArg != "")
            LoadContentPath(scsArg);
        else if (DisplayServer.GetName() != "headless")
        {
            // desktop: the last successfully loaded content directory loads
            // again by itself; a fresh install with nothing remembered falls
            // back to the standard ETS2 mod location (DefaultContentDir is ""
            // when no Documents folder can be resolved, so neither branch
            // loads). Headless runs (tests, CI) skip this so boot never
            // depends on the machine's installed content; --scs= and --url=
            // above still load.
            string last = SettingsGet("game", "last_content", "").AsString();
            if (last != "" && DirAccess.DirExistsAbsolute(last))
                LoadContentPath(last);
            else if (DefaultContentDir != "" && DirAccess.DirExistsAbsolute(DefaultContentDir))
                LoadContentPath(DefaultContentDir);
        }
        ApplyAudioSettings();
        ApplyDisplaySettings();
        SetState(State.Menu);
    }

    public void SetState(State s)
    {
        if (s == CurrentState)
            return;
        Debug.Instance.Dlog($"[flow] state {StateNames[(int)CurrentState]} -> {StateNames[(int)s]}");
        State old = CurrentState;
        CurrentState = s;
        EmitSignal(SignalName.StateChanged, (int)old, (int)s);
    }

    public bool CanDrive()
    {
        return Content != null && Content.CanDrive();
    }

    /// <summary>
    /// Engine version, from project.godot (application/config/version). Keep
    /// it in sync with the release tag - release.yml verifies the match on
    /// every tag.
    /// </summary>
    public string Version()
    {
        return ProjectSettings.GetSetting("application/config/version", "0.0.0").AsString();
    }

    // ---------------------------------------------------------------------------
    // money - plain English formatting; the currency symbol is CONTENT
    // (the sidecar's economy "currency_symbol")
    // ---------------------------------------------------------------------------

    /// <summary>
    /// 10000 -> "10,000"; with a symbol set, "Rp 10,000". The loop lives in
    /// Fmt.Thousands (the one copy); the currency symbol is content.
    /// </summary>
    public string FmtMoney(int v)
    {
        return Fmt.Money(v, Cfg.CurrencySymbol);
    }

    // ---------------------------------------------------------------------------
    // content loading (local directory + URL download)
    // ---------------------------------------------------------------------------

    /// <summary>
    /// The default content folder - the standard ETS2 mod location,
    /// &lt;Documents&gt;/Euro Truck Simulator 2/mod, resolved from the OS Documents
    /// folder so no developer machine path ships in the game. Empty when the
    /// Documents folder cannot be resolved; callers treat empty as "no
    /// default" (the boot auto-load's existence test then simply does not
    /// fire, and the load screen leaves the path field blank). Desktop boot
    /// auto-loads it when no --scs= was passed and nothing was previously
    /// loaded; the load screen prefills it otherwise.
    /// </summary>
    public static readonly string DefaultContentDir = ResolveDefaultContentDir();

    /// <summary>
    /// Resolve the platform Documents folder (USERPROFILE/HOME when the OS
    /// cannot report one) and append the ETS2 mod path. "" when the Documents
    /// folder is unknown or absent.
    /// </summary>
    private static string ResolveDefaultContentDir()
    {
        string documents = OS.GetSystemDir(OS.SystemDir.Documents).Replace('\\', '/');
        if (documents == "" || documents == ".")
        {
            string home = OS.GetEnvironment(OS.GetName() == "Windows" ? "USERPROFILE" : "HOME");
            if (home == "")
                return "";
            documents = home.Replace('\\', '/').PathJoin("Documents");
        }
        if (!DirAccess.DirExistsAbsolute(documents))
            return "";
        return documents.PathJoin("Euro Truck Simulator 2").PathJoin("mod");
    }

    /// <summary>
    /// Load a content directory of .scs archives. Returns true on success. A
    /// malformed set never crashes: the loader rejects it with a
    /// player-readable reason (ScsContent.LastError) and the load screen
    /// stays open for another.
    /// </summary>
    public bool LoadContentPath(string path)
    {
        Debug.Instance.Dlog($"[content] loading {path}");
        ScsContent source = new();
        if (!source.OpenDir(path))
        {
            string reason = source.LastError();
            if (reason == "")
                reason = "unknown error";
            Debug.Instance.Dlog($"[content] failed to load '{path}': {reason}");
            BootError = reason;
            BootErrorFile = path.GetFile();
            EmitSignal(SignalName.ContentLoadFailed,
                $"Cannot load this content — {reason}. Try another directory.");
            EmitSignal(SignalName.Toast, $"Failed to load content: {path.GetFile()}");
            return false;
        }
        BootError = "";
        BootErrorFile = "";
        ApplyContent(source);
        Debug.Instance.Dlog($"[content] loaded '{path.GetFile()}' (map: {source.MapName()}, bus: {source.BusName()})");
        return true;
    }

    /// <summary>
    /// Download a .zip that contains .scs archives (desktop: no CORS
    /// restrictions), unpack it into a content directory and load it.
    /// </summary>
    public void DownloadContent(string url)
    {
        Debug.Instance.Dlog($"[content] downloading {url}");
        _http = new HttpRequest();
        AddChild(_http);
        _http.RequestCompleted += OnDownloadDone;
        Error err = _http.Request(url);
        if (err != Error.Ok)
        {
            string reason = $"Cannot start the download: {err}";
            EmitSignal(SignalName.ContentLoadFailed, reason);
            EmitSignal(SignalName.Toast, reason);
        }
    }

    private void OnDownloadDone(long result, long code, string[] headers, byte[] body)
    {
        if (result != (long)HttpRequest.Result.Success || code < 200 || code >= 300)
        {
            string reason = $"Download failed (result {result}, code {code})";
            EmitSignal(SignalName.ContentLoadFailed, reason);
            EmitSignal(SignalName.Toast, reason);
            return;
        }
        string dir = $"user://downloaded_content_{Time.GetTicksMsec() % 1000000}";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(dir)) != Error.Ok
            || !UnpackScsZip(body, dir))
        {
            EmitSignal(SignalName.ContentLoadFailed, "The download is not a .zip of .scs archives");
            EmitSignal(SignalName.Toast, "The download is not a .zip of .scs archives");
            return;
        }
        LoadContentPath(ProjectSettings.GlobalizePath(dir));
    }

    /// <summary>Unpack a zip's .scs files (top level or one folder deep) into dir.</summary>
    private bool UnpackScsZip(byte[] body, string dir)
    {
        string tmp = ProjectSettings.GlobalizePath($"{dir}/_pack.zip");
        using FileAccess? f = FileAccess.Open(tmp, FileAccess.ModeFlags.Write);
        if (f == null)
            return false;
        f.StoreBuffer(body);
        f.Close();
        using ZipReader reader = new();
        if (reader.Open(tmp) != Error.Ok)
            return false;
        DirAccess? writer = DirAccess.Open(dir);
        int unpacked = 0;
        foreach (string path in reader.GetFiles())
        {
            if (!path.ToLowerInvariant().EndsWith(".scs"))
                continue;
            string target = $"{dir}/{path.GetFile()}";
            using FileAccess? wf = FileAccess.Open(target, FileAccess.ModeFlags.Write);
            if (wf == null)
                continue;
            wf.StoreBuffer(reader.ReadFile(path));
            wf.Close();
            unpacked += 1;
        }
        writer?.Remove("_pack.zip");
        return unpacked > 0;
    }

    private void ApplyContent(ContentSource source)
    {
        // release the replaced set's .scs handles: without this the streams
        // stay open until the GC finalizers run, keeping the files locked
        // against a reload of the same directory
        if (Content is ScsContent old)
            old.CloseArchives();
        Content = source;
        Godot.Collections.Dictionary g = source.GetGameplay();
        if (g.Count != 0)
        {
            Cfg.ApplySidecar(g);
            Debug.Instance.Dlog($"[config] gameplay from sidecar: fare {Cfg.Fare}, crash {Cfg.CrashCost}, start {Cfg.StartMoney}, batch {Cfg.BoardBatch}, fuel {Cfg.FuelRefillCost}");
        }
        SettingsSet("game", "last_content", source.SourcePath());
        RememberRecent(source.SourcePath());
        EmitSignal(SignalName.ContentChanged);
    }

    // ---------------------------------------------------------------------------
    // recent content directories (the Load Content screen lists them for
    // one-click loading)
    // ---------------------------------------------------------------------------

    /// <summary>
    /// The most recent successfully loaded content directories, newest first,
    /// capped at 5. Only directories that still exist are listed.
    /// </summary>
    public List<string> RecentContent()
    {
        List<string> result = new();
        Variant raw = SettingsGet("game", "recent_content", new Godot.Collections.Array());
        if (raw.VariantType == Variant.Type.Array)
        {
            foreach (Variant p in raw.AsGodotArray())
                if (DirAccess.DirExistsAbsolute(p.AsString()))
                    result.Add(p.AsString());
        }
        return result;
    }

    private void RememberRecent(string path)
    {
        if (path == "")
            return;
        List<string> recents = new();
        Variant raw = SettingsGet("game", "recent_content", new Godot.Collections.Array());
        if (raw.VariantType == Variant.Type.Array)
        {
            foreach (Variant p in raw.AsGodotArray())
                if (p.AsString() != path)
                    recents.Add(p.AsString());
        }
        recents.Insert(0, path);
        Godot.Collections.Array stored = new();
        foreach (string r in recents.GetRange(0, Math.Min(5, recents.Count)))
            stored.Add(r);
        SettingsSet("game", "recent_content", stored);
    }

    // ---------------------------------------------------------------------------
    // settings (user://settings.cfg) + the audio/display services they drive
    // ---------------------------------------------------------------------------

    public Variant SettingsGet(string section, string key, Variant fallback)
    {
        ConfigFile cf = new();
        if (cf.Load("user://settings.cfg") != Error.Ok)
            return fallback;
        return cf.GetValue(section, key, fallback);
    }

    private void SettingsSet(string section, string key, Variant value)
    {
        ConfigFile cf = new();
        cf.Load("user://settings.cfg");
        cf.SetValue(section, key, value);
        cf.Save("user://settings.cfg");
    }

    // --- audio (master bus; the M key and the settings screen agree here) ------

    public float Volume()
    {
        return SettingsGet("audio", "volume", 0.8).AsSingle();
    }

    public void SetVolume(float v)
    {
        float linear = Mathf.Clamp(v, 0.0f, 1.0f);
        SettingsSet("audio", "volume", linear);
        AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(linear));
    }

    public bool IsMuted()
    {
        return SettingsGet("audio", "muted", false).AsBool();
    }

    public void SetMuted(bool on)
    {
        SettingsSet("audio", "muted", on);
        AudioServer.SetBusMute(0, on);
    }

    public void ToggleMute()
    {
        SetMuted(!IsMuted());
        Debug.Instance.Dlog($"[audio] mute {(IsMuted() ? "ON" : "OFF")}");
    }

    public void ApplyAudioSettings()
    {
        AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Volume()));
        AudioServer.SetBusMute(0, IsMuted());
    }

    // --- display (window mode; safe no-ops under the headless display server) ---

    public bool IsFullscreen()
    {
        return SettingsGet("display", "fullscreen", false).AsBool();
    }

    public void SetFullscreen(bool on)
    {
        SettingsSet("display", "fullscreen", on);
        DisplayServer.WindowSetMode(
            on ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
    }

    public bool Vsync()
    {
        return SettingsGet("display", "vsync", true).AsBool();
    }

    public void SetVsync(bool on)
    {
        SettingsSet("display", "vsync", on);
        DisplayServer.WindowSetVsyncMode(
            on ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
    }

    public void ApplyDisplaySettings()
    {
        DisplayServer.WindowSetMode(
            IsFullscreen() ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
        DisplayServer.WindowSetVsyncMode(
            Vsync() ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
    }

    /// <summary>
    /// The value of a `--key=value` CLI user argument, "" when absent. The ONE
    /// copy (main, the test runner and the probe all used to carry their own).
    /// </summary>
    public string ArgValue(string prefix)
    {
        foreach (string a in Args)
            if (a.StartsWith(prefix))
                return a.Substring(prefix.Length);
        return "";
    }

    // ---------------------------------------------------------------------------
    // InputMap - registered in code (not project.godot) so the definitions and
    // the headless tests share one source of truth. Physical keycodes only:
    // layout-independent, keyboard-first.
    // ---------------------------------------------------------------------------

    private void RegisterInput()
    {
        Action("drive_forward", new[] { Key.W, Key.Up });
        Action("drive_back", new[] { Key.S, Key.Down });
        Action("steer_left", new[] { Key.A, Key.Left });
        Action("steer_right", new[] { Key.D, Key.Right });
        Action("handbrake", new[] { Key.Space });
        Action("horn", new[] { Key.H });
        Action("mute", new[] { Key.M });
        Action("camera_cycle", new[] { Key.C });
        Action("reset_bus", new[] { Key.R });
        Action("debug_overlay", new[] { Key.F3 });
        Action("debug_log", new[] { Key.F4 });
        Action("debug_collisions", new[] { Key.F5 });
        Action("start_drive", new[] { Key.Enter, Key.KpEnter });
        Action("back_menu", new[] { Key.Escape });
    }

    private static void Action(string name, Key[] keys)
    {
        if (InputMap.HasAction(name))
            return;
        InputMap.AddAction(name);
        foreach (Key code in keys)
        {
            InputEventKey ev = new();
            ev.PhysicalKeycode = code;
            InputMap.ActionAddEvent(name, ev);
        }
    }
}
