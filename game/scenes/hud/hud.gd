extends CanvasLayer
## The game UI, rebuilt as the bus's own signage ("papan tujuan" - see
## ui_theme.gd for the tokens):
##
##   MENU  the bus's front face hangs on the left edge of the screen: the
##         livery stripe (red + blue pin), then the destination board - big
##         route name, the amber LED roll sign, the ticket manifest of the
##         loaded pack, the pack loader and the controls legend. The world
##         behind it stays visible - the menu never covers the depot.
##   DRIVE the driver's signage: the LED destination strip (top left), the
##         cash readout (top right), the instrument cluster (bottom left:
##         speed + km/jam, penumpang / tabrakan / jarak, fuel gauge), the
##         toast strip (bottom center) and the F3 debug panel (top right).
##
## Copy is Indonesian-first with quiet English clarifiers, like street
## signage. Readouts use km/jam, "Rp 50.000" (dot separators) and the
## baked-tabular Saira figures, so nothing jitters.
##
## Keyboard-first: while there is nothing to drive, the path field holds
## focus (typing a location is the next action); once a pack can drive,
## focus is released so Enter starts the bus. The signature moment is the
## LED roll sign rolling its text in once when the menu comes up - the only
## motion on the screen apart from toasts answering events.
##
## HUD updates are change-gated (_set_label) so text churn never relayouts
## the tree every frame.

const UiTheme := preload("res://scenes/hud/ui_theme.gd")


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

## set by main.gd - the live world (null while no pack is loaded)
var world: Node3D = null

# --- menu board ------------------------------------------------------------
var menu_root: Control
var led_label: Label
var manifest_vb: VBoxContainer
var manifest_rows: Array = []   # of Dictionary {label: Label, value: Label}
var warn_label: Label
var explainer_label: Label
var explainer_en: Label
var path_edit: LineEdit
var url_edit: LineEdit
var enter_strip: Label
var file_dialog: FileDialog
var _spacer_b: Control

# --- drive HUD -------------------------------------------------------------
var drive_root: Control
var tujuan_name: Label
var tujuan_dist: Label
var cash_label: Label
var speed_label: Label
var passengers_value: Label
var crashes_value: Label
var jarak_value: Label
var fuel_gauge: FuelGauge
var fuel_pct: Label

# --- toast + debug ---------------------------------------------------------
var toast_label: Label
var debug_label: Label

var _toast_text := ""
var _toast_time := 0.0
var _toast_tween: Tween = null
var _fuel_low := false
var _route_dwell := false


func _ready() -> void:
        layer = 10
        var root := Control.new()
        root.name = "Root"
        root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        root.mouse_filter = Control.MOUSE_FILTER_PASS
        root.theme = UiTheme.get_theme()
        add_child(root)

        _build_menu(root)
        _build_drive_hud(root)
        _build_toast(root)
        _build_debug(root)

        Game.state_changed.connect(_on_state_changed)
        Game.pack_changed.connect(refresh_menu)
        if Game.state == Game.State.MENU:
                _roll_led()
        refresh_menu()


# ---------------------------------------------------------------------------
# per-frame: visibility + change-gated text. Nothing relayouts unless the
# value actually changed.
# ---------------------------------------------------------------------------

func _process(dt: float) -> void:
        var driving: bool = Game.state == Game.State.DRIVE and world != null and world.bus != null
        menu_root.visible = Game.state == Game.State.MENU
        drive_root.visible = driving
        if driving:
                _update_drive_hud()
        # toast: hold, then fade out and clear
        if _toast_time > 0.0:
                _toast_time -= dt
                if _toast_time <= 0.0 and _toast_tween == null:
                        _toast_tween = create_tween()
                        _toast_tween.tween_property(toast_label, "modulate:a", 0.0, 0.4)
                        _toast_tween.tween_callback(func() -> void:
                                        _toast_text = ""
                                        _toast_tween = null)
        toast_label.visible = _toast_text != ""
        _set_label(toast_label, _toast_text)
        toast_label.modulate.a = 1.0 if _toast_time > 0.0 else toast_label.modulate.a
        # F3 debug overlay
        debug_label.visible = Debug.overlay_visible
        if Debug.overlay_visible:
                debug_label.text = _debug_text()


