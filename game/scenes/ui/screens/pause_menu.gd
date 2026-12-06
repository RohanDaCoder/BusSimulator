extends Control
## The pause menu: Esc while driving freezes the world (SceneTree.paused) and
## raises this board over the dimmed game. Resume / Settings / Main Menu /
## Quit - the standard four, focused so Enter resumes and arrows move.

const UiBuilder := preload("res://scenes/ui/ui_builder.gd")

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
        var vb := UiBuilder.board(self, "PAUSED", 340)
        resume_button = UiBuilder.menu_button(vb, "Resume")
        resume_button.pressed.connect(func() -> void: resume_requested.emit())
        settings_button = UiBuilder.menu_button(vb, "Settings…")
        settings_button.pressed.connect(func() -> void: settings_requested.emit())
        main_menu_button = UiBuilder.menu_button(vb, "Main Menu")
        main_menu_button.pressed.connect(func() -> void: main_menu_requested.emit())
        quit_button = UiBuilder.menu_button(vb, "Quit")
        quit_button.pressed.connect(func() -> void: quit_requested.emit())


func opened() -> void:
        resume_button.grab_focus()
