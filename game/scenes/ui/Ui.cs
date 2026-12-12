using System;
using System.Collections.Generic;
using Godot;
using BusSimulator.Autoloads;
using BusSimulator.Scenes;
using BusSimulator.UI.Screens;

namespace BusSimulator.UI;

/// <summary>
/// The UI coordinator: one CanvasLayer that owns the separated screens and
/// the screen flow between them (see scenes/ui/screens/).
///
///   MENU   the title screen; LOAD CONTENT and SETTINGS are overlay boards
///          stacked on top of it (only one overlay at a time).
///   DRIVE  the drive HUD. Esc pauses the world (SceneTree.paused) and raises
///          the pause board; SETTINGS can stack on the pause board too.
///
/// Esc routing lives HERE, once, instead of being spread over the screens:
///   settings open  -> close settings
///   load open      -> close load
///   paused         -> resume
///   driving        -> open the pause menu
/// Every other key stays where it belongs (driving keys in main, button
/// focus navigation on the screens themselves).
///
/// The toast strip and the F3 debug overlay are not screens - they are
/// service readouts and always live (also while paused).
/// </summary>
public sealed partial class Ui : CanvasLayer
{
    public TitleScreen TitleScreen = null!;
    public LoadScreen LoadScreen = null!;
    public SettingsScreen SettingsScreen = null!;
    public PauseMenu PauseMenu = null!;
    public DriveHud DriveHud = null!;
    public UpdateScreen UpdateScreen = null!;

    public Label ToastLabel = null!;
    public Label DebugLabel = null!;

    /// <summary>which overlay board is up ("" | "load" | "settings" | "update")</summary>
    private string _overlay = "";

    /// <summary>where SETTINGS returns to ("title" | "pause")</summary>
    private string _settingsFrom = "title";

    private string _toastText = "";
    private float _toastTime;
    private Tween? _toastTween;

    public override void _Ready()
    {
        Layer = 10;
        // the whole UI keeps running while the world is paused (the pause
        // menu itself must answer); the drive HUD gates its own updates
        ProcessMode = ProcessModeEnum.Always;

        Control root = new();
        root.Name = "Root";
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.MouseFilter = Control.MouseFilterEnum.Pass;
        root.Theme = UiTheme.GetTheme();
        AddChild(root);

        TitleScreen = MountScreen(new TitleScreen(), "TitleScreen", root);
        LoadScreen = MountScreen(new LoadScreen(), "LoadScreen", root);
        SettingsScreen = MountScreen(new SettingsScreen(), "SettingsScreen", root);
        PauseMenu = MountScreen(new PauseMenu(), "PauseMenu", root);
        DriveHud = MountScreen(new DriveHud(), "DriveHud", root);
        UpdateScreen = MountScreen(new UpdateScreen(), "UpdateScreen", root);

        BuildToast(root);
        BuildDebug(root);

        // screen -> coordinator wiring (the screens never reach into each other)
        TitleScreen.DriveRequested += OnDrive;
        TitleScreen.LoadRequested += OpenLoad;
        TitleScreen.SettingsRequested += () => OpenSettings("title");
        TitleScreen.QuitRequested += Quit;
        LoadScreen.Closed += CloseLoad;
        SettingsScreen.Closed += CloseSettings;
        PauseMenu.ResumeRequested += ClosePause;
        PauseMenu.SettingsRequested += () => OpenSettings("pause");
        PauseMenu.MainMenuRequested += ToMainMenu;
        PauseMenu.QuitRequested += Quit;
        UpdateScreen.Closed += CloseUpdate;

        Game.Instance.StateChanged += OnStateChanged;
        Game.Instance.ContentChanged += OnPackChanged;
        // the launch check answers whenever the manifest arrives: open the
        // board on it, and surface a background install failure the player
        // closed the board over as a toast
        Updater.Instance.UpdateAvailable += OnUpdateAvailable;
        Updater.Instance.InstallFailed += OnUpdateFailed;

        RefreshVisibility();
        if (Game.Instance.CurrentState == Game.State.Menu)
            TitleScreen.Opened();
    }

    public override void _ExitTree()
    {
        // The autoloads outlive this node (tests boot and free whole scenes):
        // custom [Signal] subscriptions do not auto-disconnect when the
        // receiver is freed, so take them down explicitly (godot-csharp skill,
        // Pattern 2).
        Game.Instance.StateChanged -= OnStateChanged;
        Game.Instance.ContentChanged -= OnPackChanged;
        Updater.Instance.UpdateAvailable -= OnUpdateAvailable;
        Updater.Instance.InstallFailed -= OnUpdateFailed;
        base._ExitTree();
    }

