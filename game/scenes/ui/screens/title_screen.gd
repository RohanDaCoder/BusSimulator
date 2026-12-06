extends Control
## The title screen: the bus's front face hangs on the left edge of the
## screen - livery stripe, destination board with the roll sign, the ticket
## manifest of the loaded pack, and the menu itself (Drive / Load Content /
## Settings / Quit). The world behind it stays visible; the board never
## covers the depot.
##
## The screen is stateless otherwise: refresh() refills it from Game.pack,
## opened() (re)plays the roll sign and puts keyboard focus where the next
## action is - Drive when a pack can drive, Load Content when it cannot.

const UiTheme := preload("res://scenes/ui/ui_theme.gd")

signal drive_requested
signal load_requested
signal settings_requested
signal quit_requested

var led_label: Label
var drive_button: Button
var load_button: Button
var settings_button: Button
var quit_button: Button
var manifest_box: VBoxContainer
var manifest_rows: Array = []   # of Dictionary {label: Label, value: Label}
var warn_label: Label
var explainer_label: Label
var footer_label: Label

var _led_wrap: Control


func _init() -> void:
        set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        mouse_filter = Control.MOUSE_FILTER_PASS


func _ready() -> void:
        _build()


## The board, from the left edge in: the painted stripe, the pin, the face.
func _build() -> void:
        # the livery: a red stripe and a navy pin attached to the board's edge,
        # like the painted stripe down an intercity bus's flank
        var stripe_red := ColorRect.new()
        stripe_red.color = UiTheme.CRIMSON
        stripe_red.mouse_filter = Control.MOUSE_FILTER_IGNORE
        stripe_red.anchor_left = 0.0
        stripe_red.anchor_right = 0.0
        stripe_red.anchor_top = 0.0
        stripe_red.anchor_bottom = 1.0
        stripe_red.offset_left = 0.0
        stripe_red.offset_right = 10.0
        stripe_red.offset_top = 18.0
        stripe_red.offset_bottom = -18.0
        add_child(stripe_red)

        var stripe_pin := ColorRect.new()
        stripe_pin.color = UiTheme.NAVY
        stripe_pin.mouse_filter = Control.MOUSE_FILTER_IGNORE
        stripe_pin.anchor_left = 0.0
        stripe_pin.anchor_right = 0.0
        stripe_pin.anchor_top = 0.0
        stripe_pin.anchor_bottom = 1.0
        stripe_pin.offset_left = 10.0
        stripe_pin.offset_right = 15.0
        stripe_pin.offset_top = 18.0
        stripe_pin.offset_bottom = -18.0
        add_child(stripe_pin)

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
        add_child(board)

        var vb := VBoxContainer.new()
        vb.add_theme_constant_override("separation", 0)
        board.add_child(vb)

        var title := Label.new()
        title.name = "Title"
        title.theme_type_variation = "BoardTitle"
        title.text = "BUS SIMULATOR"
        vb.add_child(title)

        # the LED roll sign (clipped - the text rolls up into it from below)
        _led_wrap = Control.new()
        _led_wrap.name = "LedWrap"
        _led_wrap.clip_contents = true
        _led_wrap.mouse_filter = Control.MOUSE_FILTER_IGNORE
        _led_wrap.custom_minimum_size = Vector2(0, 40)
        vb.add_child(_led_wrap)
        led_label = Label.new()
        led_label.name = "Led"
        led_label.theme_type_variation = "LedStrip"
        led_label.text = "NO CONTENT LOADED"
        _led_wrap.add_child(led_label)

        _spacer(vb, 16, false)

        # the menu
        var menu := VBoxContainer.new()
        menu.name = "Menu"
        menu.add_theme_constant_override("separation", 8)
        vb.add_child(menu)
        drive_button = _menu_button(menu, "Drive")
        drive_button.tooltip_text = "Load a .bspk resource pack first"
        drive_button.pressed.connect(func() -> void: drive_requested.emit())
        load_button = _menu_button(menu, "Load Content…")
        load_button.pressed.connect(func() -> void: load_requested.emit())
        settings_button = _menu_button(menu, "Settings")
        settings_button.pressed.connect(func() -> void: settings_requested.emit())
        quit_button = _menu_button(menu, "Quit")
        quit_button.pressed.connect(func() -> void: quit_requested.emit())

        _spacer(vb, 20, true)

        # the ticket manifest of the loaded pack
        manifest_box = VBoxContainer.new()
        manifest_box.name = "Manifest"
        manifest_box.add_theme_constant_override("separation", 4)
        vb.add_child(manifest_box)
        for pair in [["Pack", ""], ["Bus", ""], ["Map", ""], ["Objects", ""], ["Stops", ""], ["Fuel stations", ""]]:
                if not manifest_rows.is_empty():
                        var hair := HSeparator.new()
                        hair.mouse_filter = Control.MOUSE_FILTER_IGNORE
                        manifest_box.add_child(hair)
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
                # one clean line: long pack names trim with an ellipsis (the full
                # name lives in the load toast + F3 overlay)
                val.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
                val.custom_minimum_size = Vector2(210, 0)
                row.add_child(val)
                manifest_box.add_child(row)
                manifest_rows.append({"label": lab, "value": val})

        warn_label = Label.new()
        warn_label.theme_type_variation = "WarnLine"
        warn_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        # min WIDTH bounds the wrap (a naked autowrap label can be laid out
        # at 1 px while its screen is hidden and explode to thousands of px
        # of minimum height - see AGENTS.md §3b)
        warn_label.custom_minimum_size = Vector2(380, 0)
        warn_label.visible = false
        vb.add_child(warn_label)

        explainer_label = Label.new()
        explainer_label.theme_type_variation = "Body"
        explainer_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        explainer_label.text = "The engine ships no content — no map, no bus, no sounds. " \
                        + "Build a .bspk resource pack from your own XAPK with tools/bussid_pack.py, " \
                        + "or load one from Load Content…"
        explainer_label.custom_minimum_size = Vector2(380, 84)
        vb.add_child(explainer_label)

        _spacer(vb, 16, true)

        footer_label = Label.new()
        footer_label.name = "Footer"
        footer_label.theme_type_variation = "Legend"
        footer_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
        vb.add_child(footer_label)

        refresh()


