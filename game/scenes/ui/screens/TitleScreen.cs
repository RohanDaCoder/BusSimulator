using System.Collections.Generic;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Content;

namespace BusSimulator.UI.Screens;

/// <summary>
/// The title screen: the bus's front face hangs on the left edge of the
/// screen - livery stripe, destination board with the roll sign, the ticket
/// manifest of the loaded pack, and the menu itself (Drive / Load Content /
/// Settings / Quit). The world behind it stays visible; the board never
/// covers the depot.
///
/// The screen is stateless otherwise: Refresh() refills it from the loaded
/// content, Opened() (re)plays the roll sign and puts keyboard focus where
/// the next action is - Drive when a pack can drive, Load Content when it
/// cannot.
/// </summary>
public sealed partial class TitleScreen : Control
{
    [Signal] public delegate void DriveRequestedEventHandler();
    [Signal] public delegate void LoadRequestedEventHandler();
    [Signal] public delegate void SettingsRequestedEventHandler();
    [Signal] public delegate void QuitRequestedEventHandler();

    public Label LedLabel = null!;
    public Button DriveButton = null!;
    public Button LoadButton = null!;
    public Button SettingsButton = null!;
    public Button QuitButton = null!;
    public VBoxContainer ManifestBox = null!;
    /// <summary>The manifest's (label, value) label pairs, in display order.</summary>
    public readonly List<(Label Label, Label Value)> ManifestRows = new();
    public Label WarnLabel = null!;
    public Label ExplainerLabel = null!;
    public Label FooterLabel = null!;

    private Control _ledWrap = null!;

    public TitleScreen()
    {
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        MouseFilter = Control.MouseFilterEnum.Pass;
    }

    public override void _Ready()
    {
        Build();
    }

    /// <summary>The board, from the left edge in: the painted stripe, the pin, the face.</summary>
    private void Build()
    {
        // the livery: a red stripe and a navy pin attached to the board's edge,
        // like the painted stripe down an intercity bus's flank
        UiBuilder.EdgeStripe(this, UiTheme.Crimson, 0.0f, 10.0f);
        UiBuilder.EdgeStripe(this, UiTheme.Navy, 10.0f, 15.0f);

        PanelContainer board = new();
        board.Name = "Board";
        board.AnchorLeft = 0.0f;
        board.AnchorRight = 0.0f;
        board.AnchorTop = 0.0f;
        board.AnchorBottom = 1.0f;
        board.OffsetLeft = 15.0f;
        board.OffsetTop = 18.0f;
        board.OffsetRight = 485.0f;
        board.OffsetBottom = -18.0f;
        board.CustomMinimumSize = new Vector2(470, 0);
        AddChild(board);

        VBoxContainer vb = UiBuilder.Vcol(board, 0);
        UiBuilder.Label(vb, "BUS SIMULATOR", "BoardTitle", "Title");

        // the LED roll sign (clipped - the text rolls up into it from below)
        _ledWrap = new Control();
        _ledWrap.Name = "LedWrap";
        _ledWrap.ClipContents = true;
        _ledWrap.MouseFilter = Control.MouseFilterEnum.Ignore;
        _ledWrap.CustomMinimumSize = new Vector2(0, 40);
        vb.AddChild(_ledWrap);
        LedLabel = UiBuilder.Label(_ledWrap, "NO CONTENT LOADED", "LedStrip", "Led");

        UiBuilder.Spacer(vb, 16, false);

        // the menu
        VBoxContainer menu = UiBuilder.Vcol(vb, 8);
        menu.Name = "Menu";
        DriveButton = UiBuilder.MenuButton(menu, "Drive");
        DriveButton.TooltipText = "Load a content directory of .scs archives first";
        DriveButton.Pressed += () => EmitSignal(SignalName.DriveRequested);
        LoadButton = UiBuilder.MenuButton(menu, "Load Content…");
        LoadButton.Pressed += () => EmitSignal(SignalName.LoadRequested);
        SettingsButton = UiBuilder.MenuButton(menu, "Settings");
        SettingsButton.Pressed += () => EmitSignal(SignalName.SettingsRequested);
        QuitButton = UiBuilder.MenuButton(menu, "Quit");
        QuitButton.Pressed += () => EmitSignal(SignalName.QuitRequested);

        UiBuilder.Spacer(vb, 20, true);

        // the ticket manifest of the loaded pack
        ManifestBox = UiBuilder.Vcol(vb, 4);
        ManifestBox.Name = "Manifest";
        foreach (string pair in new[] { "Pack", "Bus", "Map", "Objects", "Stops", "Fuel stations" })
        {
            if (ManifestRows.Count != 0)
                UiBuilder.Rule(ManifestBox);
            HBoxContainer row = UiBuilder.Row(ManifestBox, 8);
            Label lab = UiBuilder.FieldLabel(row, pair, "ManifestLabel");
            // one clean line: long pack names trim with an ellipsis (the full
            // name lives in the load toast + F3 overlay)
            Label val = UiBuilder.ValueLabel(row, "ManifestValue", 210, true);
            ManifestRows.Add((lab, val));
        }

        WarnLabel = UiBuilder.Label(vb, "", "WarnLine");
        WarnLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        // min WIDTH bounds the wrap (a naked autowrap label can be laid out
        // at 1 px while its screen is hidden and explode to thousands of px
        // of minimum height - see AGENTS.md §3b)
        WarnLabel.CustomMinimumSize = new Vector2(380, 0);
        WarnLabel.Visible = false;

        ExplainerLabel = UiBuilder.Label(vb, "The engine ships no content — no map, no bus, no sounds. "
            + "Point Load Content… at a directory of .scs mod archives (ETS2 1.48, "
            + "map format 898) plus its gameplay.json sidecar — see docs/CONTENT.md.", "Body");
        ExplainerLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        ExplainerLabel.CustomMinimumSize = new Vector2(380, 84);

        UiBuilder.Spacer(vb, 16, true);

        FooterLabel = UiBuilder.Label(vb, "", "Legend", "Footer");
        FooterLabel.MouseFilter = Control.MouseFilterEnum.Ignore;

        Refresh();
    }

