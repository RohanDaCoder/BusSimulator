using Godot;
using BusSimulator.Core;

namespace BusSimulator.UI;

/// <summary>
/// "Destination board" - the ONE Theme for the whole game UI (see the
/// screens under scenes/ui/screens/ for the layouts). Every surface is
/// something from an intercity bus: the title screen is the bus's front face
/// (destination board + ticket manifest), the drive HUD is the driver's
/// signage (LED destination strip, instrument cluster, cash readout). Tokens:
///
///   navy     deep livery blue   board chrome, primary text on light
///   ivory    bus-body white     board faces, readouts on dark
///   amber    sign amber         THE one loud color: destination signage and
///                               live data ONLY (LED strips, next stop, low
///                               fuel, warnings)
///   rubber   tire-rubber black  sign beds (LED strip, cluster, cash, toast)
///   steel    concrete gray      secondary text on both surfaces
///   crimson  livery red         the painted edge stripe and error lines.
///                               Nothing else.
///
/// Type: Saira (Google Fonts, OFL - generated into fonts/ by tools/font_build.py,
/// never committed). Saira is a DIN-signage family: the Condensed cuts set the
/// boards and signs, the regular cuts carry body text. The Saira statics carry
/// baked tabular figures (tools/font_tnum.py) so every readout is steady-width -
/// Godot 4.7 has no per-label OpenType feature toggle.
///
/// One theme, semantic type variations instead of scattered per-node overrides
/// (the screens override layout only: anchors, alignment, focus).
/// </summary>
public static class UiTheme
{
    public static readonly Color Navy = new("0F2B46");
    public static readonly Color NavyD = new("0B2033");
    public static readonly Color Ivory = new("F0F3EF");
    public static readonly Color Amber = new("FFB03B");
    public static readonly Color Rubber = new("14171C");
    public static readonly Color RubberD = new("232830");
    public static readonly Color Steel = new("97A2B0");       // secondary on dark sign beds
    public static readonly Color SteelD = new("4A5866");      // secondary on the light board
    public static readonly Color Crimson = new("C22B1E");

    public static readonly string[] FontPaths =
    {
        "res://fonts/Saira-Regular.ttf",
        "res://fonts/Saira-Medium.ttf",
        "res://fonts/Saira-SemiBold.ttf",
        "res://fonts/SairaCondensed-Regular.ttf",
        "res://fonts/SairaCondensed-SemiBold.ttf",
        "res://fonts/SairaCondensed-Bold.ttf",
    };

    private static Theme? _theme;
    private static bool _fontsOk;

    /// <summary>The shared Theme (built once; safe to call from anywhere after import).</summary>
    public static Theme GetTheme()
    {
        _theme ??= Build();
        return _theme;
    }

    /// <summary>
    /// True when every UI font actually loaded (CI check - a missing file must
    /// fail loudly, not silently fall back to the default font).
    /// </summary>
    public static bool FontsOk()
    {
        _theme ??= Build();
        return _fontsOk;
    }

    private static FontFile? Font(string path)
    {
        FontFile? f = GD.Load<FontFile>(path);
        if (f == null)
            GameLog.Warn("[ui] font missing: " + path);
        return f;
    }

    private static StyleBoxFlat Bed(Color bg, float left, float top, float right, float bottom,
        int radius = 2, Color? border = null, int borderW = 0)
    {
        StyleBoxFlat sb = new();
        sb.BgColor = bg;
        sb.ContentMarginLeft = left;
        sb.ContentMarginTop = top;
        sb.ContentMarginRight = right;
        sb.ContentMarginBottom = bottom;
        sb.SetCornerRadiusAll(radius);
        if (borderW > 0)
        {
            sb.BorderColor = border!.Value;
            sb.SetBorderWidthAll(borderW);
        }
        return sb;
    }

    /// <summary>
    /// Declare a Label type variation: type + font + size + color (+ optional
    /// line spacing). Passing no color leaves the font to the call site
    /// (StatusLine colors itself per state). Every variation in the game is
    /// declared through this — one line each, nothing to drift out of sync.
    /// </summary>
    private static void LabelVariation(Theme t, string variation, FontFile? font, int size,
        Color? color = null, int lineSpacing = -1)
    {
        t.SetTypeVariation(variation, "Label");
        if (font != null)
            t.SetFont("font", variation, font);
        t.SetFontSize("font_size", variation, size);
        if (color != null)
            t.SetColor("font_color", variation, color.Value);
        if (lineSpacing >= 0)
            t.SetConstant("line_spacing", variation, lineSpacing);
    }