func show_toast(text: String) -> void:
        if _toast_tween != null:
                _toast_tween.kill()
                _toast_tween = null
        toast_label.modulate.a = 1.0
        _toast_text = text
        _toast_time = 3.2


# ---------------------------------------------------------------------------
# menu - the bus's front face on the left edge
# ---------------------------------------------------------------------------

func _build_menu(root: Control) -> void:
        menu_root = Control.new()
        menu_root.name = "Menu"
        menu_root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        root.add_child(menu_root)

        # the livery: a red stripe and a blue pin attached to the board's edge,
        # like the painted stripe down an intercity bus's flank
        var stripe_red := ColorRect.new()
        stripe_red.color = UiTheme.STRIP
        stripe_red.mouse_filter = Control.MOUSE_FILTER_IGNORE
        stripe_red.anchor_left = 0.0
        stripe_red.anchor_right = 0.0
        stripe_red.anchor_top = 0.0
        stripe_red.anchor_bottom = 1.0
        stripe_red.offset_left = 0.0
        stripe_red.offset_right = 10.0
        stripe_red.offset_top = 18.0
        stripe_red.offset_bottom = -18.0
        menu_root.add_child(stripe_red)

        var stripe_pin := ColorRect.new()
        stripe_pin.color = UiTheme.LAUT
        stripe_pin.mouse_filter = Control.MOUSE_FILTER_IGNORE
        stripe_pin.anchor_left = 0.0
        stripe_pin.anchor_right = 0.0
        stripe_pin.anchor_top = 0.0
        stripe_pin.anchor_bottom = 1.0
        stripe_pin.offset_left = 10.0
        stripe_pin.offset_right = 15.0
        stripe_pin.offset_top = 18.0
        stripe_pin.offset_bottom = -18.0
        menu_root.add_child(stripe_pin)

        var board := PanelContainer.new()
        board.name = "Board"
        board.anchor_left = 0.0
        board.anchor_right = 0.0
        board.anchor_top = 0.0
        board.anchor_bottom = 1.0
        board.offset_left = 15.0
        board.offset_top = 18.0
        board.offset_right = 485.0
        board.offset_bottom = -18.0
        board.custom_minimum_size = Vector2(470, 0)
        menu_root.add_child(board)

        var vb := VBoxContainer.new()
        vb.add_theme_constant_override("separation", 0)
        board.add_child(vb)

        var title := Label.new()
        title.name = "Title"
        title.theme_type_variation = "BoardTitle"
        title.text = "BUS SIMULATOR"
        vb.add_child(title)

        # the LED roll sign (clipped - the text rolls up into it from below)
        var led_wrap := Control.new()
        led_wrap.name = "LedWrap"
        led_wrap.clip_contents = true
        led_wrap.mouse_filter = Control.MOUSE_FILTER_IGNORE
        led_wrap.custom_minimum_size = Vector2(0, 40)
        vb.add_child(led_wrap)
        led_label = Label.new()
        led_label.name = "Led"
        led_label.theme_type_variation = "LedStrip"
        led_label.text = "INDONESIAN ROADS"
        led_wrap.add_child(led_label)

        _spacer(vb, 14, false)

        manifest_vb = VBoxContainer.new()
        manifest_vb.name = "Manifest"
        manifest_vb.add_theme_constant_override("separation", 4)
        vb.add_child(manifest_vb)
        for pair in [["Paket", ""], ["Bus", ""], ["Peta", ""], ["Objek", ""], ["Halte", ""], ["SPBU", ""]]:
                if not manifest_rows.is_empty():
                        var hair := HSeparator.new()
                        hair.mouse_filter = Control.MOUSE_FILTER_IGNORE
                        manifest_vb.add_child(hair)
                var row := HBoxContainer.new()
                row.add_theme_constant_override("separation", 8)
                var lab := Label.new()
                lab.theme_type_variation = "ManifestLabel"
                lab.text = pair[0]
                lab.size_flags_horizontal = Control.SIZE_EXPAND_FILL
                row.add_child(lab)
                var val := Label.new()
                val.theme_type_variation = "ManifestValue"
                val.text = pair[1]
                val.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
                # one clean line: long pack names trim with an ellipsis (the full name
                # lives in the load toast + F3 overlay) - a wrapped value broke the
                # manifest's right-aligned rhythm
                val.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
                val.custom_minimum_size = Vector2(210, 0)
                row.add_child(val)
                manifest_vb.add_child(row)
                manifest_rows.append({"label": lab, "value": val})

        warn_label = Label.new()
        warn_label.theme_type_variation = "WarnLine"
        warn_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        warn_label.visible = false
        vb.add_child(warn_label)

        explainer_label = Label.new()
        explainer_label.theme_type_variation = "Body"
        explainer_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        explainer_label.text = "Mesin ini jalan tanpa konten — tanpa peta, tanpa bus, tanpa suara. " \
                        + "Bangun paket .bspk dari XAPK milikmu sendiri dengan tools/bussid_pack.py, " \
                        + "lalu muat di sini."
        vb.add_child(explainer_label)

        explainer_en = Label.new()
        explainer_en.theme_type_variation = "BodyDim"
        explainer_en.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        explainer_en.text = "Nothing ships with the engine — build your .bspk pack from your own " \
                        + "XAPK with tools/bussid_pack.py, then load it here."
        vb.add_child(explainer_en)

        _spacer_b = _spacer(vb, 22, true)

        # the pack loader - separated from the manifest by a manifest hairline
        var loader := VBoxContainer.new()
        loader.add_theme_constant_override("separation", 8)
        vb.add_child(loader)
        var loader_rule := HSeparator.new()
        loader_rule.mouse_filter = Control.MOUSE_FILTER_IGNORE
        loader.add_child(loader_rule)

        path_edit = LineEdit.new()
        path_edit.placeholder_text = "Lokasi .bspk — Enter untuk memuat"
        path_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        path_edit.text_submitted.connect(func(_t: String) -> void: _load_from_fields())
        var browse := Button.new()
        browse.text = "Pilih file…"
        browse.pressed.connect(_open_file_dialog)
        var row1 := HBoxContainer.new()
        row1.add_theme_constant_override("separation", 8)
        row1.add_child(path_edit)
        row1.add_child(browse)
        loader.add_child(row1)

        url_edit = LineEdit.new()
        url_edit.placeholder_text = "URL paket .bspk"
        url_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        url_edit.text_submitted.connect(func(_t: String) -> void: _load_from_fields())
        var load_url := Button.new()
        load_url.text = "Muat dari URL"
        load_url.pressed.connect(_load_from_fields)
        var row2 := HBoxContainer.new()
        row2.add_theme_constant_override("separation", 8)
        row2.add_child(url_edit)
        row2.add_child(load_url)
        loader.add_child(row2)

        # the drive prompt - an LED strip like the ones on the sign
        enter_strip = Label.new()
        enter_strip.name = "EnterStrip"
        enter_strip.theme_type_variation = "LedBig"
        enter_strip.text = "TEKAN ENTER UNTUK NYETIR"
        enter_strip.visible = false
        vb.add_child(enter_strip)

        _spacer(vb, 0, true)

        var legend1 := Label.new()
        legend1.theme_type_variation = "Legend"
        legend1.text = "W A S D nyetir     Spasi rem tangan     H klakson"
        vb.add_child(legend1)
        var legend2 := Label.new()
        legend2.theme_type_variation = "Legend"
        legend2.text = "C kamera     R kembali ke jalan     M suara     F3 debug     Esc menu"
        vb.add_child(legend2)

        file_dialog = FileDialog.new()
        file_dialog.file_mode = FileDialog.FILE_MODE_OPEN_FILE
        file_dialog.access = FileDialog.ACCESS_FILESYSTEM
        file_dialog.filters = PackedStringArray(["*.bspk ; BusSim asset pack"])
        file_dialog.file_selected.connect(func(path: String) -> void:
                        path_edit.text = path
                        _load_from_fields())
        add_child(file_dialog)


