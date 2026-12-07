extends RefCounted
## "Destination board" - the ONE Theme for the whole game UI (see the
## screens under scenes/ui/screens/ for the layouts). Every surface is
## something from an intercity bus: the title screen is the bus's front face
## (destination board + ticket manifest), the drive HUD is the driver's
## signage (LED destination strip, instrument cluster, cash readout). Tokens:
##
##   navy     deep livery blue   board chrome, primary text on light
##   ivory    bus-body white     board faces, readouts on dark
##   amber    sign amber         THE one loud color: destination signage and
##                               live data ONLY (LED strips, next stop, low
##                               fuel, warnings)
##   rubber   tire-rubber black  sign beds (LED strip, cluster, cash, toast)
##   steel    concrete gray      secondary text on both surfaces
##   crimson  livery red         the painted edge stripe and error lines.
##                               Nothing else.
##
## Type: Saira (Google Fonts, OFL - generated into fonts/ by tools/font_build.py,
## never committed). Saira is a DIN-signage family: the Condensed cuts set the
## boards and signs, the regular cuts carry body text. The Saira statics carry
## baked tabular figures (tools/font_tnum.py) so every readout is steady-width -
## Godot 4.7 has no per-label OpenType feature toggle.
##
## One theme, semantic type variations instead of scattered per-node overrides
## (the screens override layout only: anchors, alignment, focus).

const NAVY := Color("0F2B46")
const NAVY_D := Color("0B2033")
const IVORY := Color("F0F3EF")
const AMBER := Color("FFB03B")
const RUBBER := Color("14171C")
const RUBBER_D := Color("232830")
const STEEL := Color("97A2B0")       # secondary on dark sign beds
const STEEL_D := Color("4A5866")     # secondary on the light board
const CRIMSON := Color("C22B1E")

const FONT_PATHS: PackedStringArray = [
        "res://fonts/Saira-Regular.ttf",
        "res://fonts/Saira-Medium.ttf",
        "res://fonts/Saira-SemiBold.ttf",
        "res://fonts/SairaCondensed-Regular.ttf",
        "res://fonts/SairaCondensed-SemiBold.ttf",
        "res://fonts/SairaCondensed-Bold.ttf",
]

static var _theme: Theme = null
static var _fonts_ok := false


## The shared Theme (built once; safe to call from anywhere after import).
static func get_theme() -> Theme:
        if _theme == null:
                _theme = _build()
        return _theme


## True when every UI font actually loaded (CI check - a missing file must
## fail loudly, not silently fall back to the default font).
static func fonts_ok() -> bool:
        if _theme == null:
                get_theme()
        return _fonts_ok


static func _font(path: String) -> FontFile:
        var f := load(path) as FontFile
        if f == null:
                push_warning("[ui] font missing: " + path)
                return null
        return f


static func _bed(bg: Color, left: float, top: float, right: float, bottom: float,
                radius: int = 2, border: Color = Color.TRANSPARENT, border_w: int = 0) -> StyleBoxFlat:
        var sb := StyleBoxFlat.new()
        sb.bg_color = bg
        sb.content_margin_left = left
        sb.content_margin_top = top
        sb.content_margin_right = right
        sb.content_margin_bottom = bottom
        sb.set_corner_radius_all(radius)
        if border_w > 0:
                sb.border_color = border
                sb.set_border_width_all(border_w)
        return sb


## Declare a Label type variation: type + font + size + color (+ optional
## line spacing). Passing no color leaves the font to the call site
## (StatusLine colors itself per state). Every variation in the game is
## declared through this — one line each, nothing to drift out of sync.
static func _label_variation(t: Theme, variation: String, font: FontFile, size: int,
                color = null, line_spacing := -1) -> void:
        t.set_type_variation(variation, "Label")
        if font != null:
                t.set_font("font", variation, font)
        t.set_font_size("font_size", variation, size)
        if color != null:
                t.set_color("font_color", variation, color)
        if line_spacing >= 0:
                t.set_constant("line_spacing", variation, line_spacing)


