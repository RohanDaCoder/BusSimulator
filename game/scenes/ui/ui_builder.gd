extends RefCounted
## The UI construction vocabulary — the ONE place the repeated widget builds
## live (every screen used to carry its own copies of _menu_button,
## _caption, _rule, _spacer, the overlay-board skeleton...). The screens
## keep their LAYOUT decisions (anchors, min sizes, alignment, focus — see
## the design rules in ui_theme.gd's header and AGENTS.md §3b); this module
## is only the CONSTRUCTION of the standard pieces.
##
## Usage (a screen preloads it like the theme):
##   const UiBuilder := preload("res://scenes/ui/ui_builder.gd")
##   var vb := UiBuilder.board(self, "LOAD CONTENT", 640, 0.45)
##   UiBuilder.menu_button(vb, "Load Content…")
##
## Every builder adds the child itself and returns it, so call sites stay
## one line per widget. Nothing here sets fonts or colors — that is the
## Theme's job through type variations (ui_theme.gd).

const UiTheme := preload("res://scenes/ui/ui_theme.gd")


# ---------------------------------------------------------------- containers

## A VBox with an explicit separation (the game's stacked layouts are all
## zero- or few-pixel separations; the default 4 is never what we want).
static func vcol(parent: Node, sep: int = 0) -> VBoxContainer:
	var vb := VBoxContainer.new()
	vb.add_theme_constant_override("separation", sep)
	parent.add_child(vb)
	return vb


## An HBox with an explicit separation (label+control rows).
static func row(parent: Node, sep: int = 8) -> HBoxContainer:
	var hb := HBoxContainer.new()
	hb.add_theme_constant_override("separation", sep)
	parent.add_child(hb)
	return hb


## A fixed-height (or expanding) empty — vertical breathing room in a VBox.
## Never receives the mouse.
static func spacer(parent: Node, min_height: float = 0.0, expand := false) -> Control:
	var s := Control.new()
	s.mouse_filter = Control.MOUSE_FILTER_IGNORE
	s.custom_minimum_size = Vector2(0, min_height)
	if expand:
		s.size_flags_vertical = Control.SIZE_EXPAND_FILL
	parent.add_child(s)
	return s


## A manifest hairline rule. Never receives the mouse.
static func rule(parent: Node) -> HSeparator:
	var hair := HSeparator.new()
	hair.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(hair)
	return hair


# -------------------------------------------------------------------- labels

## A themed label (text + type variation, plus the optional node name the
## rect probe and the Remote tree read). Layout flags stay at the call
## site — they differ per screen.
static func label(parent: Node, text: String, variation := "", node_name := "") -> Label:
	var lab := Label.new()
	if node_name != "":
		lab.name = node_name
	if variation != "":
		lab.theme_type_variation = variation
	lab.text = text
	parent.add_child(lab)
	return lab


## A section caption inside a board (LOAD FROM FILE, AUDIO, ...).
static func caption(parent: Node, text: String) -> Label:
	return label(parent, text, "SectionLabel")


## The left side of a label+control row: text that takes the width (with an
## optional type variation — ManifestLabel / StatLabel / plain).
static func field_label(parent: Node, text: String, variation := "") -> Label:
	var lab := label(parent, text, variation)
	lab.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	return lab


## The right side of a row: a right-aligned value label with a fixed
## minimum width (tabular-figure readouts must not jitter the row).
## `overrun` = single-line ellipsis — NEVER combine it with autowrap on the
## same label (see AGENTS.md §3b: the pair lays out zero lines and paints
## nothing).
static func value_label(parent: Node, variation: String, min_w: float, overrun := false) -> Label:
	var lab := label(parent, "", variation)
	lab.custom_minimum_size = Vector2(min_w, 0)
	lab.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	if overrun:
		lab.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	return lab


# ------------------------------------------------------------------- buttons

## A plain button (Browse…, Load pack, Download, Back).
static func button(parent: Node, text: String) -> Button:
	var b := Button.new()
	b.text = text
	parent.add_child(b)
	return b


## A menu entry button — the livery vernacular of the stacked menus on the
## title board and the pause board (LiveryButton, left-aligned, focusable,
## full width).
static func menu_button(parent: Node, text: String) -> Button:
	var b := Button.new()
	b.theme_type_variation = "LiveryButton"
	b.text = text
	b.alignment = HORIZONTAL_ALIGNMENT_LEFT
	b.focus_mode = Control.FOCUS_ALL
	b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	parent.add_child(b)
	return b


## The board's Back button (returns to whatever is underneath).
static func back_button(parent: Node, on_back: Callable) -> Button:
	var b := button(parent, "Back")
	b.pressed.connect(func() -> void: on_back.call())
	return b


# ---------------------------------------------------------------- the boards

## The overlay-board skeleton every modal screen is built on:
## a dim over the world, a centered board panel, a title and a hairline —
## returns the board's VBox so the screen appends its content (and its
## Back button). `screen` is the fullscreen Control the board lives in.
static func board(screen: Control, title: String, width: float, dim_alpha := 0.55) -> VBoxContainer:
	var dim := ColorRect.new()
	dim.name = "Dim"
	dim.color = Color(UiTheme.RUBBER, dim_alpha)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	screen.add_child(dim)

	var host := CenterContainer.new()
	host.name = "BoardHost"
	host.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	screen.add_child(host)

	var bd := PanelContainer.new()
	bd.name = "Board"
	bd.custom_minimum_size = Vector2(width, 0)
	host.add_child(bd)

	var vb := vcol(bd, 10)
	label(vb, title, "PanelTitle", "Title")
	rule(vb)
	return vb


## A painted stripe down the board's left edge (the livery: crimson over
## navy). Never receives the mouse.
static func edge_stripe(parent: Control, color: Color, offset_left: float, offset_right: float) -> ColorRect:
	var stripe := ColorRect.new()
	stripe.color = color
	stripe.mouse_filter = Control.MOUSE_FILTER_IGNORE
	stripe.anchor_left = 0.0
	stripe.anchor_right = 0.0
	stripe.anchor_top = 0.0
	stripe.anchor_bottom = 1.0
	stripe.offset_left = offset_left
	stripe.offset_right = offset_right
	stripe.offset_top = 18.0
	stripe.offset_bottom = -18.0
	parent.add_child(stripe)
	return stripe


# ------------------------------------------------------------------ updating

## Change-gated text: only touches the label when the value really changed,
## so a per-frame readout never relayouts (every screen used to carry its
## own copy of this guard).
static func set_text(l: Label, text: String) -> void:
	if l.text != text:
		l.text = text