func _spacer(vb: VBoxContainer, min_height: float, expand: bool) -> Control:
        var s := Control.new()
        s.mouse_filter = Control.MOUSE_FILTER_IGNORE
        s.custom_minimum_size = Vector2(0, min_height)
        if expand:
                s.size_flags_vertical = Control.SIZE_EXPAND_FILL
        vb.add_child(s)
        return s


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


## Fill the board from the loaded pack (or explain the zero-content model).
func refresh_menu() -> void:
        if menu_root == null:
                return
        var p = Game.pack
        var loaded := p != null
        manifest_vb.visible = loaded
        explainer_label.visible = not loaded
        explainer_en.visible = not loaded
        # loaded: the manifest fills the middle and the expanders spread the board
        # out; empty: the explainer sits close above the loader (a hollow waist
        # reads as broken, not as breathing room)
        if _spacer_b != null:
                if loaded:
                        _spacer_b.custom_minimum_size = Vector2(0, 0)
                        _spacer_b.size_flags_vertical = Control.SIZE_EXPAND_FILL
                else:
                        _spacer_b.custom_minimum_size = Vector2(0, 22)
                        _spacer_b.size_flags_vertical = 0
        if loaded:
                _set_label(manifest_rows[0].value, str(p.manifest.get("name", "?")))
                var bus_name := str(p.bus_name())
                _set_label(manifest_rows[1].value, bus_name if bus_name != "" else "—")
                _set_label(manifest_rows[2].value, str(p.map_name()))
                var instances: int = (p.map.get("instances", []) as Array).size()
                var n_haltes: int = (p.map.get("haltes", []) as Array).size()
                var n_spbu: int = (p.map.get("spbu", []) as Array).size()
                _set_label(manifest_rows[3].value, _fmt_id(instances))
                _set_label(manifest_rows[4].value, str(n_haltes))
                _set_label(manifest_rows[5].value, str(n_spbu))
                if not p.has_bus:
                        warn_label.visible = true
                        _set_label(warn_label, "Paket tanpa bus — bangun ulang dengan tools/bussid_pack.py.")
                elif not p.has_scene():
                        warn_label.visible = true
                        _set_label(warn_label, "Paket tanpa peta — bangun ulang dengan bussid_pack.py 0.5 ke atas.")
                else:
                        warn_label.visible = false
        else:
                warn_label.visible = false

        var can := Game.can_drive()
        enter_strip.visible = can
        # keyboard-first focus: with nothing to drive, the path field is the next
        # action; once the pack can drive, release focus so Enter starts the bus
        if Game.state == Game.State.MENU:
                var fo := get_viewport().gui_get_focus_owner()
                if can:
                        if fo == path_edit or fo == url_edit:
                                fo.release_focus()
                elif fo == null:
                        path_edit.grab_focus()


