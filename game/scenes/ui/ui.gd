extends CanvasLayer
## The UI coordinator: one CanvasLayer that owns the separated screens and
## the screen flow between them (see scenes/ui/screens/).
##
##   MENU   the title screen; LOAD CONTENT and SETTINGS are overlay boards
##          stacked on top of it (only one overlay at a time).
##   DRIVE  the drive HUD. Esc pauses the world (SceneTree.paused) and raises
##          the pause board; SETTINGS can stack on the pause board too.
##
## Esc routing lives HERE, once, instead of being spread over the screens:
##   settings open  -> close settings
##   load open      -> close load
##   paused         -> resume
##   driving        -> open the pause menu
## Every other key stays where it belongs (driving keys in main.gd, button
## focus navigation on the screens themselves).
##
## The toast strip and the F3 debug overlay are not screens - they are
## service readouts and always live (also while paused).

const UiTheme := preload("res://scenes/ui/ui_theme.gd")
const UiBuilder := preload("res://scenes/ui/ui_builder.gd")
const TitleScreen := preload("res://scenes/ui/screens/title_screen.gd")
const LoadScreen := preload("res://scenes/ui/screens/load_screen.gd")
const SettingsScreen := preload("res://scenes/ui/screens/settings_screen.gd")
const PauseMenu := preload("res://scenes/ui/screens/pause_menu.gd")
const DriveHud := preload("res://scenes/ui/screens/drive_hud.gd")
const UpdateScreen := preload("res://scenes/ui/screens/update_screen.gd")

var title_screen: Control
var load_screen: Control
var settings_screen: Control
var pause_menu: Control
var drive_hud: Control
var update_screen: Control

var toast_label: Label
var debug_label: Label

## which overlay board is up ("" | "load" | "settings" | "update")
var _overlay := ""
## where SETTINGS returns to ("title" | "pause")
var _settings_from := "title"

var _toast_text := ""
var _toast_time := 0.0
var _toast_tween: Tween = null


func _ready() -> void:
        layer = 10
        # the whole UI keeps running while the world is paused (the pause
        # menu itself must answer); the drive HUD gates its own updates
        process_mode = Node.PROCESS_MODE_ALWAYS

        var root := Control.new()
        root.name = "Root"
        root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        root.mouse_filter = Control.MOUSE_FILTER_PASS
        root.theme = UiTheme.get_theme()
        add_child(root)

        title_screen = _screen(TitleScreen, "TitleScreen", root)
        load_screen = _screen(LoadScreen, "LoadScreen", root)
        settings_screen = _screen(SettingsScreen, "SettingsScreen", root)
        pause_menu = _screen(PauseMenu, "PauseMenu", root)
        drive_hud = _screen(DriveHud, "DriveHud", root)
        update_screen = _screen(UpdateScreen, "UpdateScreen", root)

        _build_toast(root)
        _build_debug(root)

        # screen -> coordinator wiring (the screens never reach into each other)
        title_screen.drive_requested.connect(_on_drive)
        title_screen.load_requested.connect(open_load)
        title_screen.settings_requested.connect(func() -> void: open_settings("title"))
        title_screen.quit_requested.connect(_quit)
        load_screen.closed.connect(close_load)
        settings_screen.closed.connect(close_settings)
        pause_menu.resume_requested.connect(close_pause)
        pause_menu.settings_requested.connect(func() -> void: open_settings("pause"))
        pause_menu.main_menu_requested.connect(_to_main_menu)
        pause_menu.quit_requested.connect(_quit)
        update_screen.closed.connect(close_update)

        Game.state_changed.connect(_on_state_changed)
        Game.content_changed.connect(_on_pack_changed)
        # the launch check answers whenever the manifest arrives: open the
        # board on it, and surface a background install failure the player
        # closed the board over as a toast
        Updater.update_available.connect(_on_update_available)
        Updater.install_failed.connect(_on_update_failed)

        _refresh_visibility()
        if Game.state == Game.State.MENU:
                title_screen.opened()


func _process(dt: float) -> void:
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
        if toast_label.text != _toast_text:
                toast_label.text = _toast_text
        toast_label.modulate.a = 1.0 if _toast_time > 0.0 else toast_label.modulate.a
        # F3 debug overlay
        debug_label.visible = Debug.overlay_visible
        if Debug.overlay_visible:
                debug_label.text = _debug_text()


# ---------------------------------------------------------------------------
# world + screens plumbing
# ---------------------------------------------------------------------------

## Instantiate + name + mount a screen script (the coordinator's five
## screens all come up the same way).
func _screen(script: Script, screen_name: String, root: Control) -> Control:
        var s: Control = script.new()
        s.name = screen_name
        root.add_child(s)
        return s


## The live world (null without a pack) - only the drive HUD reads it.
func set_world(w: Node3D) -> void:
        drive_hud.world = w


func fonts_loaded() -> bool:
        return UiTheme.fonts_ok()


# ---------------------------------------------------------------------------
# overlays (load / settings)
# ---------------------------------------------------------------------------

