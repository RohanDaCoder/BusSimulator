using System;
using System.Linq;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.UI;

namespace BusSimulator.Scenes;

/// <summary>
/// Root: owns the UI overlay and the World node, routes global keys,
/// swaps the world when the content is (re)loaded. Port of src/flow.rs +
/// src/input.rs. Menu/pause navigation lives in the UI (scenes/ui/),
/// driving keys are read inside the bus.
/// </summary>
public sealed partial class Main : Node
{
    public Ui Ui = null!;
    public World? World;

    public override void _Ready()
    {
        Ui = new Ui();
        Ui.Name = "UI";
        AddChild(Ui);
        Game.Instance.Toast += Ui.ShowToast;
        // content that failed to load at boot (--scs=) fired its toast before
        // the UI existed — replay it now: a short toast plus the full reason
        // on the title screen's warning line
        if (Game.Instance.BootError != "")
        {
            Ui.ShowToast($"Failed to load content: {Game.Instance.BootErrorFile}");
            Ui.TitleScreen.ShowWarning(Game.Instance.BootError);
            Game.Instance.BootError = "";
            Game.Instance.BootErrorFile = "";
        }
        Game.Instance.ContentChanged += RebuildWorld;
        Game.Instance.StateChanged += OnStateChanged;
        // the launch update check (Updater decides where it may run at all -
        // editor/headless never check; the answer opens the update board
        // whenever it arrives)
        Updater.Instance.Check();
        RebuildWorld();
        if (Game.Instance.AutoStart && Game.Instance.CanDrive())
            Game.Instance.SetState(Game.State.Drive);
        if (Game.Instance.Args.Contains("--demo") && Game.Instance.CurrentState == Game.State.Drive
            && World != null && World.Bus != null)
        {
            // demo drive (screenshots/trailers): auto-throttle, keep the chase cam
            World.Bus.TestInput = new BusInput { Fwd = true };
        }
        // --at=X,Z[,YAW]: start the bus somewhere else (visual checks / trailers
        // — the content spawn is a depot parking bay, facing its wall)
        string at = Game.Instance.ArgValue("--at=");
        if (at != "" && World != null && World.Bus != null)
        {
            string[] parts = at.Split(",");
            if (parts.Length >= 2)
            {
                World.Bus.GlobalPosition = new Vector3(
                    float.Parse(parts[0]), World.Bus.GlobalPosition.Y, float.Parse(parts[1]));
                if (parts.Length >= 3)
                    World.Bus.Yaw = float.Parse(parts[2]);
                Debug.Instance.Dlog($"[demo] bus placed at {at}");
            }
        }
        // --ui=SCREEN: bring a specific screen up before --shot captures it
        // (visual checks / trailers: title | load | load-error | settings |
        // pause | update | drive; "drive" itself is just --auto-start)
        string uiState = Game.Instance.ArgValue("--ui=");
        if (uiState != "")
        {
            switch (uiState)
            {
                case "load":
                    Ui.OpenLoad();
                    break;
                case "load-error":
                {
                    // the load screen with a failed attempt in the
                    // status line: re-try the --scs= that failed
                    // at boot (its reason lands in the status label)
                    Ui.OpenLoad();
                    string bad = Game.Instance.ArgValue("--scs=");
                    if (bad != "")
                    {
                        Ui.LoadScreen.PathEdit.Text = bad;
                        Ui.LoadScreen.AttemptLoad();
                    }
                    break;
                }
                case "settings":
                    Ui.OpenSettings("title");
                    break;
                case "pause":
                    if (Game.Instance.CanDrive())
                    {
                        Game.Instance.SetState(Game.State.Drive);
                        Ui.OpenPause();
                    }
                    break;
                case "update":
                    // the update board with a synthetic manifest
                    // (visual checks - the real payload comes from
                    // Updater.Check() at launch)
                    Ui.OpenUpdate(DemoUpdateInfo());
                    break;
            }
        }
        // --shot=PATH: render a moment, save the viewport, quit (visual checks /
        // trailers — see AGENTS.md; needs a rendering window, not --headless)
        string shotPath = Game.Instance.ArgValue("--shot=");
        if (shotPath != "")
            TakeShot(shotPath);
    }

