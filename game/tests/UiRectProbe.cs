using System;
using System.Threading.Tasks;
using Godot;
using System.Linq;
using BusSimulator.Autoloads;
using BusSimulator.Scenes;
using BusSimulator.UI;

namespace BusSimulator.Tests;

/// <summary>
/// UI rect probe - dump the HUD tree with global rects (headless).
/// Run: godot --headless --path game res://tests/ui_rect_probe.tscn -- --scs=DIR
///      godot --headless --path game res://tests/ui_rect_probe.tscn -- --labels
/// (--labels: lay out the long-warning label configurations and dump their
///  min sizes - the autowrap/overrun trap probe)
/// </summary>
public sealed partial class UiRectProbe : Node
{
    public const string LongText = "Cannot load this content — gameplay.json: 'pos' needs 3 numbers "
        + "for every stop, spawn and wheel. Try another directory.";

    public override async void _Ready()
    {
        bool modeLabels = Game.Instance.Args.Contains("--labels");
        string path = Game.Instance.ArgValue("--scs=");
        if (modeLabels)
        {
            LabelProbe();
            return;
        }
        if (path == "")
        {
            GD.Print("no --scs=");
            GetTree().Quit(1);
            return;
        }
        Game.Instance.LoadContentPath(path);
        Game.Instance.AutoStart = true;
        Main main = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<Main>();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(main);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Ui? ui = main.GetNodeOrNull<Ui>("UI");
        if (ui == null)
        {
            GD.Print("no UI");
            GetTree().Quit(1);
            return;
        }
        Viewport vp = GetViewport();
        GD.Print("viewport size: ", vp.GetVisibleRect().Size);
        Dump(ui.GetNode("Root"), 0);
        GetTree().Quit(0);
    }

    /// <summary>
    /// The label-configuration probe: which autowrap/overrun/min-size combination
    /// explodes (1-px column wrap) or fails to lay out its text.
    /// </summary>
    private async void LabelProbe()
    {
        Control root = new();
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.Theme = UiTheme.GetTheme();
        GetTree().Root.AddChild(root);
        PanelContainer board = new();
        board.CustomMinimumSize = new Vector2(470, 0);
        root.AddChild(board);
        VBoxContainer vb = new();
        board.AddChild(vb);

        Label Mk(string name, TextServer.AutowrapMode wrap, TextServer.OverrunBehavior overrun, Vector2 minSize)
        {
            Label l = new();
            l.Name = name;
            l.Text = LongText;
            l.AutowrapMode = wrap;
            l.TextOverrunBehavior = overrun;
            if (minSize != Vector2.Zero)
                l.CustomMinimumSize = minSize;
            l.AddThemeColorOverride("font_color", UiTheme.Crimson);
            vb.AddChild(l);
            return l;
        }

        Mk("A_autowrap_only", TextServer.AutowrapMode.WordSmart, TextServer.OverrunBehavior.NoTrimming, Vector2.Zero);
        Mk("B_autowrap_minw", TextServer.AutowrapMode.WordSmart, TextServer.OverrunBehavior.NoTrimming, new Vector2(380, 0));
        Mk("C_autowrap_overrun", TextServer.AutowrapMode.WordSmart, TextServer.OverrunBehavior.TrimEllipsis, new Vector2(0, 20));
        Mk("D_overrun_only", TextServer.AutowrapMode.Off, TextServer.OverrunBehavior.TrimEllipsis, new Vector2(0, 20));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print("board min: ", board.GetMinimumSize(), " rect: ", board.GetGlobalRect());
        Dump(vb, 0);
        GetTree().Quit(0);
    }

    private static void Dump(Node n, int depth)
    {
        if (n is Control c)
        {
            Rect2 rect = c.GetGlobalRect();
            string extra = "";
            if (n is Label lab)
                extra = " text='" + lab.Text.Substring(0, Math.Min(48, lab.Text.Length)) + "'";
            GD.Print($"{new string(' ', depth * 2)}{c.Name} [{c.GetClass()}] vis={c.Visible} "
                + $"rect=({rect.Position.X:F0}, {rect.Position.Y:F0}, {rect.Size.X:F0} x {rect.Size.Y:F0}) min={c.GetMinimumSize()}{extra}");
        }
        foreach (Node child in n.GetChildren())
            Dump(child, depth + 1);
    }
}