func open_load() -> void:
        _overlay = "load"
        _refresh_visibility()
        load_screen.opened()


func close_load() -> void:
        if _overlay == "load":
                _overlay = ""
                _refresh_visibility()


func open_settings(from: String) -> void:
        _settings_from = from
        _overlay = "settings"
        _refresh_visibility()
        settings_screen.opened()


func close_settings() -> void:
        if _overlay == "settings":
                _overlay = ""
                _refresh_visibility()
                if _settings_from == "pause":
                        pause_menu.opened()


# ---------------------------------------------------------------------------
# update (the launch check's board - see the Updater autoload)
# ---------------------------------------------------------------------------

func open_update(info: Dictionary) -> void:
        _overlay = "update"
        _refresh_visibility()
        update_screen.opened(info)


func close_update() -> void:
        if _overlay == "update":
                _overlay = ""
                _refresh_visibility()


## The launch check found a newer, non-snoozed version. It answers while
## the player may already be driving or inside another board - never steal
## the screen then; the next launch asks again.
func _on_update_available(info: Dictionary) -> void:
        if _overlay == "" and Game.state == Game.State.MENU:
                open_update(info)


## An install that failed with its board already closed (the player chose
## to keep playing) still needs to be heard - the board itself shows the
## reason whenever it is visible.
func _on_update_failed(reason: String) -> void:
        if not update_screen.visible:
                show_toast("Update failed - %s" % reason)


# ---------------------------------------------------------------------------
# pause (DRIVE only - the world freezes via SceneTree.paused)
# ---------------------------------------------------------------------------

func open_pause() -> void:
        if Game.state != Game.State.DRIVE or get_tree().paused:
                return
        get_tree().paused = true
        _overlay = ""
        _refresh_visibility()
        pause_menu.opened()
        Debug.dlog("[input] Esc - paused")


func close_pause() -> void:
        if not get_tree().paused:
                return
        get_tree().paused = false
        _overlay = ""
        _refresh_visibility()
        Debug.dlog("[input] pause closed - resuming")


func is_paused() -> bool:
        return get_tree().paused


func _to_main_menu() -> void:
        close_pause()
        Game.set_state(Game.State.MENU)


func _quit() -> void:
        get_tree().paused = false
        get_tree().quit()


# ---------------------------------------------------------------------------
# Esc routing (one place, on purpose)
# ---------------------------------------------------------------------------

func _unhandled_input(event: InputEvent) -> void:
        if not event.is_action_pressed("back_menu"):
                return
        get_viewport().set_input_as_handled()
        if _overlay == "settings":
                close_settings()
        elif _overlay == "load":
                close_load()
        elif _overlay == "update":
                close_update()
        elif get_tree().paused:
                close_pause()
        elif Game.state == Game.State.DRIVE:
                open_pause()


# ---------------------------------------------------------------------------
# state + pack changes
# ---------------------------------------------------------------------------

func _on_drive() -> void:
        if Game.can_drive():
                Debug.dlog("[input] Drive - entering drive")
                Game.set_state(Game.State.DRIVE)


func _on_state_changed(_from: int, to: int) -> void:
        # leaving DRIVE always unpauses (the pause board's Main Menu, or a
        # pack reload while paused)
        if to != Game.State.DRIVE and get_tree().paused:
                get_tree().paused = false
        if to == Game.State.DRIVE:
                _overlay = ""
                _refresh_visibility()
                drive_hud.entered_drive()
        elif to == Game.State.MENU:
                _overlay = ""
                _refresh_visibility()
                title_screen.opened()
        else:
                _refresh_visibility()


func _on_pack_changed() -> void:
        title_screen.refresh()


## One source of truth for what is on screen.
func _refresh_visibility() -> void:
        var menu_up: bool = Game.state == Game.State.MENU
        title_screen.visible = menu_up and _overlay == ""
        load_screen.visible = _overlay == "load"
        settings_screen.visible = _overlay == "settings"
        update_screen.visible = _overlay == "update"
        # an overlay board replaces the pause board it was opened from
        # (close_settings returns to it - see _settings_from)
        pause_menu.visible = get_tree().paused and _overlay == ""
        drive_hud.visible = Game.state == Game.State.DRIVE
        # a hidden screen must not keep keyboard focus (Enter would click a
        # button nobody can see)
        if not title_screen.visible and not load_screen.visible \
                        and not settings_screen.visible and not pause_menu.visible \
                        and not update_screen.visible:
                var fo := get_viewport().gui_get_focus_owner()
                if fo != null:
                        fo.release_focus()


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
        toast_label = UiBuilder.label(host, "", "ToastLine", "Toast")
        toast_label.visible = false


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


func show_toast(text: String) -> void:
        if _toast_tween != null:
                _toast_tween.kill()
                _toast_tween = null
        toast_label.modulate.a = 1.0
        _toast_text = text
        _toast_time = 3.2


func _debug_text() -> String:
        var t := "BUS SIM DEBUG  v%s  (F3 overlay - F4 log - --debug)\n" % Game.version()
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