    /// <summary>
    /// The four Button face styleboxes at once (normal outline / hover fill /
    /// pressed fill / disabled outline), one padding set — the livery button and
    /// the plain button differ only in their margins.
    /// </summary>
    private static void ButtonFaces(Theme t, string kind, float left, float top,
        float right, float bottom)
    {
        t.SetStylebox("normal", kind, Bed(Colors.Transparent, left, top, right, bottom, 2, Navy, 2));
        t.SetStylebox("hover", kind, Bed(Navy, left, top, right, bottom, 2));
        t.SetStylebox("pressed", kind, Bed(NavyD, left, top, right, bottom, 2));
        t.SetStylebox("disabled", kind, Bed(Colors.Transparent, left, top, right, bottom, 2, Steel, 2));
    }

    /// <summary>A 1 px hairline separator stylebox in `color`.</summary>
    private static StyleBoxLine Hline(Color color)
    {
        StyleBoxLine line = new();
        line.Color = color;
        line.GrowBegin = 0.0f;
        line.GrowEnd = 0.0f;
        line.Thickness = 1;
        return line;
    }

    /// <summary>A 3 px slider bar in `bg` (track fill / grabber area).</summary>
    private static StyleBoxFlat SliderBar(Color bg)
    {
        StyleBoxFlat bar = new();
        bar.BgColor = bg;
        bar.ContentMarginTop = 3.0f;
        bar.ContentMarginBottom = 3.0f;
        return bar;
    }