    public override void _Process(double dt)
    {
        // toast: hold, then fade out and clear
        if (_toastTime > 0.0f)
        {
            _toastTime -= (float)dt;
            if (_toastTime <= 0.0f && _toastTween == null)
            {
                _toastTween = CreateTween();
                _toastTween.TweenProperty(ToastLabel, "modulate:a", 0.0f, 0.4f);
                _toastTween.TweenCallback(Callable.From(() =>
                {
                    _toastText = "";
                    _toastTween = null;
                }));
            }
        }
        ToastLabel.Visible = _toastText != "";
        if (ToastLabel.Text != _toastText)
            ToastLabel.Text = _toastText;
        if (_toastTime > 0.0f)
            ToastLabel.Modulate = ToastLabel.Modulate with { A = 1.0f };
        // F3 debug overlay
        DebugLabel.Visible = Debug.Instance.OverlayVisible;
        if (Debug.Instance.OverlayVisible)
            DebugLabel.Text = DebugText();
    }

    // ---------------------------------------------------------------------------
    // world + screens plumbing
    // ---------------------------------------------------------------------------

    /// <summary>Instantiate + name + mount a screen (the coordinator's six screens all come up the same way).</summary>
    private static T MountScreen<T>(T s, string screenName, Control root) where T : Control
    {
        s.Name = screenName;
        root.AddChild(s);
        return s;
    }

    /// <summary>The live world (null without a pack) - only the drive HUD reads it.</summary>
    public void SetWorld(World? w)
    {
        DriveHud.World = w;
    }

    public bool FontsLoaded()
    {
        return UiTheme.FontsOk();
    }

    // ---------------------------------------------------------------------------
    // overlays (load / settings)
    // ---------------------------------------------------------------------------

    public void OpenLoad()
    {
        _overlay = "load";
        RefreshVisibility();
        LoadScreen.Opened();
    }

    public void CloseLoad()
    {
        if (_overlay == "load")
        {
            _overlay = "";
            RefreshVisibility();
        }
    }

    public void OpenSettings(string from)
    {
        _settingsFrom = from;
        _overlay = "settings";
        RefreshVisibility();
        SettingsScreen.Opened();
    }

    public void CloseSettings()
    {
        if (_overlay == "settings")
        {
            _overlay = "";
            RefreshVisibility();
            if (_settingsFrom == "pause")
                PauseMenu.Opened();
        }
    }

    // ---------------------------------------------------------------------------
    // update (the launch check's board - see the Updater autoload)
    // ---------------------------------------------------------------------------

    public void OpenUpdate(Updater.UpdateInfo info)
    {
        _overlay = "update";
        RefreshVisibility();
        UpdateScreen.Opened(info);
    }

    public void CloseUpdate()
    {
        if (_overlay == "update")
        {
            _overlay = "";
            RefreshVisibility();
        }
    }

    /// <summary>
    /// The launch check found a newer, non-snoozed version. It answers while
    /// the player may already be driving or inside another board - never steal
    /// the screen then; the next launch asks again.
    /// </summary>
    private void OnUpdateAvailable()
    {
        if (_overlay == "" && Game.Instance.CurrentState == Game.State.Menu)
            OpenUpdate(Updater.Instance.Info!);
    }

    /// <summary>
    /// An install that failed with its board already closed (the player chose
    /// to keep playing) still needs to be heard - the board itself shows the
    /// reason whenever it is visible.
    /// </summary>
    private void OnUpdateFailed(string reason)
    {
        if (!UpdateScreen.Visible)
            ShowToast($"Update failed - {reason}");
    }

    // ---------------------------------------------------------------------------
    // pause (DRIVE only - the world freezes via SceneTree.paused)
    // ---------------------------------------------------------------------------

    public void OpenPause()
    {
        if (Game.Instance.CurrentState != Game.State.Drive || GetTree().Paused)
            return;
        GetTree().Paused = true;
        _overlay = "";
        RefreshVisibility();
        PauseMenu.Opened();
        Debug.Instance.Dlog("[input] Esc - paused");
    }

    public void ClosePause()
    {
        if (!GetTree().Paused)
            return;
        GetTree().Paused = false;
        _overlay = "";
        RefreshVisibility();
        Debug.Instance.Dlog("[input] pause closed - resuming");
    }

    public bool IsPaused()
    {
        return GetTree().Paused;
    }

    private void ToMainMenu()
    {
        ClosePause();
        Game.Instance.SetState(Game.State.Menu);
    }

    private void Quit()
    {
        GetTree().Paused = false;
        GetTree().Quit();
    }