## The signature moment: the roll sign rolls its text in, once per menu.
func _roll_led() -> void:
        if led_label == null:
                return
        led_label.position = Vector2(0, 40)
        var tw := create_tween()
        tw.tween_property(led_label, "position", Vector2.ZERO, 0.35) \
                        .set_trans(Tween.TRANS_CUBIC).set_ease(Tween.EASE_OUT)


func _on_state_changed(_from: int, to: int) -> void:
        if to == Game.State.MENU:
                _roll_led()


# ---------------------------------------------------------------------------
# drive HUD - the driver's signage on the screen edges
# ---------------------------------------------------------------------------

func _build_drive_hud(root: Control) -> void:
        drive_root = Control.new()
        drive_root.name = "Drive"
        drive_root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        drive_root.mouse_filter = Control.MOUSE_FILTER_IGNORE
        root.add_child(drive_root)

        # the destination strip, top left
        var tujuan := PanelContainer.new()
        tujuan.name = "Tujuan"
        tujuan.theme_type_variation = "SignPanel"
        tujuan.set_anchors_and_offsets_preset(Control.PRESET_TOP_LEFT)
        tujuan.offset_left = 24.0
        tujuan.offset_top = 20.0
        drive_root.add_child(tujuan)

        var tv := VBoxContainer.new()
        tv.add_theme_constant_override("separation", 3)
        tujuan.add_child(tv)

        var caption := Label.new()
        caption.theme_type_variation = "SignCaption"
        caption.text = "TUJUAN"
        tv.add_child(caption)

        var trow := HBoxContainer.new()
        trow.add_theme_constant_override("separation", 12)
        tv.add_child(trow)
        tujuan_name = Label.new()
        tujuan_name.theme_type_variation = "TujuanName"
        tujuan_name.custom_minimum_size = Vector2(240, 0)
        tujuan_name.text = ""
        trow.add_child(tujuan_name)
        tujuan_dist = Label.new()
        tujuan_dist.theme_type_variation = "TujuanDist"
        tujuan_dist.custom_minimum_size = Vector2(82, 0)
        tujuan_dist.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        tujuan_dist.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
        tujuan_dist.size_flags_vertical = Control.SIZE_SHRINK_CENTER
        tujuan_dist.text = ""
        trow.add_child(tujuan_dist)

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
        cash_label.text = "Rp 0"
        drive_root.add_child(cash_label)

        # the instrument cluster, bottom left
        var cluster := PanelContainer.new()
        cluster.name = "Cluster"
        cluster.theme_type_variation = "SignPanel"
        cluster.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_LEFT)
        cluster.grow_vertical = Control.GROW_DIRECTION_BEGIN
        cluster.offset_left = 24.0
        cluster.offset_bottom = -24.0
        drive_root.add_child(cluster)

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
        speed_label.theme_type_variation = "ReadoutBig"
        speed_label.custom_minimum_size = Vector2(112, 0)
        speed_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
        speed_label.text = "0"
        speed_col.add_child(speed_label)
        var unit := Label.new()
        unit.theme_type_variation = "ReadoutUnit"
        unit.custom_minimum_size = Vector2(112, 0)
        unit.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
        unit.text = "km/jam"
        speed_col.add_child(unit)

        var vsep := VSeparator.new()
        top_row.add_child(vsep)

        var stats := VBoxContainer.new()
        stats.add_theme_constant_override("separation", 6)
        top_row.add_child(stats)
        passengers_value = _stat_row(stats, "Penumpang")
        crashes_value = _stat_row(stats, "Tabrakan")
        jarak_value = _stat_row(stats, "Jarak")

        # the fuel gauge: a segmented LED bar
        var fuel_row := HBoxContainer.new()
        fuel_row.add_theme_constant_override("separation", 10)
        cv.add_child(fuel_row)
        var fuel_cap := Label.new()
        fuel_cap.theme_type_variation = "StatLabel"
        fuel_cap.text = "Bbm"
        fuel_row.add_child(fuel_cap)
        fuel_gauge = FuelGauge.new()
        fuel_gauge.fill_color = UiTheme.BODI
        fuel_gauge.low_color = UiTheme.STRIP
        fuel_gauge.track_color = Color(UiTheme.ABU, 0.28)
        fuel_row.add_child(fuel_gauge)
        fuel_pct = Label.new()
        fuel_pct.theme_type_variation = "StatValue"
        fuel_pct.custom_minimum_size = Vector2(48, 0)
        fuel_pct.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        fuel_pct.text = "100%"
        fuel_row.add_child(fuel_pct)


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


