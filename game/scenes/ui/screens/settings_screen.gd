extends Control
## Settings: an overlay board over the title screen or the pause menu, with
## the two things a desktop player actually changes - audio (master volume,
## mute) and display (fullscreen, vsync). Everything applies live and
## persists to user://settings.cfg through Game, so the choices survive
## restarts and the M-key mute stays in sync with the checkbox.

const UiBuilder := preload("res://scenes/ui/ui_builder.gd")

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
        var vb := UiBuilder.board(self, "SETTINGS", 560)

        # --- audio ------------------------------------------------------------
        UiBuilder.caption(vb, "AUDIO")
        var vol_row := UiBuilder.row(vb, 12)
        UiBuilder.field_label(vol_row, "Master volume")
        volume_slider = HSlider.new()
        volume_slider.min_value = 0.0
        volume_slider.max_value = 100.0
        volume_slider.step = 1.0
        volume_slider.custom_minimum_size = Vector2(220, 20)
        volume_slider.size_flags_vertical = Control.SIZE_SHRINK_CENTER
        vol_row.add_child(volume_slider)
        volume_value = UiBuilder.value_label(vol_row, "ManifestValue", 52)

        mute_check = _toggle_row(vb, "Mute all sound", func(on: bool) -> void:
                        Game.set_muted(on)
                        _refresh())
        UiBuilder.rule(vb)

        # --- display ------------------------------------------------------------
        UiBuilder.caption(vb, "DISPLAY")
        fullscreen_check = _toggle_row(vb, "Fullscreen", func(on: bool) -> void:
                        Game.set_fullscreen(on)
                        _refresh())
        vsync_check = _toggle_row(vb, "V-Sync", func(on: bool) -> void:
                        Game.set_vsync(on)
                        _refresh())

        UiBuilder.spacer(vb, 4, true)
        back_button = UiBuilder.back_button(vb, func() -> void: closed.emit())

        volume_slider.value_changed.connect(func(v: float) -> void:
                        Game.set_volume(v / 100.0)
                        _refresh())


## A label + CheckButton row that applies through `apply` on every toggle.
## The row keeps the default container separation (the original layout).
func _toggle_row(vb: VBoxContainer, text: String, apply: Callable) -> CheckButton:
        var r := HBoxContainer.new()
        vb.add_child(r)
        UiBuilder.field_label(r, text)
        var check := CheckButton.new()
        check.toggled.connect(apply)
        r.add_child(check)
        return check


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
