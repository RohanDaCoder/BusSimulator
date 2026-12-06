extends Control
## The drive HUD: the driver's signage, hung on the screen edges.
##   top left     the destination sign - NEXT STOP, its name and distance
##   top right    the cash readout
##   bottom left  the instrument cluster - speed + km/h, passengers /
##                crashes / distance, the segmented fuel gauge
##   bottom right the controls hint, which fades away after the first
##                seconds of the run (a driver does not need it forever)
##
## Readouts use the baked-tabular Saira figures (nothing jitters) and
## change-gated text (nothing relayouts unless the value really changed).

const UiTheme := preload("res://scenes/ui/ui_theme.gd")
const UiBuilder := preload("res://scenes/ui/ui_builder.gd")


## A 12-segment LED fuel bar - the gauge vernacular of a real bus dashboard
## (Godot's ProgressBar is a smooth web-app bar and reads as one).
class FuelGauge extends Control:
	var fraction := 1.0
	var low := false
	var fill_color := Color.WHITE
	var low_color := Color.RED
	var track_color := Color(0.3, 0.34, 0.4)
	const SEGMENTS := 12
	var _last_key := -1

	func _init() -> void:
		custom_minimum_size = Vector2(152, 12)
		mouse_filter = Control.MOUSE_FILTER_IGNORE

	func set_fuel(value: float, is_low: bool) -> void:
		fraction = clampf(value / 100.0, 0.0, 1.0)
		low = is_low
		var key := int(round(fraction * SEGMENTS)) * 2 + (1 if low else 0)
		if key != _last_key:
			_last_key = key
			queue_redraw()

	func _draw() -> void:
		var gap := 2.0
		var seg_w: float = (size.x - gap * (SEGMENTS - 1)) / SEGMENTS
		var lit := int(round(fraction * SEGMENTS))
		var on := low_color if low else fill_color
		for i in SEGMENTS:
			var x0: float = i * (seg_w + gap)
			draw_rect(Rect2(x0, 0.0, seg_w, size.y), on if i < lit else track_color)


## set by ui.gd - the live world (null while no pack is loaded)
var world: Node3D = null

var stop_name_label: Label
var stop_dist_label: Label
var cash_label: Label
var speed_label: Label
var passengers_value: Label
var crashes_value: Label
var distance_value: Label
var fuel_gauge: FuelGauge
var fuel_pct: Label
var hint_label: Label

var _fuel_low := false
var _route_dwell := false
var _hint_time := 0.0


func _init() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _ready() -> void:
	_build()


func _process(dt: float) -> void:
	if world == null or world.bus == null:
		return
	# the controls hint fades out a few seconds into every run (frozen
	# while paused - it is a live-run affordance)
	if not get_tree().paused:
		if _hint_time > 0.0 and hint_label.visible:
			_hint_time -= dt
			var a: float = clampf(_hint_time / 2.0, 0.0, 1.0)
			hint_label.modulate.a = a
			if _hint_time <= 0.0:
				hint_label.visible = false
	# the readouts are change-gated, so this stays inert while the world
	# is frozen - but a HUD paused before its first tick still fills in
	_update()


## A run started: restart the hint timer.
func entered_drive() -> void:
	_hint_time = 12.0
	hint_label.visible = true
	hint_label.modulate.a = 1.0


# ---------------------------------------------------------------------------
# build
# ---------------------------------------------------------------------------