func _update_drive_hud() -> void:
        var bus = world.bus
        _set_label(speed_label, str(int(bus.kmh())))
        _set_label(cash_label, Game.fmt_rp(bus.money))
        _set_label(passengers_value, str(bus.passengers))
        _set_label(crashes_value, str(bus.crashes))
        _set_label(jarak_value, _fmt_km(bus.distance))

        fuel_gauge.set_fuel(bus.fuel, bus.fuel < 25.0)
        _set_label(fuel_pct, "%d%%" % int(bus.fuel))
        var low: bool = bus.fuel < 25.0
        if low != _fuel_low:
                _fuel_low = low
                fuel_pct.add_theme_color_override("font_color", UiTheme.LED if low else UiTheme.BODI)

        # route guidance (parity with the old route label)
        if bus.dwell > 0.0:
                _set_route("Menunggu penumpang naik…", true)
        elif bus.current_target >= 0:
                var zone: Dictionary = world.haltes[bus.current_target]
                var dx: float = (zone["pos"] as Vector3).x - bus.global_position.x
                var dz: float = (zone["pos"] as Vector3).z - bus.global_position.z
                var d := int(round(sqrt(dx * dx + dz * dz)))
                var halt_name: String = Game.pack.halte_name(bus.current_target)
                if d >= 20:
                        _set_route(halt_name, false)
                        _set_label(tujuan_dist, _fmt_dist(d))
                else:
                        _set_route(halt_name, false)
                        _set_label(tujuan_dist, "")
        else:
                _set_route("Semua halte terlayani", false)
                _set_label(tujuan_dist, "")


