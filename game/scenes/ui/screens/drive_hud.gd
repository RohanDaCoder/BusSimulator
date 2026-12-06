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

        var sv := VBoxContainer.new()
        sv.add_theme_constant_override("separation", 3)
        sign.add_child(sv)

        var caption := Label.new()
        caption.theme_type_variation = "SignCaption"
        caption.text = "NEXT STOP"
        sv.add_child(caption)

        var row := HBoxContainer.new()
        row.add_theme_constant_override("separation", 12)
        sv.add_child(row)
        stop_name_label = Label.new()
        stop_name_label.name = "StopName"
        stop_name_label.theme_type_variation = "StopName"
        stop_name_label.custom_minimum_size = Vector2(240, 0)
        stop_name_label.text = ""
        row.add_child(stop_name_label)
        stop_dist_label = Label.new()
        stop_dist_label.name = "StopDist"
        stop_dist_label.theme_type_variation = "StopDist"
        stop_dist_label.custom_minimum_size = Vector2(82, 0)
        stop_dist_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        stop_dist_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
        stop_dist_label.size_flags_vertical = Control.SIZE_SHRINK_CENTER
        stop_dist_label.text = ""
        row.add_child(stop_dist_label)

        # the cash readout, top right
        cash_label = Label.new()
        cash_label.name = "Cash"
        cash_label.theme_type_variation = "CashLabel"
        cash_label.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
        cash_label.offset_right = -24.0
        cash_label.offset_top = 20.0
        cash_label.grow_horizontal = Control.GROW_DIRECTION_BEGIN
        cash_label.custom_minimum_size = Vector2(176, 0)
        cash_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        cash_label.text = ""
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

        var cv := VBoxContainer.new()
        cv.add_theme_constant_override("separation", 14)
        cluster.add_child(cv)

        var top_row := HBoxContainer.new()
        top_row.add_theme_constant_override("separation", 22)
        cv.add_child(top_row)

        var speed_col := VBoxContainer.new()
        speed_col.add_theme_constant_override("separation", 0)
        top_row.add_child(speed_col)
        speed_label = Label.new()
        speed_label.name = "Speed"
        speed_label.theme_type_variation = "ReadoutBig"
        speed_label.custom_minimum_size = Vector2(112, 0)
        speed_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
        speed_label.text = "0"
        speed_col.add_child(speed_label)
        var unit := Label.new()
        unit.theme_type_variation = "ReadoutUnit"
        unit.custom_minimum_size = Vector2(112, 0)
        unit.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
        unit.text = "km/h"
        speed_col.add_child(unit)

        var vsep := VSeparator.new()
        top_row.add_child(vsep)

        var stats := VBoxContainer.new()
        stats.add_theme_constant_override("separation", 6)
        top_row.add_child(stats)
        passengers_value = _stat_row(stats, "Passengers")
        crashes_value = _stat_row(stats, "Crashes")
        distance_value = _stat_row(stats, "Distance")

        # the fuel gauge: a segmented LED bar
        var fuel_row := HBoxContainer.new()
        fuel_row.add_theme_constant_override("separation", 10)
        cv.add_child(fuel_row)
        var fuel_cap := Label.new()
        fuel_cap.theme_type_variation = "StatLabel"
        fuel_cap.text = "Fuel"
        fuel_row.add_child(fuel_cap)
        fuel_gauge = FuelGauge.new()
        fuel_gauge.fill_color = UiTheme.IVORY
        fuel_gauge.low_color = UiTheme.CRIMSON
        fuel_gauge.track_color = Color(UiTheme.STEEL, 0.28)
        fuel_row.add_child(fuel_gauge)
        fuel_pct = Label.new()
        fuel_pct.name = "FuelPct"
        fuel_pct.theme_type_variation = "StatValue"
        fuel_pct.custom_minimum_size = Vector2(48, 0)
        fuel_pct.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        fuel_pct.text = "100%"
        fuel_row.add_child(fuel_pct)

        # the controls hint, bottom right - fades out early in the run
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


func _stat_row(parent: VBoxContainer, caption: String) -> Label:
        var row := HBoxContainer.new()
        row.add_theme_constant_override("separation", 10)
        parent.add_child(row)
        var lab := Label.new()
        lab.theme_type_variation = "StatLabel"
        lab.text = caption
        lab.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        row.add_child(lab)
        var val := Label.new()
        val.theme_type_variation = "StatValue"
        val.custom_minimum_size = Vector2(64, 0)
        val.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        val.text = "0"
        row.add_child(val)
        return val


# ---------------------------------------------------------------------------
# per-frame updates (change-gated)
# ---------------------------------------------------------------------------

func _update() -> void:
        var bus = world.bus
        _set_label(speed_label, str(int(bus.kmh())))
        _set_label(cash_label, Game.fmt_money(bus.money))
        _set_label(passengers_value, str(bus.passengers))
        _set_label(crashes_value, str(bus.crashes))
        _set_label(distance_value, _fmt_km(bus.distance))

        fuel_gauge.set_fuel(bus.fuel, bus.fuel < 25.0)
        _set_label(fuel_pct, "%d%%" % int(bus.fuel))
        var low: bool = bus.fuel < 25.0
        if low != _fuel_low:
                _fuel_low = low
                fuel_pct.add_theme_color_override("font_color", UiTheme.AMBER if low else UiTheme.IVORY)

        # route guidance: the next stop's name + distance, or the run's state
        if bus.dwell > 0.0:
                _set_route("Boarding passengers…", true)
                _set_label(stop_dist_label, "")
        elif bus.current_target >= 0:
                var zone: Dictionary = world.stops[bus.current_target]
                var dx: float = (zone["pos"] as Vector3).x - bus.global_position.x
                var dz: float = (zone["pos"] as Vector3).z - bus.global_position.z
                var d := int(round(sqrt(dx * dx + dz * dz)))
                _set_route(Game.pack.stop_name(bus.current_target), false)
                _set_label(stop_dist_label, _fmt_dist(d) if d >= 20 else "")
        else:
                # no target resolved yet (spawn flash) - the route-complete
                # toast comes from the world, the sign just idles
                _set_route("NO ACTIVE STOP", true)
                _set_label(stop_dist_label, "")


func _set_route(text: String, dwell: bool) -> void:
        if stop_name_label.text != text or _route_dwell != dwell:
                stop_name_label.text = text
                _route_dwell = dwell
                stop_name_label.add_theme_color_override("font_color",
                                UiTheme.AMBER if dwell else UiTheme.IVORY)


func _set_label(l: Label, text: String) -> void:
        if l.text != text:
                l.text = text


## 412 -> "412 m"; 1420 -> "1.4 km" (English decimal point).
func _fmt_dist(d: int) -> String:
        if d < 1000:
                return "%d m" % d
        return "%.1f km" % (float(d) / 1000.0)


## 874.2 -> "874 m"; 1530.0 -> "1.5 km".
func _fmt_km(m: float) -> String:
        if m < 1000.0:
                return "%d m" % int(m)
        return "%.1f km" % (m / 1000.0)
