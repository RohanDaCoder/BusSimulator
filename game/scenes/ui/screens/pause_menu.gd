extends Control
## The pause menu: Esc while driving freezes the world (SceneTree.paused) and
## raises this board over the dimmed game. Resume / Settings / Main Menu /
## Quit - the standard four, focused so Enter resumes and arrows move.

const UiTheme := preload("res://scenes/ui/ui_theme.gd")

signal resume_requested
signal settings_requested
signal main_menu_requested
signal quit_requested

var resume_button: Button
var settings_button: Button
var main_menu_button: Button
var quit_button: Button


func _init() -> void:
        set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        visible = false


func _ready() -> void:
        _build()


func _build() -> void:
        var dim := ColorRect.new()
        dim.name = "Dim"
        dim.color = Color(UiTheme.RUBBER, 0.55)
        dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        add_child(dim)

        var host := CenterContainer.new()
        host.name = "BoardHost"
        host.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        add_child(host)

        var board := PanelContainer.new()
        board.name = "Board"
        board.custom_minimum_size = Vector2(340, 0)
        host.add_child(board)

        var vb := VBoxContainer.new()
        vb.add_theme_constant_override("separation", 10)
        board.add_child(vb)

        var title := Label.new()
        title.name = "Title"
        title.theme_type_variation = "PanelTitle"
        title.text = "PAUSED"
        vb.add_child(title)

        var hair := HSeparator.new()
        hair.mouse_filter = Control.MOUSE_FILTER_IGNORE
        vb.add_child(hair)

        resume_button = _menu_button(vb, "Resume")
        resume_button.pressed.connect(func() -> void: resume_requested.emit())
        settings_button = _menu_button(vb, "Settings…")
        settings_button.pressed.connect(func() -> void: settings_requested.emit())
        main_menu_button = _menu_button(vb, "Main Menu")
        main_menu_button.pressed.connect(func() -> void: main_menu_requested.emit())
        quit_button = _menu_button(vb, "Quit")
        quit_button.pressed.connect(func() -> void: quit_requested.emit())


func _menu_button(parent: Node, text: String) -> Button:
        var b := Button.new()
        b.theme_type_variation = "LiveryButton"
        b.text = text
        b.alignment = HORIZONTAL_ALIGNMENT_LEFT
        b.focus_mode = Control.FOCUS_ALL
        b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        parent.add_child(b)
        return b


func opened() -> void:
        resume_button.grab_focus()