    public override void _ExitTree()
    {
        // The autoloads outlive this node; custom [Signal] subscriptions do
        // not auto-disconnect when the receiver is freed (godot-csharp skill,
        // Pattern 2) — take them down explicitly.
        Game.Instance.Toast -= Ui.ShowToast;
        Game.Instance.ContentChanged -= RebuildWorld;
        Game.Instance.StateChanged -= OnStateChanged;
        base._ExitTree();
    }

    private void OnStateChanged(int from, int to)
    {
        if (to == (int)Game.State.Menu && World != null)
            World.SetMenuCamera();
    }

    /// <summary>
    /// (Re)build the 3D world from the loaded content. Without content nothing is
    /// built (the engine ships no content).
    /// </summary>
    private void RebuildWorld()
    {
        if (World != null)
        {
            World.QueueFree();
            World = null;
        }
        if (Game.Instance.Content == null || !Game.Instance.Content.HasScene())
        {
            Debug.Instance.Dlog("[flow] no content scene - no world built (engine ships no content)");
            Ui.SetWorld(null);
            return;
        }
        World = new World();
        World.Name = "World";
        AddChild(World);
        World.Build();
        Ui.SetWorld(World);
    }

    // ---------------------------------------------------------------------------
    // global keys (port of input.rs: one-shot actions; driving input is read
    // inside the bus; Esc/menus belong to the UI layer)
    // ---------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey || !@event.IsPressed() || @event.IsEcho())
            return;
        if (@event.IsActionPressed("debug_overlay"))
        {
            Debug.Instance.OverlayVisible = !Debug.Instance.OverlayVisible;
            Debug.Instance.Dlog($"[debug] overlay {(Debug.Instance.OverlayVisible ? "ON" : "OFF")}");
            return;
        }
        if (@event.IsActionPressed("debug_log"))
        {
            Debug.Instance.Enabled = !Debug.Instance.Enabled;
            Debug.Instance.Dlog($"[debug] verbose logging {(Debug.Instance.Enabled ? "ON" : "OFF")}");
            return;
        }
        if (@event.IsActionPressed("debug_collisions"))
        {
            // wireframe view of the collision solids (world owns the view)
            World?.ToggleCollisionView();
            return;
        }
        // the world is frozen behind the pause board - no gameplay keys
        if (GetTree().Paused)
            return;
        if (Game.Instance.CurrentState != Game.State.Drive || World == null)
            return;
        if (@event.IsActionPressed("camera_cycle"))
            World.CycleCamera();
        else if (@event.IsActionPressed("reset_bus"))
        {
            Debug.Instance.Dlog("[input] R - resetting bus to its spawn point");
            World.ResetBus();
        }
        else if (@event.IsActionPressed("horn"))
            World.PlayHorn();
        else if (@event.IsActionPressed("mute"))
            Game.Instance.ToggleMute();
    }

    // ---------------------------------------------------------------------------
    // --demo_update_info support (the --ui=update visual check)
    // ---------------------------------------------------------------------------

    /// <summary>
    /// A plausible manifest payload for the --ui=update visual check - offline
    /// and deterministic (the real one is fetched by Updater.Check()).
    /// </summary>
    private static Updater.UpdateInfo DemoUpdateInfo()
    {
        return new Updater.UpdateInfo
        {
            Version = "1.0.0",
            Url = "",
            Sha256 = "",
            Size = 38_400_000,
            NotesUrl = "https://github.com/RohanDaCoder/BusSimulator/releases",
            DelayHours = 24,
        };
    }

    // ---------------------------------------------------------------------------
    // --shot= support (visual checks / trailers)
    // ---------------------------------------------------------------------------

    private async void TakeShot(string path)
    {
        // let the content load, the world build and a few frames render
        for (int i = 0; i < 90; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Image img = GetViewport().GetTexture().GetImage();
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        img.SavePng(path);
        if (World != null && World.Bus != null)
        {
            Camera3D? cam = GetViewport().GetCamera3D();
            string camPos = cam != null ? cam.GlobalPosition.ToString() : "?";
            string camMode = cam != null ? (cam as CameraRig)?.ModeName() ?? "?" : "?";
            Debug.Instance.Dlog($"[shot] bus at {World.Bus.GlobalPosition} (kmh {World.Bus.Kmh():F1}, yaw {World.Bus.Yaw:F2}) - camera at {camPos}, mode {camMode}");
        }
        GameLog.Info($"[shot] saved {path}");
        GetTree().Quit();
    }
}
