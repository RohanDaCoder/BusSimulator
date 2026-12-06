extends CanvasLayer
## HUD + menu + toasts + debug overlay. Port of src/hud.rs + the web menu
## (upload/URL became the in-menu loader - desktop has no browser).

var world: Node3D = null  # set by main.gd

var menu_panel: CenterContainer
var menu_info: Label
var menu_enter: Label
var path_edit: LineEdit
var url_edit: LineEdit
var file_dialog: FileDialog

var route_label: Label
var money_label: Label
var speed_label: Label
var info_label: Label
var toast_label: Label
var debug_label: Label

var _toast_text := ""
var _toast_time := 0.0
var _last_toast_time := 0.0


func _ready() -> void:
	layer = 10
	_build_menu()
	_build_drive_hud()
	_build_debug_overlay()


func _process(dt: float) -> void:
	var driving := Game.state == Game.State.DRIVE and world != null and world.bus != null
	menu_panel.visible = Game.state == Game.State.MENU
	route_label.visible = driving
	money_label.visible = driving
	speed_label.visible = driving
	info_label.visible = driving
	if driving:
		_update_drive_hud()
	# toast timer
	if _toast_time > 0.0:
		_toast_time -= dt
		if _toast_time <= 0.0:
			_toast_text = ""
	toast_label.visible = _toast_text != ""
	toast_label.text = _toast_text
	# debug overlay
	debug_label.visible = Debug.overlay_visible
	if Debug.overlay_visible:
		debug_label.text = _debug_text()


# ---------------------------------------------------------------------------
# menu
# ---------------------------------------------------------------------------

func refresh_menu() -> void:
	if menu_info == null:
		return
	if Game.pack == null:
		menu_info.text = "no asset pack loaded - the engine ships no content.\n" \
				+ "Build your .bspk from YOUR OWN XAPK with tools/bussid_pack.py\n" \
				+ "and load it below (path or URL), or start the game with\n" \
				+ "godot --bspack=/path/to/pack.bspk"
		menu_enter.visible = false
		return
	var p = Game.pack
	var line := "PACK LOADED: %s - %s" % [str(p.manifest.get("name", "?")), p.bus_name()]
	if not p.has_bus:
		line = "%s\npack loaded but has NO BUS - rebuild it with tools/bussid_pack.py" % line
	elif not p.has_scene():
		line = "%s\npack loaded but has NO MAP SCENE - rebuild it with tools/bussid_pack.py 0.5+" % line
	else:
		var instances: Array = p.map.get("instances", [])
		var haltes: Array = p.map.get("haltes", [])
		var spbu: Array = p.map.get("spbu", [])
		line = "%s\n%d instances, %d halte, %d SPBU, map '%s'" % [line, instances.size(), haltes.size(), spbu.size(), p.map_name()]
	menu_info.text = line
	menu_enter.visible = p.can_drive()


func _build_menu() -> void:
	menu_panel = CenterContainer.new()
	menu_panel.name = "Menu"
	menu_panel.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(menu_panel)

	var box := PanelContainer.new()
	menu_panel.add_child(box)

	var theme_style := StyleBoxFlat.new()
	theme_style.bg_color = Color(0.05, 0.08, 0.15, 0.82)
	theme_style.set_corner_radius_all(12)
	theme_style.set_content_margin_all(28)
	box.add_theme_stylebox_override("panel", theme_style)

	var vbox := VBoxContainer.new()
	vbox.add_theme_constant_override("separation", 10)
	box.add_child(vbox)

	var title := _label("BUS SIMULATOR - ENGINE", 34)
	vbox.add_child(title)
	var subtitle := _label("INDONESIA - reVC-style engine (Godot)", 15)
	subtitle.add_theme_color_override("font_color", Color(0.75, 0.8, 0.9))
	vbox.add_child(subtitle)

	menu_info = _label("checking asset pack...", 15)
	menu_info.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	menu_info.custom_minimum_size = Vector2(620, 74)
	vbox.add_child(menu_info)

	# loader: path row
	path_edit = LineEdit.new()
	path_edit.placeholder_text = "path to your .bspk"
	path_edit.custom_minimum_size = Vector2(430, 0)
	path_edit.text_submitted.connect(func(_t: String) -> void: _load_from_fields())
	var browse := Button.new()
	browse.text = "Browse..."
	browse.pressed.connect(_open_file_dialog)
	var load_btn := Button.new()
	load_btn.text = "Load pack"
	load_btn.pressed.connect(_load_from_fields)
	var row1 := HBoxContainer.new()
	row1.add_theme_constant_override("separation", 8)
	row1.add_child(path_edit)
	row1.add_child(browse)
	row1.add_child(load_btn)
	vbox.add_child(row1)

	# loader: URL row (desktop downloads it directly - no CORS)
	url_edit = LineEdit.new()
	url_edit.placeholder_text = "https://.../pack.bspk  (or launch with --url=)"
	url_edit.custom_minimum_size = Vector2(430, 0)
	url_edit.text_submitted.connect(func(_t: String) -> void: _load_from_fields())
	var load_url := Button.new()
	load_url.text = "Load URL"
	load_url.pressed.connect(_load_from_fields)
	var row2 := HBoxContainer.new()
	row2.add_theme_constant_override("separation", 8)
	row2.add_child(url_edit)
	row2.add_child(load_url)
	vbox.add_child(row2)

	menu_enter = _label("PRESS ENTER TO DRIVE", 22)
	menu_enter.add_theme_color_override("font_color", Color(1.0, 0.9, 0.4))
	vbox.add_child(menu_enter)

	var controls1 := _label("W/S/A/D or arrows - drive  |  SPACE handbrake  |  H horn", 13)
	controls1.add_theme_color_override("font_color", Color(0.8, 0.85, 0.95))
	vbox.add_child(controls1)
	var controls2 := _label("C camera  |  R back to road  |  M mute  |  F3 debug  |  ESC menu", 13)
	controls2.add_theme_color_override("font_color", Color(0.8, 0.85, 0.95))
	vbox.add_child(controls2)

	file_dialog = FileDialog.new()
	file_dialog.file_mode = FileDialog.FILE_MODE_OPEN_FILE
	file_dialog.access = FileDialog.ACCESS_FILESYSTEM
	file_dialog.filters = PackedStringArray(["*.bspk ; BusSim asset pack"])
	file_dialog.file_selected.connect(func(path: String) -> void:
		path_edit.text = path
		_load_from_fields())
	add_child(file_dialog)


