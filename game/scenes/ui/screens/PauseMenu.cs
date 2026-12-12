using Godot;

namespace BusSimulator.UI.Screens;

/// <summary>
/// The pause menu: Esc while driving freezes the world (SceneTree.paused) and
/// raises this board over the dimmed game. Resume / Settings / Main Menu /
/// Quit - the standard four, focused so Enter resumes and arrows move.
/// </summary>
public sealed partial class PauseMenu : Control
{
    [Signal] public delegate void ResumeRequestedEventHandler();
    [Signal] public delegate void SettingsRequestedEventHandler();
    [Signal] public delegate void MainMenuRequestedEventHandler();
    [Signal] public delegate void QuitRequestedEventHandler();

    public Button ResumeButton = null!;
    public Button SettingsButton = null!;
    public Button MainMenuButton = null!;
    public Button QuitButton = null!;

    public PauseMenu()
    {
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Visible = false;
    }

    public override void _Ready()
    {
        VBoxContainer vb = UiBuilder.Board(this, "PAUSED", 340);
        ResumeButton = UiBuilder.MenuButton(vb, "Resume");
        ResumeButton.Pressed += () => EmitSignal(SignalName.ResumeRequested);
        SettingsButton = UiBuilder.MenuButton(vb, "Settings…");
        SettingsButton.Pressed += () => EmitSignal(SignalName.SettingsRequested);
        MainMenuButton = UiBuilder.MenuButton(vb, "Main Menu");
        MainMenuButton.Pressed += () => EmitSignal(SignalName.MainMenuRequested);
        QuitButton = UiBuilder.MenuButton(vb, "Quit");
        QuitButton.Pressed += () => EmitSignal(SignalName.QuitRequested);
    }

    public void Opened()
    {
        ResumeButton.GrabFocus();
    }
}
