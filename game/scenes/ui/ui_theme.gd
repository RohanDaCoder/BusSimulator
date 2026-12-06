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
        t.set_type_variation("BoardTitle", "Label")
        if f_board != null:
                t.set_font("font", "BoardTitle", f_board)
        t.set_font_size("font_size", "BoardTitle", 42)
        t.set_color("font_color", "BoardTitle", NAVY)

        # Overlay panel title (LOAD CONTENT / SETTINGS / PAUSED boards).
        t.set_type_variation("PanelTitle", "Label")
        if f_board != null:
                t.set_font("font", "PanelTitle", f_board)
        t.set_font_size("font_size", "PanelTitle", 28)
        t.set_color("font_color", "PanelTitle", NAVY)

        # LED strip - the roll sign: amber on the sign bed, tracked out.
        t.set_type_variation("LedStrip", "Label")
        if f_led != null:
                t.set_font("font", "LedStrip", f_led)
        t.set_font_size("font_size", "LedStrip", 15)
        t.set_color("font_color", "LedStrip", AMBER)
        t.set_stylebox("normal", "LedStrip", _bed(RUBBER, 14.0, 7.0, 14.0, 7.0))

        # Body copy on the light board.
        t.set_type_variation("Body", "Label")
        if f_body != null:
                t.set_font("font", "Body", f_body)
        t.set_font_size("font_size", "Body", 14)
        t.set_color("font_color", "Body", NAVY)
        t.set_constant("line_spacing", "Body", 3)

        # Dim secondary copy on the light board.
        t.set_type_variation("BodyDim", "Label")
        if f_body != null:
                t.set_font("font", "BodyDim", f_body)
        t.set_font_size("font_size", "BodyDim", 12)
        t.set_color("font_color", "BodyDim", STEEL_D)
        t.set_constant("line_spacing", "BodyDim", 2)

        # Section caption inside an overlay board (LOAD FROM FILE, RECENT...).
        t.set_type_variation("SectionLabel", "Label")
        if f_med != null:
                t.set_font("font", "SectionLabel", f_med)
        t.set_font_size("font_size", "SectionLabel", 12)
        t.set_color("font_color", "SectionLabel", STEEL_D)

        # Manifest rows: label left, value right (the screens set the alignment).
        t.set_type_variation("ManifestLabel", "Label")
        if f_med != null:
                t.set_font("font", "ManifestLabel", f_med)
        t.set_font_size("font_size", "ManifestLabel", 13)
        t.set_color("font_color", "ManifestLabel", STEEL_D)

        t.set_type_variation("ManifestValue", "Label")
        if f_semi != null:
                t.set_font("font", "ManifestValue", f_semi)
        t.set_font_size("font_size", "ManifestValue", 16)
        t.set_color("font_color", "ManifestValue", NAVY)

        # Warning line under the manifest (pack problems) and status errors.
        t.set_type_variation("WarnLine", "Label")
        if f_med != null:
                t.set_font("font", "WarnLine", f_med)
        t.set_font_size("font_size", "WarnLine", 13)
        t.set_color("font_color", "WarnLine", CRIMSON)

        # Status line in overlays: set per-instance info/error color at the
        # call site (steel info / crimson error / amber progress).
        t.set_type_variation("StatusLine", "Label")
        if f_med != null:
                t.set_font("font", "StatusLine", f_med)
        t.set_font_size("font_size", "StatusLine", 13)

        # Drive HUD: next-stop name + distance inside the top sign.
        t.set_type_variation("StopName", "Label")
        if f_med != null:
                t.set_font("font", "StopName", f_med)
        t.set_font_size("font_size", "StopName", 19)
        t.set_color("font_color", "StopName", IVORY)

        t.set_type_variation("StopDist", "Label")
        if f_semi != null:
                t.set_font("font", "StopDist", f_semi)
        t.set_font_size("font_size", "StopDist", 17)
        t.set_color("font_color", "StopDist", AMBER)

        t.set_type_variation("SignCaption", "Label")
        if f_led != null:
                t.set_font("font", "SignCaption", f_led)
        t.set_font_size("font_size", "SignCaption", 12)
        t.set_color("font_color", "SignCaption", STEEL)

        # Instrument cluster: the big speed readout + quiet stat rows.
        t.set_type_variation("ReadoutBig", "Label")
        if f_semi != null:
                t.set_font("font", "ReadoutBig", f_semi)
        t.set_font_size("font_size", "ReadoutBig", 56)
        t.set_color("font_color", "ReadoutBig", IVORY)

        t.set_type_variation("ReadoutUnit", "Label")
        if f_body != null:
                t.set_font("font", "ReadoutUnit", f_body)
        t.set_font_size("font_size", "ReadoutUnit", 12)
        t.set_color("font_color", "ReadoutUnit", STEEL)

        t.set_type_variation("StatLabel", "Label")
        if f_body != null:
                t.set_font("font", "StatLabel", f_body)
        t.set_font_size("font_size", "StatLabel", 12)
        t.set_color("font_color", "StatLabel", STEEL)

        t.set_type_variation("StatValue", "Label")
        if f_semi != null:
                t.set_font("font", "StatValue", f_semi)
        t.set_font_size("font_size", "StatValue", 16)
        t.set_color("font_color", "StatValue", IVORY)

        # Cash readout, top right.
        t.set_type_variation("CashLabel", "Label")
        if f_semi != null:
                t.set_font("font", "CashLabel", f_semi)
        t.set_font_size("font_size", "CashLabel", 20)
        t.set_color("font_color", "CashLabel", IVORY)
        t.set_stylebox("normal", "CashLabel", _bed(RUBBER, 14.0, 8.0, 14.0, 8.0))

        # Toast strip, bottom center - event readout in sign amber.
        t.set_type_variation("ToastLine", "Label")
        if f_led != null:
                t.set_font("font", "ToastLine", f_led)
        t.set_font_size("font_size", "ToastLine", 15)
        t.set_color("font_color", "ToastLine", AMBER)
        t.set_stylebox("normal", "ToastLine", _bed(RUBBER, 16.0, 8.0, 16.0, 8.0))

        # F3 debug overlay - a dev tool: deliberately plain.
        t.set_type_variation("DebugText", "Label")
        if f_cond != null:
                t.set_font("font", "DebugText", f_cond)
        t.set_font_size("font_size", "DebugText", 12)
        t.set_color("font_color", "DebugText", IVORY)
        t.set_stylebox("normal", "DebugText", _bed(Color(RUBBER, 0.86), 10.0, 8.0, 10.0, 8.0))

        # Controls legend, board bottom + drive-HUD hint.
        t.set_type_variation("Legend", "Label")
        if f_body != null:
                t.set_font("font", "Legend", f_body)
        t.set_font_size("font_size", "Legend", 12)
        t.set_color("font_color", "Legend", STEEL_D)

        # ---- the boards (PanelContainer) --------------------------------------
        var board := _bed(IVORY, 30.0, 26.0, 26.0, 30.0, 2, NAVY, 2)
        t.set_stylebox("panel", "PanelContainer", board)

        # Sign panel - the rubber bed the drive-HUD labels sit on.
        var sign := _bed(RUBBER, 16.0, 12.0, 16.0, 12.0)
        t.set_stylebox("panel", "SignPanel", sign)
        t.set_type_variation("SignPanel", "PanelContainer")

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
        var b_normal := _bed(Color.TRANSPARENT, 10.0, 7.0, 10.0, 7.0, 2, NAVY, 2)
        t.set_stylebox("normal", "Button", b_normal)
        var b_hover := _bed(NAVY, 10.0, 7.0, 10.0, 7.0, 2)
        t.set_stylebox("hover", "Button", b_hover)
        var b_press := _bed(NAVY_D, 10.0, 7.0, 10.0, 7.0, 2)
        t.set_stylebox("pressed", "Button", b_press)
        var b_dis := _bed(Color.TRANSPARENT, 10.0, 7.0, 10.0, 7.0, 2, STEEL, 2)
        t.set_stylebox("disabled", "Button", b_dis)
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
        var m_normal := _bed(Color.TRANSPARENT, 14.0, 9.0, 14.0, 9.0, 2, NAVY, 2)
        t.set_stylebox("normal", "LiveryButton", m_normal)
        var m_hover := _bed(NAVY, 14.0, 9.0, 14.0, 9.0, 2)
        t.set_stylebox("hover", "LiveryButton", m_hover)
        var m_press := _bed(NAVY_D, 14.0, 9.0, 14.0, 9.0, 2)
        t.set_stylebox("pressed", "LiveryButton", m_press)
        var m_dis := _bed(Color.TRANSPARENT, 14.0, 9.0, 14.0, 9.0, 2, STEEL, 2)
        t.set_stylebox("disabled", "LiveryButton", m_dis)

        # ---- LineEdit: the route-number plate look ----------------------------
        if f_body != null:
                t.set_font("font", "LineEdit", f_body)
        t.set_font_size("font_size", "LineEdit", 14)
        t.set_color("font_color", "LineEdit", NAVY)
        t.set_color("font_placeholder_color", "LineEdit", Color(STEEL_D, 0.68))
        t.set_color("caret_color", "LineEdit", NAVY)
        t.set_color("selection_color", "LineEdit", Color(AMBER, 0.35))
        var e_normal := _bed(Color.WHITE, 8.0, 6.0, 8.0, 6.0, 2, Color(NAVY, 0.45), 1)
        t.set_stylebox("normal", "LineEdit", e_normal)
        var e_focus := _bed(Color.WHITE, 8.0, 6.0, 8.0, 6.0, 2, AMBER, 2)
        t.set_stylebox("focus", "LineEdit", e_focus)

        # ---- HSlider: a signage-grade track + square navy grabber ------------
        var track := StyleBoxFlat.new()
        track.bg_color = Color(NAVY, 0.18)
        track.corner_radius_top_left = 1
        track.corner_radius_top_right = 1
        track.corner_radius_bottom_left = 1
        track.corner_radius_bottom_right = 1
        track.content_margin_top = 3.0
        track.content_margin_bottom = 3.0
        t.set_stylebox("slider", "HSlider", track)
        var fill := StyleBoxFlat.new()
        fill.bg_color = NAVY
        fill.content_margin_top = 3.0
        fill.content_margin_bottom = 3.0
        t.set_stylebox("grabber_area", "HSlider", fill)
        var fill_h := StyleBoxFlat.new()
        fill_h.bg_color = NAVY_D
        fill_h.content_margin_top = 3.0
        fill_h.content_margin_bottom = 3.0
        t.set_stylebox("grabber_area_highlight", "HSlider", fill_h)
        if f_body != null:
                t.set_font("font", "CheckBox", f_body)
                t.set_font("font", "CheckButton", f_body)
        t.set_font_size("font_size", "CheckBox", 14)
        t.set_font_size("font_size", "CheckButton", 14)
        t.set_color("font_color", "CheckBox", NAVY)
        t.set_color("font_color", "CheckButton", NAVY)

        # ---- separators: manifest hairlines -----------------------------------
        var hair := StyleBoxLine.new()
        hair.color = Color(NAVY, 0.14)
        hair.grow_begin = 0.0
        hair.grow_end = 0.0
        hair.thickness = 1.0
        t.set_stylebox("separator", "HSeparator", hair)
        var vsep := StyleBoxLine.new()
        vsep.color = Color(IVORY, 0.22)
        vsep.grow_begin = 0.0
        vsep.grow_end = 0.0
        vsep.thickness = 1.0
        t.set_stylebox("separator", "VSeparator", vsep)

        return t