func _menu_button(parent: Node, text: String) -> Button:
        var b := Button.new()
        b.theme_type_variation = "LiveryButton"
        b.text = text
        b.alignment = HORIZONTAL_ALIGNMENT_LEFT
        b.focus_mode = Control.FOCUS_ALL
        b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        parent.add_child(b)
        return b


func _spacer(vb: VBoxContainer, min_height: float, expand: bool) -> Control:
        var s := Control.new()
        s.mouse_filter = Control.MOUSE_FILTER_IGNORE
        s.custom_minimum_size = Vector2(0, min_height)
        if expand:
                s.size_flags_vertical = Control.SIZE_EXPAND_FILL
        vb.add_child(s)
        return s


## Refill the board from the loaded pack (or explain the zero-content model).
func refresh() -> void:
        if drive_button == null:
                return
        var p = Game.pack
        var loaded := p != null
        manifest_box.visible = loaded
        explainer_label.visible = not loaded
        if loaded:
                _set_text(manifest_rows[0].value, str(p.manifest.get("name", "?")))
                var bus_name := str(p.bus_name())
                _set_text(manifest_rows[1].value, bus_name if bus_name != "" else "—")
                _set_text(manifest_rows[2].value, str(p.map_name()))
                var instances: int = (p.map.get("instances", []) as Array).size()
                var n_stops: int = (BspkPack.map_list(p.map, "stops", "haltes") as Array).size()
                var n_fuel: int = (BspkPack.map_list(p.map, "fuel_stations", "spbu") as Array).size()
                _set_text(manifest_rows[3].value, _fmt_int(instances))
                _set_text(manifest_rows[4].value, str(n_stops))
                _set_text(manifest_rows[5].value, str(n_fuel))
                if not p.has_bus:
                        warn_label.visible = true
                        _set_text(warn_label, "This pack has no bus — rebuild it with tools/bussid_pack.py.")
                elif not p.has_scene():
                        warn_label.visible = true
                        _set_text(warn_label, "This pack has no map — rebuild with bussid_pack.py 0.5 or newer.")
                else:
                        warn_label.visible = false
                _set_text(led_label, str(p.map_name()).to_upper())
        else:
                warn_label.visible = false
                _set_text(led_label, "NO CONTENT LOADED")

        var can := Game.can_drive()
        drive_button.disabled = not can
        footer_label.text = "v%s · Godot 4.7.2 · W/S/A/D drive · Esc menu" % Game.version()


## The screen became visible: roll the sign in, once per menu visit, and put
## focus where the next action is (Drive once a pack can drive - Enter then
## starts the run; Load Content while there is nothing to drive).
func opened() -> void:
        roll_led()
        refresh()
        var can := Game.can_drive()
        if can:
                drive_button.grab_focus()
        else:
                load_button.grab_focus()


## The signature moment: the roll sign rolls its text in.
func roll_led() -> void:
        if led_label == null:
                return
        led_label.position = Vector2(0, 40)
        var tw := create_tween()
        tw.tween_property(led_label, "position", Vector2.ZERO, 0.35) \
                        .set_trans(Tween.TRANS_CUBIC).set_ease(Tween.EASE_OUT)


## A pack-load failure from outside this screen (a --bspack= that failed at
## boot): show the reason persistently — the toast alone is too short-lived
## for a message the player may need to read twice.
func show_warning(text: String) -> void:
        if warn_label == null:
                return
        warn_label.text = text
        warn_label.visible = text != ""


func _set_text(l: Label, text: String) -> void:
        if l.text != text:
                l.text = text


## 8000 -> "8,000" (English thousands separator).
func _fmt_int(v: int) -> String:
        var s := str(v)
        var out := ""
        var count := 0
        for i in range(s.length() - 1, -1, -1):
                out = s[i] + out
                count += 1
                if count % 3 == 0 and i > 0:
                        out = "," + out
        return out