func _open_file_dialog() -> void:
	file_dialog.popup_centered_ratio(0.6)


func _load_from_fields() -> void:
	if url_edit.text.strip_edges() != "":
		Game._download_pack(url_edit.text.strip_edges())
		url_edit.text = ""
		return
	var path := path_edit.text.strip_edges()
	if path == "":
		return
	if Game.load_pack_path(path):
		refresh_menu()


# ---------------------------------------------------------------------------
# drive HUD
# ---------------------------------------------------------------------------

func _build_drive_hud() -> void:
	route_label = _label("", 17, Control.PRESET_TOP_LEFT, Vector2(20, 16))
	add_child(route_label)

	money_label = _label("", 21, Control.PRESET_TOP_RIGHT, Vector2(-20, 16))
	add_child(money_label)

	speed_label = _label("", 54, Control.PRESET_BOTTOM_LEFT, Vector2(24, -70))
	add_child(speed_label)

	info_label = _label("", 16, Control.PRESET_BOTTOM_LEFT, Vector2(26, -18))
	add_child(info_label)

	toast_label = _label("", 19, Control.PRESET_CENTER_BOTTOM, Vector2(0, -120))
	add_child(toast_label)


func _update_drive_hud() -> void:
	var bus = world.bus
	speed_label.text = "%d km/h" % int(bus.kmh())
	money_label.text = "Rp %d" % bus.money
	info_label.text = "fuel %d%%   passengers %d   crashes %d" % [int(bus.fuel), bus.passengers, bus.crashes]
	if bus.dwell > 0.0:
		route_label.text = "Menunggu penumpang naik..."
	elif bus.current_target >= 0:
		var zone: Dictionary = world.haltes[bus.current_target]
		var dx: float = zone["pos"].x - bus.global_position.x
		var dz: float = zone["pos"].z - bus.global_position.z
		var d := int(round(sqrt(dx * dx + dz * dz)))
		var halt_name: String = Game.pack.halte_name(bus.current_target)
		if d >= 20:
			route_label.text = "Next: %s - %d m" % [halt_name, d]
		else:
			route_label.text = "Next: %s" % halt_name
	else:
		route_label.text = "Semua halte terlayani"


func show_toast(text: String) -> void:
	_toast_text = text
	_toast_time = 3.5


# ---------------------------------------------------------------------------
# debug overlay (F3)
# ---------------------------------------------------------------------------

func _build_debug_overlay() -> void:
	debug_label = _label("", 13, Control.PRESET_TOP_LEFT, Vector2(20, 52))
	debug_label.visible = false
	add_child(debug_label)


func _debug_text() -> String:
	var t := "BUS SIM DEBUG  (F3 overlay - F4 log - --debug)\n"
	var keys := Debug.stats.keys()
	keys.sort()
	for k: String in keys:
		t += "%s: %s\n" % [k, str(Debug.stats[k])]
	if Debug.enabled:
		var lines := Debug.recent_lines()
		if not lines.is_empty():
			t += "recent log:\n"
			var from := maxi(lines.size() - 12, 0)
			for i in range(from, lines.size()):
				t += "[%6.1fs] %s\n" % [float(lines[i]["t"]), lines[i]["msg"]]
	return t


func _label(text: String, size: int, preset: int = -1, offset: Vector2 = Vector2.ZERO) -> Label:
	var l := Label.new()
	l.text = text
	l.add_theme_font_size_override("font_size", size)
	l.add_theme_color_override("font_color", Color.WHITE)
	l.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.85))
	l.add_theme_constant_override("outline_size", 4)
	if preset >= 0:
		l.set_anchors_and_offsets_preset(preset)
		if preset == Control.PRESET_TOP_RIGHT or preset == Control.PRESET_CENTER_BOTTOM:
			l.grow_horizontal = Control.GROW_DIRECTION_BEGIN
		l.position = offset if offset != Vector2.ZERO else l.position
		if offset != Vector2.ZERO:
			if preset == Control.PRESET_TOP_LEFT:
				l.offset_left = offset.x
				l.offset_top = offset.y
			elif preset == Control.PRESET_TOP_RIGHT:
				l.offset_right = offset.x
				l.offset_top = offset.y
			elif preset == Control.PRESET_BOTTOM_LEFT:
				l.offset_left = offset.x
				l.offset_bottom = offset.y
			elif preset == Control.PRESET_CENTER_BOTTOM:
				l.offset_left = offset.x
				l.offset_bottom = offset.y
	return l
