using System;
using Godot;

namespace BusSimulator.UI;

/// <summary>
/// The UI construction vocabulary — the ONE place the repeated widget builds
/// live (every screen used to carry its own copies of _menu_button,
/// _caption, _rule, _spacer, the overlay-board skeleton...). The screens
/// keep their LAYOUT decisions (anchors, min sizes, alignment, focus — see
/// the design rules in UiTheme's header and AGENTS.md §3b); this module
/// is only the CONSTRUCTION of the standard pieces.
///
/// Usage (a screen calls the builders like the theme):
///   VBoxContainer vb = UiBuilder.Board(this, "LOAD CONTENT", 640, 0.45f);
///   UiBuilder.MenuButton(vb, "Load Content…");
///
/// Every builder adds the child itself and returns it, so call sites stay
/// one line per widget. Nothing here sets fonts or colors — that is the
/// Theme's job through type variations (UiTheme).
/// </summary>
public static class UiBuilder
{
    // ---------------------------------------------------------------- containers

    /// <summary>
    /// A VBox with an explicit separation (the game's stacked layouts are all
    /// zero- or few-pixel separations; the default 4 is never what we want).
    /// </summary>
    public static VBoxContainer Vcol(Node parent, int sep = 0)
    {
        VBoxContainer vb = new();
        vb.AddThemeConstantOverride("separation", sep);
        parent.AddChild(vb);
        return vb;
    }

    /// <summary>An HBox with an explicit separation (label+control rows).</summary>
    public static HBoxContainer Row(Node parent, int sep = 8)
    {
        HBoxContainer hb = new();
        hb.AddThemeConstantOverride("separation", sep);
        parent.AddChild(hb);
        return hb;
    }

    /// <summary>
    /// A fixed-height (or expanding) empty — vertical breathing room in a VBox.
    /// Never receives the mouse.
    /// </summary>
    public static Control Spacer(Node parent, float minHeight = 0.0f, bool expand = false)
    {
        Control s = new();
        s.MouseFilter = Control.MouseFilterEnum.Ignore;
        s.CustomMinimumSize = new Vector2(0, minHeight);
        if (expand)
            s.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        parent.AddChild(s);
        return s;
    }

    /// <summary>A manifest hairline rule. Never receives the mouse.</summary>
    public static HSeparator Rule(Node parent)
    {
        HSeparator hair = new();
        hair.MouseFilter = Control.MouseFilterEnum.Ignore;
        parent.AddChild(hair);
        return hair;
    }

    // -------------------------------------------------------------------- labels

    /// <summary>
    /// A themed label (text + type variation, plus the optional node name the
    /// rect probe and the Remote tree read). Layout flags stay at the call
    /// site — they differ per screen.
    /// </summary>
    public static Label Label(Node parent, string text, string variation = "", string nodeName = "")
    {
        Label lab = new();
        if (nodeName != "")
            lab.Name = nodeName;
        if (variation != "")
            lab.ThemeTypeVariation = variation;
        lab.Text = text;
        parent.AddChild(lab);
        return lab;
    }

    /// <summary>A section caption inside a board (LOAD FROM FILE, AUDIO, ...).</summary>
    public static Label Caption(Node parent, string text)
    {
        return Label(parent, text, "SectionLabel");
    }

    /// <summary>
    /// The left side of a label+control row: text that takes the width (with an
    /// optional type variation — ManifestLabel / StatLabel / plain).
    /// </summary>
    public static Label FieldLabel(Node parent, string text, string variation = "")
    {
        Label lab = Label(parent, text, variation);
        lab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return lab;
    }

    /// <summary>
    /// The right side of a row: a right-aligned value label with a fixed
    /// minimum width (tabular-figure readouts must not jitter the row).
    /// `overrun` = single-line ellipsis — NEVER combine it with autowrap on the
    /// same label (see AGENTS.md §3b: the pair lays out zero lines and paints
    /// nothing).
    /// </summary>
    public static Label ValueLabel(Node parent, string variation, float minW, bool overrun = false)
    {
        Label lab = Label(parent, "", variation);
        lab.CustomMinimumSize = new Vector2(minW, 0);
        lab.HorizontalAlignment = HorizontalAlignment.Right;
        if (overrun)
            lab.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        return lab;
    }

    // ------------------------------------------------------------------- buttons

    /// <summary>A plain button (Browse…, Load pack, Download, Back).</summary>
    public static Button Button(Node parent, string text)
    {
        Button b = new();
        b.Text = text;
        parent.AddChild(b);
        return b;
    }

    /// <summary>
    /// A menu entry button — the livery vernacular of the stacked menus on the
    /// title board and the pause board (LiveryButton, left-aligned, focusable,
    /// full width).
    /// </summary>
    public static Button MenuButton(Node parent, string text)
    {
        Button b = new();
        b.ThemeTypeVariation = "LiveryButton";
        b.Text = text;
        b.Alignment = HorizontalAlignment.Left;
        b.FocusMode = Control.FocusModeEnum.All;
        b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        parent.AddChild(b);
        return b;
    }

    /// <summary>The board's Back button (returns to whatever is underneath).</summary>
    public static Button BackButton(Node parent, Action onBack)
    {
        Button b = Button(parent, "Back");
        b.Pressed += onBack;
        return b;
    }

    // ---------------------------------------------------------------- the boards

    /// <summary>
    /// The overlay-board skeleton every modal screen is built on:
    /// a dim over the world, a centered board panel, a title and a hairline —
    /// returns the board's VBox so the screen appends its content (and its
    /// Back button). `screen` is the fullscreen Control the board lives in.
    /// </summary>
    public static VBoxContainer Board(Control screen, string title, float width, float dimAlpha = 0.55f)
    {
        ColorRect dim = new();
        dim.Name = "Dim";
        dim.Color = new Color(UiTheme.Rubber, dimAlpha);
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(dim);

        CenterContainer host = new();
        host.Name = "BoardHost";
        host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(host);

        PanelContainer bd = new();
        bd.Name = "Board";
        bd.CustomMinimumSize = new Vector2(width, 0);
        host.AddChild(bd);

        VBoxContainer vb = Vcol(bd, 10);
        Label(vb, title, "PanelTitle", "Title");
        Rule(vb);
        return vb;
    }

    /// <summary>
    /// A painted stripe down the board's left edge (the livery: crimson over
    /// navy). Never receives the mouse.
    /// </summary>
    public static ColorRect EdgeStripe(Control parent, Color color, float offsetLeft, float offsetRight)
    {
        ColorRect stripe = new();
        stripe.Color = color;
        stripe.MouseFilter = Control.MouseFilterEnum.Ignore;
        stripe.AnchorLeft = 0.0f;
        stripe.AnchorRight = 0.0f;
        stripe.AnchorTop = 0.0f;
        stripe.AnchorBottom = 1.0f;
        stripe.OffsetLeft = offsetLeft;
        stripe.OffsetRight = offsetRight;
        stripe.OffsetTop = 18.0f;
        stripe.OffsetBottom = -18.0f;
        parent.AddChild(stripe);
        return stripe;
    }

    // ------------------------------------------------------------------ updating

    /// <summary>
    /// Change-gated text: only touches the label when the value really changed,
    /// so a per-frame readout never relayouts (every screen used to carry its
    /// own copy of this guard).
    /// </summary>
    public static void SetText(Label l, string text)
    {
        if (l.Text != text)
            l.Text = text;
    }
}
