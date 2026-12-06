extends Control
## Settings: an overlay board over the title screen or the pause menu, with
## the two things a desktop player actually changes - audio (master volume,
## mute) and display (fullscreen, vsync). Everything applies live and
## persists to user://settings.cfg through Game, so the choices survive
## restarts and the M-key mute stays in sync with the checkbox.

const UiTheme := preload("res://scenes/ui/ui_theme.gd")

signal closed

var volume_slider: HSlider
var volume_value: Label
var mute_check: CheckButton
var fullscreen_check: CheckButton
var vsync_check: CheckButton
var back_button: Button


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
        board.custom_minimum_size = Vector2(560, 0)
        host.add_child(board)

        var vb := VBoxContainer.new()
        vb.add_theme_constant_override("separation", 10)
        board.add_child(vb)

        var title := Label.new()
        title.name = "Title"
        title.theme_type_variation = "PanelTitle"
        title.text = "SETTINGS"
        vb.add_child(title)

        var hair := HSeparator.new()
        hair.mouse_filter = Control.MOUSE_FILTER_IGNORE
        vb.add_child(hair)

        # --- audio ------------------------------------------------------------
        _caption(vb, "AUDIO")
        var vol_row := HBoxContainer.new()
        vol_row.add_theme_constant_override("separation", 12)
        vb.add_child(vol_row)
        var vol_label := Label.new()
        vol_label.text = "Master volume"
        vol_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        vol_row.add_child(vol_label)
        volume_slider = HSlider.new()
        volume_slider.min_value = 0.0
        volume_slider.max_value = 100.0
        volume_slider.step = 1.0
        volume_slider.custom_minimum_size = Vector2(220, 20)
        volume_slider.size_flags_vertical = Control.SIZE_SHRINK_CENTER
        vol_row.add_child(volume_slider)
        volume_value = Label.new()
        volume_value.theme_type_variation = "ManifestValue"
        volume_value.custom_minimum_size = Vector2(52, 0)
        volume_value.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
        vol_row.add_child(volume_value)

        var mute_row := HBoxContainer.new()
        vb.add_child(mute_row)
        var mute_label := Label.new()
        mute_label.text = "Mute all sound"
        mute_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        mute_row.add_child(mute_label)
        mute_check = CheckButton.new()
        mute_check.toggled.connect(func(on: bool) -> void:
                        Game.set_muted(on)
                        _refresh())
        mute_row.add_child(mute_check)

        var hair2 := HSeparator.new()
        hair2.mouse_filter = Control.MOUSE_FILTER_IGNORE
        vb.add_child(hair2)

        # --- display ------------------------------------------------------------
        _caption(vb, "DISPLAY")
        var fs_row := HBoxContainer.new()
        vb.add_child(fs_row)
        var fs_label := Label.new()
        fs_label.text = "Fullscreen"
        fs_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        fs_row.add_child(fs_label)
        fullscreen_check = CheckButton.new()
        fullscreen_check.toggled.connect(func(on: bool) -> void:
                        Game.set_fullscreen(on)
                        _refresh())
        fs_row.add_child(fullscreen_check)

        var vs_row := HBoxContainer.new()
        vb.add_child(vs_row)
        var vs_label := Label.new()
        vs_label.text = "V-Sync"
        vs_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
        vs_row.add_child(vs_label)
        vsync_check = CheckButton.new()
        vsync_check.toggled.connect(func(on: bool) -> void:
                        Game.set_vsync(on)
                        _refresh())
        vs_row.add_child(vsync_check)

        var spacer := Control.new()
        spacer.mouse_filter = Control.MOUSE_FILTER_IGNORE
        spacer.custom_minimum_size = Vector2(0, 4)
        spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
        vb.add_child(spacer)

        back_button = Button.new()
        back_button.text = "Back"
        back_button.pressed.connect(func() -> void: closed.emit())
        vb.add_child(back_button)

        volume_slider.value_changed.connect(func(v: float) -> void:
                        Game.set_volume(v / 100.0)
                        _refresh())


func _caption(vb: VBoxContainer, text: String) -> void:
        var lab := Label.new()
        lab.theme_type_variation = "SectionLabel"
        lab.text = text
        vb.add_child(lab)


## The screen became visible: pull the current values back from Game (the M
## key or a fresh boot may have changed them since last time).
func opened() -> void:
        _refresh()
        back_button.grab_focus()


## Re-read settings into the controls. Guarded writes only - a value_changed
## fired by the slider itself must not loop back into setting the value.
func _refresh() -> void:
        var vol := int(round(Game.volume() * 100.0))
        if int(volume_slider.value) != vol:
                volume_slider.value = vol
        volume_value.text = "%d%%" % vol
        mute_check.set_pressed_no_signal(Game.is_muted())
        fullscreen_check.set_pressed_no_signal(Game.is_fullscreen())
        vsync_check.set_pressed_no_signal(Game.vsync())