    // ---------------------------------------------------------------------------
    // Esc routing (one place, on purpose)
    // ---------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!@event.IsActionPressed("back_menu"))
            return;
        GetViewport().SetInputAsHandled();
        if (_overlay == "settings")
            CloseSettings();
        else if (_overlay == "load")
            CloseLoad();
        else if (_overlay == "update")
            CloseUpdate();
        else if (GetTree().Paused)
            ClosePause();
        else if (Game.Instance.CurrentState == Game.State.Drive)
            OpenPause();
    }

    // ---------------------------------------------------------------------------
    // state + pack changes
    // ---------------------------------------------------------------------------

    private void OnDrive()
    {
        if (Game.Instance.CanDrive())
        {
            Debug.Instance.Dlog("[input] Drive - entering drive");
            Game.Instance.SetState(Game.State.Drive);
        }
    }

    private void OnStateChanged(int from, int to)
    {
        // leaving DRIVE always unpauses (the pause board's Main Menu, or a
        // pack reload while paused)
        if (to != (int)Game.State.Drive && GetTree().Paused)
            GetTree().Paused = false;
        if (to == (int)Game.State.Drive)
        {
            _overlay = "";
            RefreshVisibility();
            DriveHud.EnteredDrive();
        }
        else if (to == (int)Game.State.Menu)
        {
            _overlay = "";
            RefreshVisibility();
            TitleScreen.Opened();
        }
        else
            RefreshVisibility();
    }

    private void OnPackChanged()
    {
        TitleScreen.Refresh();
    }

    /// <summary>One source of truth for what is on screen.</summary>
    private void RefreshVisibility()
    {
        bool menuUp = Game.Instance.CurrentState == Game.State.Menu;
        TitleScreen.Visible = menuUp && _overlay == "";
        LoadScreen.Visible = _overlay == "load";
        SettingsScreen.Visible = _overlay == "settings";
        UpdateScreen.Visible = _overlay == "update";
        // an overlay board replaces the pause board it was opened from
        // (CloseSettings returns to it - see _settingsFrom)
        PauseMenu.Visible = GetTree().Paused && _overlay == "";
        DriveHud.Visible = Game.Instance.CurrentState == Game.State.Drive;
        // a hidden screen must not keep keyboard focus (Enter would click a
        // button nobody can see)
        if (!TitleScreen.Visible && !LoadScreen.Visible
            && !SettingsScreen.Visible && !PauseMenu.Visible
            && !UpdateScreen.Visible)
        {
            Control? fo = GetViewport().GuiGetFocusOwner();
            fo?.ReleaseFocus();
        }
    }

    // ---------------------------------------------------------------------------
    // toast + debug
    // ---------------------------------------------------------------------------

    private void BuildToast(Control root)
    {
        HBoxContainer host = new();
        host.Name = "ToastHost";
        host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        host.OffsetBottom = -26.0f;
        host.GrowVertical = Control.GrowDirection.Begin;
        host.Alignment = BoxContainer.AlignmentMode.Center;
        host.MouseFilter = Control.MouseFilterEnum.Ignore;
        root.AddChild(host);
        ToastLabel = UiBuilder.Label(host, "", "ToastLine", "Toast");
        ToastLabel.Visible = false;
    }

    private void BuildDebug(Control root)
    {
        DebugLabel = new Label();
        DebugLabel.Name = "Debug";
        DebugLabel.ThemeTypeVariation = "DebugText";
        DebugLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        DebugLabel.OffsetRight = -24.0f;
        DebugLabel.OffsetTop = 64.0f;
        DebugLabel.GrowHorizontal = Control.GrowDirection.Begin;
        DebugLabel.CustomMinimumSize = new Vector2(380, 0);
        DebugLabel.HorizontalAlignment = HorizontalAlignment.Left;
        DebugLabel.Visible = false;
        root.AddChild(DebugLabel);
    }

    public void ShowToast(string text)
    {
        if (_toastTween != null)
        {
            _toastTween.Kill();
            _toastTween = null;
        }
        ToastLabel.Modulate = ToastLabel.Modulate with { A = 1.0f };
        _toastText = text;
        _toastTime = 3.2f;
    }

    private string DebugText()
    {
        string t = $"BUS SIM DEBUG  v{Game.Instance.Version()}  (F3 overlay - F4 log - --debug)\n";
        List<string> keys = new(Debug.Instance.Stats.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (string k in keys)
            t += $"{k}: {Debug.Instance.Stats[k].AsString()}\n";
        if (Debug.Instance.Enabled)
        {
            List<Debug.LogLine> lines = Debug.Instance.RecentLines();
            if (lines.Count != 0)
            {
                t += "recent log:\n";
                int from = Mathf.Max(lines.Count - 12, 0);
                for (int i = from; i < lines.Count; i++)
                    t += $"[{lines[i].T,6:F1}s] {lines[i].Msg}\n";
            }
        }
        return t;
    }
}
