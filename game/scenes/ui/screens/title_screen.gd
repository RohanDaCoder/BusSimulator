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
const UiBuilder := preload("res://scenes/ui/ui_builder.gd")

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
        UiBuilder.edge_stripe(self, UiTheme.CRIMSON, 0.0, 10.0)
        UiBuilder.edge_stripe(self, UiTheme.NAVY, 10.0, 15.0)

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

        var vb := UiBuilder.vcol(board, 0)
        UiBuilder.label(vb, "BUS SIMULATOR", "BoardTitle", "Title")

        # the LED roll sign (clipped - the text rolls up into it from below)
        _led_wrap = Control.new()
        _led_wrap.name = "LedWrap"
        _led_wrap.clip_contents = true
        _led_wrap.mouse_filter = Control.MOUSE_FILTER_IGNORE
        _led_wrap.custom_minimum_size = Vector2(0, 40)
        vb.add_child(_led_wrap)
        led_label = UiBuilder.label(_led_wrap, "NO CONTENT LOADED", "LedStrip", "Led")

        UiBuilder.spacer(vb, 16, false)

        # the menu
        var menu := UiBuilder.vcol(vb, 8)
        menu.name = "Menu"
        drive_button = UiBuilder.menu_button(menu, "Drive")
        drive_button.tooltip_text = "Load a .bspk resource pack first"
        drive_button.pressed.connect(func() -> void: drive_requested.emit())
        load_button = UiBuilder.menu_button(menu, "Load Content…")
        load_button.pressed.connect(func() -> void: load_requested.emit())
        settings_button = UiBuilder.menu_button(menu, "Settings")
        settings_button.pressed.connect(func() -> void: settings_requested.emit())
        quit_button = UiBuilder.menu_button(menu, "Quit")
        quit_button.pressed.connect(func() -> void: quit_requested.emit())

        UiBuilder.spacer(vb, 20, true)

        # the ticket manifest of the loaded pack
        manifest_box = UiBuilder.vcol(vb, 4)
        manifest_box.name = "Manifest"
        for pair in [["Pack", ""], ["Bus", ""], ["Map", ""], ["Objects", ""], ["Stops", ""], ["Fuel stations", ""]]:
                if not manifest_rows.is_empty():
                        UiBuilder.rule(manifest_box)
                var row := UiBuilder.row(manifest_box, 8)
                var lab := UiBuilder.field_label(row, pair[0], "ManifestLabel")
                var val := UiBuilder.value_label(row, "ManifestValue", 210, true)
                # one clean line: long pack names trim with an ellipsis (the full
                # name lives in the load toast + F3 overlay)
                manifest_rows.append({"label": lab, "value": val})

        warn_label = UiBuilder.label(vb, "", "WarnLine")
        warn_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        # min WIDTH bounds the wrap (a naked autowrap label can be laid out
        # at 1 px while its screen is hidden and explode to thousands of px
        # of minimum height - see AGENTS.md §3b)
        warn_label.custom_minimum_size = Vector2(380, 0)
        warn_label.visible = false

        explainer_label = UiBuilder.label(vb, "The engine ships no content — no map, no bus, no sounds. " \
                        + "Build a .bspk resource pack from your own XAPK with tools/bussid_pack.py, " \
                        + "or load one from Load Content…", "Body")
        explainer_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
        explainer_label.custom_minimum_size = Vector2(380, 84)

        UiBuilder.spacer(vb, 16, true)

        footer_label = UiBuilder.label(vb, "", "Legend", "Footer")
        footer_label.mouse_filter = Control.MOUSE_FILTER_IGNORE

        refresh()


## Refill the board from the loaded pack (or explain the zero-content model).
func refresh() -> void:
        if drive_button == null:
                return
        var p = Game.pack
        var loaded := p != null
        manifest_box.visible = loaded
        explainer_label.visible = not loaded
        if loaded:
                UiBuilder.set_text(manifest_rows[0].value, str(p.manifest.get("name", "?")))
                var bus_name := str(p.bus_name())
                UiBuilder.set_text(manifest_rows[1].value, bus_name if bus_name != "" else "—")
                UiBuilder.set_text(manifest_rows[2].value, str(p.map_name()))
                var instances: int = (p.map.get("instances", []) as Array).size()
                var n_stops: int = (BspkPack.map_list(p.map, "stops", "haltes") as Array).size()
                var n_fuel: int = (BspkPack.map_list(p.map, "fuel_stations", "spbu") as Array).size()
                UiBuilder.set_text(manifest_rows[3].value, Fmt.thousands(instances))
                UiBuilder.set_text(manifest_rows[4].value, str(n_stops))
                UiBuilder.set_text(manifest_rows[5].value, str(n_fuel))
                if not p.has_bus:
                        warn_label.visible = true
                        UiBuilder.set_text(warn_label, "This pack has no bus — rebuild it with tools/bussid_pack.py.")
                elif not p.has_scene():
                        warn_label.visible = true
                        UiBuilder.set_text(warn_label, "This pack has no map — rebuild with bussid_pack.py 0.5 or newer.")
                else:
                        warn_label.visible = false
                UiBuilder.set_text(led_label, str(p.map_name()).to_upper())
        else:
                warn_label.visible = false
                UiBuilder.set_text(led_label, "NO CONTENT LOADED")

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
