using System;
using Godot;
using BusSimulator.Autoloads;

namespace BusSimulator.UI.Screens;

/// <summary>
/// Settings: an overlay board over the title screen or the pause menu, with
/// the two things a desktop player actually changes - audio (master volume,
/// mute) and display (fullscreen, vsync). Everything applies live and
/// persists to user://settings.cfg through Game, so the choices survive
/// restarts and the M-key mute stays in sync with the checkbox.
/// </summary>
public sealed partial class SettingsScreen : Control
{
    [Signal] public delegate void ClosedEventHandler();

    public HSlider VolumeSlider = null!;
    public Label VolumeValue = null!;
    public CheckButton MuteCheck = null!;
    public CheckButton FullscreenCheck = null!;
    public CheckButton VsyncCheck = null!;
    public Button BackButton = null!;

    public SettingsScreen()
    {
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Visible = false;
    }

    public override void _Ready()
    {
        Build();
    }

    private void Build()
    {
        VBoxContainer vb = UiBuilder.Board(this, "SETTINGS", 560);

        // --- audio ------------------------------------------------------------
        UiBuilder.Caption(vb, "AUDIO");
        HBoxContainer volRow = UiBuilder.Row(vb, 12);
        UiBuilder.FieldLabel(volRow, "Master volume");
        VolumeSlider = new HSlider();
        VolumeSlider.MinValue = 0.0;
        VolumeSlider.MaxValue = 100.0;
        VolumeSlider.Step = 1.0;
        VolumeSlider.CustomMinimumSize = new Vector2(220, 20);
        VolumeSlider.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        volRow.AddChild(VolumeSlider);
        VolumeValue = UiBuilder.ValueLabel(volRow, "ManifestValue", 52);

        MuteCheck = ToggleRow(vb, "Mute all sound", on =>
        {
            Game.Instance.SetMuted(on);
            Refresh();
        });
        UiBuilder.Rule(vb);

        // --- display ------------------------------------------------------------
        UiBuilder.Caption(vb, "DISPLAY");
        FullscreenCheck = ToggleRow(vb, "Fullscreen", on =>
        {
            Game.Instance.SetFullscreen(on);
            Refresh();
        });
        VsyncCheck = ToggleRow(vb, "V-Sync", on =>
        {
            Game.Instance.SetVsync(on);
            Refresh();
        });

        UiBuilder.Spacer(vb, 4, true);
        BackButton = UiBuilder.BackButton(vb, () => EmitSignal(SignalName.Closed));

        VolumeSlider.ValueChanged += v =>
        {
            Game.Instance.SetVolume((float)v / 100.0f);
            Refresh();
        };
    }

    /// <summary>
    /// A label + CheckButton row that applies through `apply` on every toggle.
    /// The row keeps the default container separation (the original layout).
    /// </summary>
    private static CheckButton ToggleRow(VBoxContainer vb, string text, Action<bool> apply)
    {
        HBoxContainer r = new();
        vb.AddChild(r);
        UiBuilder.FieldLabel(r, text);
        CheckButton check = new();
        check.Toggled += apply.Invoke;
        r.AddChild(check);
        return check;
    }

    /// <summary>
    /// The screen became visible: pull the current values back from Game (the M
    /// key or a fresh boot may have changed them since last time).
    /// </summary>
    public void Opened()
    {
        Refresh();
        BackButton.GrabFocus();
    }

    /// <summary>
    /// Re-read settings into the controls. Guarded writes only - a ValueChanged
    /// fired by the slider itself must not loop back into setting the value.
    /// </summary>
    private void Refresh()
    {
        int vol = (int)Mathf.Round(Game.Instance.Volume() * 100.0f);
        if ((int)VolumeSlider.Value != vol)
            VolumeSlider.Value = vol;
        VolumeValue.Text = $"{vol}%";
        MuteCheck.SetPressedNoSignal(Game.Instance.IsMuted());
        FullscreenCheck.SetPressedNoSignal(Game.Instance.IsFullscreen());
        VsyncCheck.SetPressedNoSignal(Game.Instance.Vsync());
    }
}