    private static Theme Build()
    {
        Theme t = new();
        FontFile? fBody = Font(FontPaths[0]);
        FontFile? fMed = Font(FontPaths[1]);
        FontFile? fSemi = Font(FontPaths[2]);      // tabular figures baked in
        FontFile? fCond = Font(FontPaths[3]);
        FontFile? fLed = Font(FontPaths[4]);       // LED-only: roll-sign tracking baked in (tools/font_tracking.py)
        FontFile? fBoard = Font(FontPaths[5]);
        _fontsOk = fBody != null && fMed != null && fSemi != null
            && fCond != null && fLed != null && fBoard != null;

        // ---- defaults (every unstyled Label/Panel in the game reads as this)
        if (fBody != null)
            t.SetFont("font", "Label", fBody);
        t.SetFontSize("font_size", "Label", 14);
        t.SetColor("font_color", "Label", Navy);

        // ---- Label type variations -------------------------------------------
        // Board title - the big route name on the bus front.
        LabelVariation(t, "BoardTitle", fBoard, 42, Navy);

        // Overlay panel title (LOAD CONTENT / SETTINGS / PAUSED boards).
        LabelVariation(t, "PanelTitle", fBoard, 28, Navy);

        // LED strip - the roll sign: amber on the sign bed, tracked out.
        LabelVariation(t, "LedStrip", fLed, 15, Amber);
        t.SetStylebox("normal", "LedStrip", Bed(Rubber, 14.0f, 7.0f, 14.0f, 7.0f));

        // Body copy on the light board (+ its dim secondary cut).
        LabelVariation(t, "Body", fBody, 14, Navy, 3);
        LabelVariation(t, "BodyDim", fBody, 12, SteelD, 2);

        // Section caption inside an overlay board (LOAD FROM FILE, RECENT...).
        LabelVariation(t, "SectionLabel", fMed, 12, SteelD);

        // Manifest rows: label left, value right (the screens set the alignment).
        LabelVariation(t, "ManifestLabel", fMed, 13, SteelD);
        LabelVariation(t, "ManifestValue", fSemi, 16, Navy);

        // Warning line under the manifest (pack problems) and status errors.
        LabelVariation(t, "WarnLine", fMed, 13, Crimson);

        // Status line in overlays: set per-instance info/error color at the
        // call site (steel info / crimson error / amber progress).
        LabelVariation(t, "StatusLine", fMed, 13);

        // Drive HUD: next-stop name + distance inside the top sign.
        LabelVariation(t, "StopName", fMed, 19, Ivory);
        LabelVariation(t, "StopDist", fSemi, 17, Amber);
        LabelVariation(t, "SignCaption", fLed, 12, Steel);

        // Instrument cluster: the big speed readout + quiet stat rows.
        LabelVariation(t, "ReadoutBig", fSemi, 56, Ivory);
        LabelVariation(t, "ReadoutUnit", fBody, 12, Steel);
        LabelVariation(t, "StatLabel", fBody, 12, Steel);
        LabelVariation(t, "StatValue", fSemi, 16, Ivory);

        // Cash readout, top right.
        LabelVariation(t, "CashLabel", fSemi, 20, Ivory);
        t.SetStylebox("normal", "CashLabel", Bed(Rubber, 14.0f, 8.0f, 14.0f, 8.0f));

        // Toast strip, bottom center - event readout in sign amber.
        LabelVariation(t, "ToastLine", fLed, 15, Amber);
        t.SetStylebox("normal", "ToastLine", Bed(Rubber, 16.0f, 8.0f, 16.0f, 8.0f));

        // F3 debug overlay - a dev tool: deliberately plain.
        LabelVariation(t, "DebugText", fCond, 12, Ivory);
        t.SetStylebox("normal", "DebugText", Bed(new Color(Rubber, 0.86f), 10.0f, 8.0f, 10.0f, 8.0f));

        // Controls legend, board bottom + drive-HUD hint.
        LabelVariation(t, "Legend", fBody, 12, SteelD);

        // ---- the boards (PanelContainer) --------------------------------------
        t.SetStylebox("panel", "PanelContainer", Bed(Ivory, 30.0f, 26.0f, 26.0f, 30.0f, 2, Navy, 2));

        // Sign panel - the rubber bed the drive-HUD labels sit on.
        t.SetTypeVariation("SignPanel", "PanelContainer");
        t.SetStylebox("panel", "SignPanel", Bed(Rubber, 16.0f, 12.0f, 16.0f, 12.0f));

        // ---- buttons: outline livery style ------------------------------------
        if (fMed != null)
            t.SetFont("font", "Button", fMed);
        t.SetFontSize("font_size", "Button", 14);
        t.SetColor("font_color", "Button", Navy);
        t.SetColor("font_hover_color", "Button", Ivory);
        t.SetColor("font_pressed_color", "Button", Ivory);
        t.SetColor("font_focus_color", "Button", Navy);
        t.SetColor("font_hover_pressed_color", "Button", Ivory);
        t.SetColor("font_disabled_color", "Button", Steel);
        ButtonFaces(t, "Button", 10.0f, 7.0f, 10.0f, 7.0f);
        StyleBoxFlat bFocus = new();
        bFocus.BgColor = Colors.Transparent;
        bFocus.SetCornerRadiusAll(3);
        bFocus.BorderColor = Amber;
        bFocus.SetBorderWidthAll(2);
        t.SetStylebox("focus", "Button", bFocus);

        // Menu button - the big stacked entries on the title board and the
        // pause board (same livery outline, larger cut, more air).
        t.SetTypeVariation("LiveryButton", "Button");
        if (fSemi != null)
            t.SetFont("font", "LiveryButton", fSemi);
        t.SetFontSize("font_size", "LiveryButton", 18);
        ButtonFaces(t, "LiveryButton", 14.0f, 9.0f, 14.0f, 9.0f);

        // ---- LineEdit: the route-number plate look ----------------------------
        if (fBody != null)
            t.SetFont("font", "LineEdit", fBody);
        t.SetFontSize("font_size", "LineEdit", 14);
        t.SetColor("font_color", "LineEdit", Navy);
        t.SetColor("font_placeholder_color", "LineEdit", new Color(SteelD, 0.68f));
        t.SetColor("caret_color", "LineEdit", Navy);
        t.SetColor("selection_color", "LineEdit", new Color(Amber, 0.35f));
        t.SetStylebox("normal", "LineEdit", Bed(Colors.White, 8.0f, 6.0f, 8.0f, 6.0f, 2, new Color(Navy, 0.45f), 1));
        t.SetStylebox("focus", "LineEdit", Bed(Colors.White, 8.0f, 6.0f, 8.0f, 6.0f, 2, Amber, 2));

        // ---- HSlider: a signage-grade track + square navy grabber ------------
        StyleBoxFlat track = new();
        track.BgColor = new Color(Navy, 0.18f);
        track.SetCornerRadiusAll(1);
        track.ContentMarginTop = 3.0f;
        track.ContentMarginBottom = 3.0f;
        t.SetStylebox("slider", "HSlider", track);
        t.SetStylebox("grabber_area", "HSlider", SliderBar(Navy));
        t.SetStylebox("grabber_area_highlight", "HSlider", SliderBar(NavyD));
        if (fBody != null)
        {
            t.SetFont("font", "CheckBox", fBody);
            t.SetFont("font", "CheckButton", fBody);
        }
        t.SetFontSize("font_size", "CheckBox", 14);
        t.SetFontSize("font_size", "CheckButton", 14);
        t.SetColor("font_color", "CheckBox", Navy);
        t.SetColor("font_color", "CheckButton", Navy);

        // ---- separators: manifest hairlines -----------------------------------
        t.SetStylebox("separator", "HSeparator", Hline(new Color(Navy, 0.14f)));
        t.SetStylebox("separator", "VSeparator", Hline(new Color(Ivory, 0.22f)));

        return t;
    }
}
