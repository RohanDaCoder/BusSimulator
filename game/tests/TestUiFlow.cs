using System.Threading.Tasks;
using Godot;
using BusSimulator.Autoloads;
using BusSimulator.Scenes;
using BusSimulator.UI;

namespace BusSimulator.Tests;

/// <summary>
/// UI flow: separated screens, keyboard focus, the load screen's
/// auto-close on success / stay-open-with-reason on failure, pause
/// stacking over DRIVE, and settings persistence (AGENTS.md §3b —
/// screens never reach into each other, only Ui connects).
/// </summary>
public sealed partial class TestUiFlow : TestCase
{
    public override async Task RunAsync()
    {
        GD.Print("=== ui flow (screens + auto-close) ===");
        // fresh-boot equivalent for the no-content title checks (a local
        // user:// may remember the last content and autoload it at boot)
        Game.Instance.Content = null;
        Game.Instance.AutoStart = false;
        Main main = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<Main>();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(main);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Ui? ui = main.GetNodeOrNull<Ui>("UI");
        Check("ui: coordinator exists", ui != null);
        if (ui == null)
            return;
        Check("ui: fonts loaded", ui.FontsLoaded());
        Check("ui: title visible in MENU", ui.TitleScreen.Visible);
        Check("ui: drive hud hidden in MENU", !ui.DriveHud.Visible);
        Check("ui: title explains the no-content state", ui.TitleScreen.ExplainerLabel.Visible);
        Check("ui: drive disabled without content", ui.TitleScreen.DriveButton.Disabled);

        // the load screen opens on top of the title and keeps focus on the path
        ui.OpenLoad();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: load screen opens", ui.LoadScreen.Visible);
        Check("ui: title hidden behind the load screen", !ui.TitleScreen.Visible);

        // a FAILED load keeps the screen open with the reason — the player
        // fixes the path and tries another directory (never a crash)
        string bad = ProjectSettings.GlobalizePath("user://scs_fixture_badsidecar");
        Check("ui: invalid content rejected from the loader", !Game.Instance.LoadContentPath(bad));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: load screen stays open on failure", ui.LoadScreen.Visible);
        Check("ui: failure reason shown in the status line", ui.LoadScreen.StatusLabel.Text != "");

        // a successful load closes the load screen AUTOMATICALLY and unlocks
        // Drive on the title screen
        string fixture = ProjectSettings.GlobalizePath("user://scs_fixture");
        Check("ui: fixture content loads from the loader", Game.Instance.LoadContentPath(fixture));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: load screen auto-closed after a load", !ui.LoadScreen.Visible);
        Check("ui: title back after the load", ui.TitleScreen.Visible);
        Check("ui: drive unlocked after a load", !ui.TitleScreen.DriveButton.Disabled);
        Check("ui: title manifest shows the map", ui.TitleScreen.ManifestRows[2].Value.Text == "fixture");
        Check("ui: money formatted with the content currency", Game.Instance.FmtMoney(60000) == "$ 60,000");

        // pause: Esc freezes the world, the pause board comes up, Esc resumes
        Game.Instance.SetState(Game.State.Drive);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: drive hud visible in DRIVE", ui.DriveHud.Visible);
        ui.OpenPause();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: pause freezes the tree", GetTree().Paused && ui.PauseMenu.Visible);
        ui.OpenSettings("pause");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: settings stacks over pause", ui.SettingsScreen.Visible && !ui.PauseMenu.Visible);
        ui.CloseSettings();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: closing settings returns to pause", ui.PauseMenu.Visible);
        ui.ClosePause();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: resume unfreezes the tree", !GetTree().Paused && !ui.PauseMenu.Visible);

        // settings persist through the Game service
        Game.Instance.SetVolume(0.5f);
        Game.Instance.SetMuted(true);
        Check("ui: settings persist", Mathf.Abs(Game.Instance.Volume() - 0.5f) < 0.001f && Game.Instance.IsMuted());
        Game.Instance.SetMuted(false);

        Game.Instance.SetState(Game.State.Menu);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("ui: back to the title screen", ui.TitleScreen.Visible && !ui.DriveHud.Visible);
        main.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