## The four Button face styleboxes at once (normal outline / hover fill /
## pressed fill / disabled outline), one padding set — the livery button and
## the plain button differ only in their margins.
static func _button_faces(t: Theme, kind: String, left: float, top: float,
                right: float, bottom: float) -> void:
        t.set_stylebox("normal", kind, _bed(Color.TRANSPARENT, left, top, right, bottom, 2, NAVY, 2))
        t.set_stylebox("hover", kind, _bed(NAVY, left, top, right, bottom, 2))
        t.set_stylebox("pressed", kind, _bed(NAVY_D, left, top, right, bottom, 2))
        t.set_stylebox("disabled", kind, _bed(Color.TRANSPARENT, left, top, right, bottom, 2, STEEL, 2))


## A 1 px hairline separator stylebox in `color`.
static func _hline(color: Color) -> StyleBoxLine:
        var line := StyleBoxLine.new()
        line.color = color
        line.grow_begin = 0.0
        line.grow_end = 0.0
        line.thickness = 1.0
        return line


## A 3 px slider bar in `bg` (track fill / grabber area).
static func _slider_bar(bg: Color) -> StyleBoxFlat:
        var bar := StyleBoxFlat.new()
        bar.bg_color = bg
        bar.content_margin_top = 3.0
        bar.content_margin_bottom = 3.0
        return bar