func _build() -> void:
	# the destination sign, top left
	var sign := PanelContainer.new()
	sign.name = "NextStop"
	sign.theme_type_variation = "SignPanel"
	sign.set_anchors_and_offsets_preset(Control.PRESET_TOP_LEFT)
	sign.offset_left = 24.0
	sign.offset_top = 20.0
	add_child(sign)

	var sv := UiBuilder.vcol(sign, 3)
	UiBuilder.label(sv, "NEXT STOP", "SignCaption")

	var route := UiBuilder.row(sv, 12)
	stop_name_label = UiBuilder.label(route, "", "StopName", "StopName")
	stop_name_label.custom_minimum_size = Vector2(240, 0)
	stop_dist_label = UiBuilder.label(route, "", "StopDist", "StopDist")
	stop_dist_label.custom_minimum_size = Vector2(82, 0)
	stop_dist_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	stop_dist_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	stop_dist_label.size_flags_vertical = Control.SIZE_SHRINK_CENTER

	# the cash readout, top right (an anchored widget: configure fully
	# BEFORE add_child - setting the preset after joining the tree shifts
	# the laid-out rect by a few px; see the probe note in AGENTS.md §3b)
	cash_label = Label.new()
	cash_label.name = "Cash"
	cash_label.theme_type_variation = "CashLabel"
	cash_label.text = ""
	cash_label.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	cash_label.offset_right = -24.0
	cash_label.offset_top = 20.0
	cash_label.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	cash_label.custom_minimum_size = Vector2(176, 0)
	cash_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	add_child(cash_label)

	# the instrument cluster, bottom left
	var cluster := PanelContainer.new()
	cluster.name = "Cluster"
	cluster.theme_type_variation = "SignPanel"
	cluster.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_LEFT)
	cluster.grow_vertical = Control.GROW_DIRECTION_BEGIN
	cluster.offset_left = 24.0
	cluster.offset_bottom = -24.0
	add_child(cluster)

	var cv := UiBuilder.vcol(cluster, 14)
	var top_row := UiBuilder.row(cv, 22)

	# the speed column: big readout + unit
	var speed_col := UiBuilder.vcol(top_row, 0)
	speed_label = UiBuilder.label(speed_col, "0", "ReadoutBig", "Speed")
	speed_label.custom_minimum_size = Vector2(112, 0)
	speed_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	var unit := UiBuilder.label(speed_col, "km/h", "ReadoutUnit")
	unit.custom_minimum_size = Vector2(112, 0)
	unit.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER

	var vsep := VSeparator.new()
	top_row.add_child(vsep)

	var stats := UiBuilder.vcol(top_row, 6)
	passengers_value = _stat_row(stats, "Passengers")
	crashes_value = _stat_row(stats, "Crashes")
	distance_value = _stat_row(stats, "Distance")

	# the fuel gauge: a segmented LED bar
	var fuel_row := UiBuilder.row(cv, 10)
	UiBuilder.label(fuel_row, "Fuel", "StatLabel")
	fuel_gauge = FuelGauge.new()
	fuel_gauge.fill_color = UiTheme.IVORY
	fuel_gauge.low_color = UiTheme.CRIMSON
	fuel_gauge.track_color = Color(UiTheme.STEEL, 0.28)
	fuel_row.add_child(fuel_gauge)
	fuel_pct = UiBuilder.value_label(fuel_row, "StatValue", 48)
	fuel_pct.name = "FuelPct"
	fuel_pct.text = "100%"

	# the controls hint, bottom right - fades out early in the run
	# (anchored widget: configured before add_child, like the cash label)
	hint_label = Label.new()
	hint_label.name = "Hint"
	hint_label.theme_type_variation = "Legend"
	hint_label.add_theme_color_override("font_color", UiTheme.STEEL)
	hint_label.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_RIGHT)
	hint_label.offset_right = -24.0
	hint_label.offset_bottom = -26.0
	hint_label.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	hint_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	hint_label.text = "W/S drive   A/D steer   Space handbrake   H horn   C camera   R reset   Esc menu"
	hint_label.visible = false
	hint_label.modulate.a = 0.0
	add_child(hint_label)


## A quiet stat row: caption left, right-aligned tabular value right.
func _stat_row(parent: Node, caption: String) -> Label:
	var row := UiBuilder.row(parent, 10)
	UiBuilder.field_label(row, caption, "StatLabel")
	var val := UiBuilder.value_label(row, "StatValue", 64)
	val.text = "0"
	return val


# ---------------------------------------------------------------------------
# per-frame updates (change-gated)
# ---------------------------------------------------------------------------

func _update() -> void:
	var bus = world.bus
	UiBuilder.set_text(speed_label, str(int(bus.kmh())))
	UiBuilder.set_text(cash_label, Game.fmt_money(bus.money))
	UiBuilder.set_text(passengers_value, str(bus.passengers))
	UiBuilder.set_text(crashes_value, str(bus.crashes))
	UiBuilder.set_text(distance_value, Fmt.km(bus.distance))

	fuel_gauge.set_fuel(bus.fuel, bus.fuel < 25.0)
	UiBuilder.set_text(fuel_pct, "%d%%" % int(bus.fuel))
	var low: bool = bus.fuel < 25.0
	if low != _fuel_low:
		_fuel_low = low
		fuel_pct.add_theme_color_override("font_color", UiTheme.AMBER if low else UiTheme.IVORY)

	# route guidance: the next stop's name + distance, or the run's state
	if bus.dwell > 0.0:
		_set_route("Boarding passengers…", true)
		UiBuilder.set_text(stop_dist_label, "")
	elif bus.current_target >= 0:
		var zone: Dictionary = world.stops[bus.current_target]
		var dx: float = (zone["pos"] as Vector3).x - bus.global_position.x
		var dz: float = (zone["pos"] as Vector3).z - bus.global_position.z
		var d := int(round(sqrt(dx * dx + dz * dz)))
		_set_route(Game.pack.stop_name(bus.current_target), false)
		UiBuilder.set_text(stop_dist_label, Fmt.dist(d) if d >= 20 else "")
	else:
		# no target resolved yet (spawn flash) - the route-complete
		# toast comes from the world, the sign just idles
		_set_route("NO ACTIVE STOP", true)
		UiBuilder.set_text(stop_dist_label, "")


func _set_route(text: String, dwell: bool) -> void:
	if stop_name_label.text != text or _route_dwell != dwell:
		stop_name_label.text = text
		_route_dwell = dwell
		stop_name_label.add_theme_color_override("font_color",
				UiTheme.AMBER if dwell else UiTheme.IVORY)