func _set_route(text: String, dwell: bool) -> void:
        if tujuan_name.text != text or _route_dwell != dwell:
                tujuan_name.text = text
                _route_dwell = dwell
                tujuan_name.add_theme_color_override("font_color", UiTheme.LED if dwell else UiTheme.BODI)


# ---------------------------------------------------------------------------
# toast + debug
# ---------------------------------------------------------------------------

func _build_toast(root: Control) -> void:
        var host := HBoxContainer.new()
        host.name = "ToastHost"
        host.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_WIDE)
        host.offset_bottom = -26.0
        host.grow_vertical = Control.GROW_DIRECTION_BEGIN
        host.alignment = BoxContainer.ALIGNMENT_CENTER
        host.mouse_filter = Control.MOUSE_FILTER_IGNORE
        root.add_child(host)
        toast_label = Label.new()
        toast_label.name = "Toast"
        toast_label.theme_type_variation = "ToastLine"
        toast_label.text = ""
        toast_label.visible = false
        host.add_child(toast_label)


func _build_debug(root: Control) -> void:
        debug_label = Label.new()
        debug_label.name = "Debug"
        debug_label.theme_type_variation = "DebugText"
        debug_label.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
        debug_label.offset_right = -24.0
        debug_label.offset_top = 64.0
        debug_label.grow_horizontal = Control.GROW_DIRECTION_BEGIN
        debug_label.custom_minimum_size = Vector2(380, 0)
        debug_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_LEFT
        debug_label.visible = false
        root.add_child(debug_label)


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


# ---------------------------------------------------------------------------
# helpers
# ---------------------------------------------------------------------------

## Set a Label only when the text actually changed (keeps the tree inert).
func _set_label(l: Label, text: String) -> void:
        if l.text != text:
                l.text = text


func fonts_loaded() -> bool:
        return UiTheme.fonts_ok()


## 50000 -> "50.000" (Indonesian thousands separator).
func _fmt_id(v: int) -> String:
        var s := str(v)
        var out := ""
        var count := 0
        for i in range(s.length() - 1, -1, -1):
                out = s[i] + out
                count += 1
                if count % 3 == 0 and i > 0:
                        out = "." + out
        return out


## 214 -> "214 m"; 1420 -> "1,4 km" (Indonesian decimal comma).
func _fmt_dist(d: int) -> String:
        if d < 1000:
                return "%d m" % d
        return ("%.1f km" % (float(d) / 1000.0)).replace(".", ",")


## 874.2 -> "874 m"; 1530.0 -> "1,5 km".
func _fmt_km(m: float) -> String:
        if m < 1000.0:
                return "%d m" % int(m)
        return ("%.1f km" % (m / 1000.0)).replace(".", ",")