static func _build() -> Theme:
        var t := Theme.new()
        var f_body := _font(FONT_PATHS[0])
        var f_med := _font(FONT_PATHS[1])
        var f_semi := _font(FONT_PATHS[2])          # tabular figures baked in
        var f_cond := _font(FONT_PATHS[3])
        var f_led := _font(FONT_PATHS[4])          # LED-only: roll-sign tracking baked in (tools/font_tracking.py)
        var f_board := _font(FONT_PATHS[5])
        _fonts_ok = f_body != null and f_med != null and f_semi != null \
                        and f_cond != null and f_led != null and f_board != null

        # ---- defaults (every unstyled Label/Panel in the game reads as this)
        if f_body != null:
                t.set_font("font", "Label", f_body)
        t.set_font_size("font_size", "Label", 14)
        t.set_color("font_color", "Label", NAVY)

        # ---- Label type variations -------------------------------------------
        # Board title - the big route name on the bus front.
        _label_variation(t, "BoardTitle", f_board, 42, NAVY)

        # Overlay panel title (LOAD CONTENT / SETTINGS / PAUSED boards).
        _label_variation(t, "PanelTitle", f_board, 28, NAVY)

        # LED strip - the roll sign: amber on the sign bed, tracked out.
        _label_variation(t, "LedStrip", f_led, 15, AMBER)
        t.set_stylebox("normal", "LedStrip", _bed(RUBBER, 14.0, 7.0, 14.0, 7.0))

        # Body copy on the light board (+ its dim secondary cut).
        _label_variation(t, "Body", f_body, 14, NAVY, 3)
        _label_variation(t, "BodyDim", f_body, 12, STEEL_D, 2)

        # Section caption inside an overlay board (LOAD FROM FILE, RECENT...).
        _label_variation(t, "SectionLabel", f_med, 12, STEEL_D)

        # Manifest rows: label left, value right (the screens set the alignment).
        _label_variation(t, "ManifestLabel", f_med, 13, STEEL_D)
        _label_variation(t, "ManifestValue", f_semi, 16, NAVY)

        # Warning line under the manifest (pack problems) and status errors.
        _label_variation(t, "WarnLine", f_med, 13, CRIMSON)

        # Status line in overlays: set per-instance info/error color at the
        # call site (steel info / crimson error / amber progress).
        _label_variation(t, "StatusLine", f_med, 13)

        # Drive HUD: next-stop name + distance inside the top sign.
        _label_variation(t, "StopName", f_med, 19, IVORY)
        _label_variation(t, "StopDist", f_semi, 17, AMBER)
        _label_variation(t, "SignCaption", f_led, 12, STEEL)

        # Instrument cluster: the big speed readout + quiet stat rows.
        _label_variation(t, "ReadoutBig", f_semi, 56, IVORY)
        _label_variation(t, "ReadoutUnit", f_body, 12, STEEL)
        _label_variation(t, "StatLabel", f_body, 12, STEEL)
        _label_variation(t, "StatValue", f_semi, 16, IVORY)

        # Cash readout, top right.
        _label_variation(t, "CashLabel", f_semi, 20, IVORY)
        t.set_stylebox("normal", "CashLabel", _bed(RUBBER, 14.0, 8.0, 14.0, 8.0))

        # Toast strip, bottom center - event readout in sign amber.
        _label_variation(t, "ToastLine", f_led, 15, AMBER)
        t.set_stylebox("normal", "ToastLine", _bed(RUBBER, 16.0, 8.0, 16.0, 8.0))

        # F3 debug overlay - a dev tool: deliberately plain.
        _label_variation(t, "DebugText", f_cond, 12, IVORY)
        t.set_stylebox("normal", "DebugText", _bed(Color(RUBBER, 0.86), 10.0, 8.0, 10.0, 8.0))

        # Controls legend, board bottom + drive-HUD hint.
        _label_variation(t, "Legend", f_body, 12, STEEL_D)

        # ---- the boards (PanelContainer) --------------------------------------
        t.set_stylebox("panel", "PanelContainer", _bed(IVORY, 30.0, 26.0, 26.0, 30.0, 2, NAVY, 2))

        # Sign panel - the rubber bed the drive-HUD labels sit on.
        t.set_type_variation("SignPanel", "PanelContainer")
        t.set_stylebox("panel", "SignPanel", _bed(RUBBER, 16.0, 12.0, 16.0, 12.0))

        # ---- buttons: outline livery style ------------------------------------
        var btn_font := f_med if f_med != null else null
        if btn_font != null:
                t.set_font("font", "Button", btn_font)
        t.set_font_size("font_size", "Button", 14)
        t.set_color("font_color", "Button", NAVY)
        t.set_color("font_hover_color", "Button", IVORY)
        t.set_color("font_pressed_color", "Button", IVORY)
        t.set_color("font_focus_color", "Button", NAVY)
        t.set_color("font_hover_pressed_color", "Button", IVORY)
        t.set_color("font_disabled_color", "Button", STEEL)
        _button_faces(t, "Button", 10.0, 7.0, 10.0, 7.0)
        var b_focus := StyleBoxFlat.new()
        b_focus.bg_color = Color.TRANSPARENT
        b_focus.set_corner_radius_all(3)
        b_focus.border_color = AMBER
        b_focus.set_border_width_all(2)
        t.set_stylebox("focus", "Button", b_focus)

        # Menu button - the big stacked entries on the title board and the
        # pause board (same livery outline, larger cut, more air).
        t.set_type_variation("LiveryButton", "Button")
        if f_semi != null:
                t.set_font("font", "LiveryButton", f_semi)
        t.set_font_size("font_size", "LiveryButton", 18)
        _button_faces(t, "LiveryButton", 14.0, 9.0, 14.0, 9.0)

        # ---- LineEdit: the route-number plate look ----------------------------
        if f_body != null:
                t.set_font("font", "LineEdit", f_body)
        t.set_font_size("font_size", "LineEdit", 14)
        t.set_color("font_color", "LineEdit", NAVY)
        t.set_color("font_placeholder_color", "LineEdit", Color(STEEL_D, 0.68))
        t.set_color("caret_color", "LineEdit", NAVY)
        t.set_color("selection_color", "LineEdit", Color(AMBER, 0.35))
        t.set_stylebox("normal", "LineEdit", _bed(Color.WHITE, 8.0, 6.0, 8.0, 6.0, 2, Color(NAVY, 0.45), 1))
        t.set_stylebox("focus", "LineEdit", _bed(Color.WHITE, 8.0, 6.0, 8.0, 6.0, 2, AMBER, 2))

        # ---- HSlider: a signage-grade track + square navy grabber ------------
        var track := StyleBoxFlat.new()
        track.bg_color = Color(NAVY, 0.18)
        track.set_corner_radius_all(1)
        track.content_margin_top = 3.0
        track.content_margin_bottom = 3.0
        t.set_stylebox("slider", "HSlider", track)
        t.set_stylebox("grabber_area", "HSlider", _slider_bar(NAVY))
        t.set_stylebox("grabber_area_highlight", "HSlider", _slider_bar(NAVY_D))
        if f_body != null:
                t.set_font("font", "CheckBox", f_body)
                t.set_font("font", "CheckButton", f_body)
        t.set_font_size("font_size", "CheckBox", 14)
        t.set_font_size("font_size", "CheckButton", 14)
        t.set_color("font_color", "CheckBox", NAVY)
        t.set_color("font_color", "CheckButton", NAVY)

        # ---- separators: manifest hairlines -----------------------------------
        t.set_stylebox("separator", "HSeparator", _hline(Color(NAVY, 0.14)))
        t.set_stylebox("separator", "VSeparator", _hline(Color(IVORY, 0.22)))

        return t