    /// <summary>Refill the board from the loaded content (or explain the zero-content model).</summary>
    public void Refresh()
    {
        ContentSource? c = Game.Instance.Content;
        bool loaded = c != null;
        ManifestBox.Visible = loaded;
        ExplainerLabel.Visible = !loaded;
        if (loaded)
        {
            Godot.Collections.Dictionary stats = c!.GetStats();
            UiBuilder.SetText(ManifestRows[0].Value, c.SourcePath().GetFile().Capitalize());
            string busName = c.BusName();
            UiBuilder.SetText(ManifestRows[1].Value, busName != "" ? busName : "—");
            UiBuilder.SetText(ManifestRows[2].Value, c.MapName());
            UiBuilder.SetText(ManifestRows[3].Value, Fmt.Thousands(stats.Get("objects", 0).AsInt32()));
            UiBuilder.SetText(ManifestRows[4].Value, stats.Get("stops", 0).AsInt32().ToString());
            UiBuilder.SetText(ManifestRows[5].Value, stats.Get("fuel", 0).AsInt32().ToString());
            if (!c.HasBus())
            {
                WarnLabel.Visible = true;
                UiBuilder.SetText(WarnLabel, "This content set has no bus — its vehicle models are missing from the archives.");
            }
            else if (!c.HasScene())
            {
                WarnLabel.Visible = true;
                UiBuilder.SetText(WarnLabel, "This content set has no readable map — the map .scs archive is missing or its format version is not 898.");
            }
            else
                WarnLabel.Visible = false;
            UiBuilder.SetText(LedLabel, c.MapName().ToUpperInvariant());
        }
        else
        {
            WarnLabel.Visible = false;
            UiBuilder.SetText(LedLabel, "NO CONTENT LOADED");
        }

        bool can = Game.Instance.CanDrive();
        DriveButton.Disabled = !can;
        FooterLabel.Text = $"v{Game.Instance.Version()} · Godot 4.7.2 · W/S/A/D drive · Esc menu";
    }

    /// <summary>
    /// The screen became visible: roll the sign in, once per menu visit, and put
    /// focus where the next action is (Drive once a pack can drive - Enter then
    /// starts the run; Load Content while there is nothing to drive).
    /// </summary>
    public void Opened()
    {
        RollLed();
        Refresh();
        bool can = Game.Instance.CanDrive();
        if (can)
            DriveButton.GrabFocus();
        else
            LoadButton.GrabFocus();
    }

    /// <summary>The signature moment: the roll sign rolls its text in.</summary>
    public void RollLed()
    {
        LedLabel.Position = new Vector2(0, 40);
        Tween tw = CreateTween();
        tw.TweenProperty(LedLabel, "position", Vector2.Zero, 0.35f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    /// <summary>
    /// A pack-load failure from outside this screen (a --scs= that failed at
    /// boot): show the reason persistently — the toast alone is too short-lived
    /// for a message the player may need to read twice.
    /// </summary>
    public void ShowWarning(string text)
    {
        WarnLabel.Text = text;
        WarnLabel.Visible = text != "";
    }
}
