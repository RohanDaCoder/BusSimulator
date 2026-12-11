extends Node
## UI rect probe - dump the HUD tree with global rects (headless).
## Run: godot --headless --path game res://tests/ui_rect_probe.tscn -- --scs=DIR
##      godot --headless --path game res://tests/ui_rect_probe.tscn -- --labels
## (--labels: lay out the long-warning label configurations and dump their
##  min sizes - the autowrap/overrun trap probe)

const UiTheme := preload("res://scenes/ui/ui_theme.gd")

const LONG_TEXT := "Cannot load this content — gameplay.json: 'pos' needs 3 numbers " \
                + "for every stop, spawn and wheel. Try another directory."


func _ready() -> void:
        var mode_labels := false
        var path := Game.arg_value("--scs=")
        if "--labels" in Game.args:
                mode_labels = true
        if mode_labels:
                _label_probe()
                return
        if path == "":
                print("no --scs=")
                get_tree().quit(1)
                return
        Game.load_content_path(path)
        Game.auto_start = true
        var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
        await get_tree().process_frame
        get_tree().root.add_child(main)
        await get_tree().process_frame
        await get_tree().process_frame
        await get_tree().process_frame
        var ui: CanvasLayer = main.get_node_or_null("UI")
        if ui == null:
                print("no UI")
                get_tree().quit(1)
                return
        var vp := get_viewport()
        print("viewport size: ", vp.get_visible_rect().size)
        _dump(ui.get_node("Root"), 0)
        get_tree().quit(0)


## The label-configuration probe: which autowrap/overrun/min-size combination
## explodes (1-px column wrap) or fails to lay out its text.
func _label_probe() -> void:
        var root := Control.new()
        root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        root.theme = UiTheme.get_theme()
        get_tree().root.add_child(root)
        var board := PanelContainer.new()
        board.custom_minimum_size = Vector2(470, 0)
        root.add_child(board)
        var vb := VBoxContainer.new()
        board.add_child(vb)

        var mk := func(name: String, wrap: int, overrun: int, min_size: Vector2) -> Label:
                var l := Label.new()
                l.name = name
                l.text = LONG_TEXT
                l.autowrap_mode = wrap
                l.text_overrun_behavior = overrun
                if min_size != Vector2.ZERO:
                        l.custom_minimum_size = min_size
                l.add_theme_color_override("font_color", UiTheme.CRIMSON)
                vb.add_child(l)
                return l

        mk.call("A_autowrap_only", TextServer.AUTOWRAP_WORD_SMART, TextServer.OVERRUN_NO_TRIM, Vector2.ZERO)
        mk.call("B_autowrap_minw", TextServer.AUTOWRAP_WORD_SMART, TextServer.OVERRUN_NO_TRIM, Vector2(380, 0))
        mk.call("C_autowrap_overrun", TextServer.AUTOWRAP_WORD_SMART, TextServer.OVERRUN_TRIM_ELLIPSIS, Vector2(0, 20))
        mk.call("D_overrun_only", TextServer.AUTOWRAP_OFF, TextServer.OVERRUN_TRIM_ELLIPSIS, Vector2(0, 20))
        await get_tree().process_frame
        await get_tree().process_frame
        await get_tree().process_frame
        print("board min: ", board.get_minimum_size(), " rect: ", board.get_global_rect())
        _dump(vb, 0)
        get_tree().quit(0)


func _dump(n: Node, depth: int) -> void:
        if n is Control:
                var c := n as Control
                var rect := c.get_global_rect()
                var extra := ""
                if n is Label:
                        extra = " text='" + (c as Label).text.substr(0, 48) + "'"
                print("%s%s [%s] vis=%s rect=(%.0f, %.0f, %.0f x %.0f) min=%s%s" % [
                                "  ".repeat(depth), c.name, c.get_class(), c.visible,
                                rect.position.x, rect.position.y, rect.size.x, rect.size.y,
                                c.get_minimum_size(), extra])
        for child in n.get_children():
                _dump(child, depth + 1)
