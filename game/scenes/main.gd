extends Node
## Root: owns the UI overlay and the World node, routes global keys,
## swaps the world when the content is (re)loaded. Port of src/flow.rs +
## src/input.rs. Menu/pause navigation lives in the UI (scenes/ui/),
## driving keys are read inside the bus.

const WorldScript := preload("res://scenes/world/world.gd")
const UiScript := preload("res://scenes/ui/ui.gd")

var ui: CanvasLayer
var world: Node3D


func _ready() -> void:
        ui = UiScript.new()
        ui.name = "UI"
        add_child(ui)
        Game.toast.connect(ui.show_toast)
        # content that failed to load at boot (--scs=) fired its toast before
        # the UI existed — replay it now: a short toast plus the full reason
        # on the title screen's warning line
        if Game.boot_error != "":
                ui.show_toast("Failed to load content: %s" % Game.boot_error_file)
                ui.title_screen.show_warning(Game.boot_error)
                Game.boot_error = ""
                Game.boot_error_file = ""
        Game.content_changed.connect(_rebuild_world)
        Game.state_changed.connect(func(_from: int, to: int) -> void:
                if to == Game.State.MENU and world != null:
                        world.set_menu_camera())
        # the launch update check (Updater decides where it may run at all -
        # editor/headless never check; the answer opens the update board
        # whenever it arrives)
        Updater.check()
        _rebuild_world()
        if Game.auto_start and Game.can_drive():
                Game.set_state(Game.State.DRIVE)
        if "--demo" in Game.args and Game.state == Game.State.DRIVE and world != null and world.bus != null:
                # demo drive (screenshots/trailers): auto-throttle, keep the chase cam
                world.bus.test_input = {"fwd": true}
        # --at=X,Z[,YAW]: start the bus somewhere else (visual checks / trailers
        # — the content spawn is a depot parking bay, facing its wall)
        var at := Game.arg_value("--at=")
        if at != "" and world != null and world.bus != null:
                var parts := at.split(",")
                if parts.size() >= 2:
                        world.bus.global_position = Vector3(float(parts[0]), world.bus.global_position.y, float(parts[1]))
                        if parts.size() >= 3:
                                world.bus.yaw = float(parts[2])
                        Debug.dlog("[demo] bus placed at %s" % at)
        # --ui=SCREEN: bring a specific screen up before --shot captures it
        # (visual checks / trailers: title | load | load-error | settings |
        # pause | update | drive; "drive" itself is just --auto-start)
        var ui_state := Game.arg_value("--ui=")
        if ui_state != "":
                match ui_state:
                        "load":
                                ui.open_load()
                        "load-error":
                                # the load screen with a failed attempt in the
                                # status line: re-try the --scs= that failed
                                # at boot (its reason lands in the status label)
                                ui.open_load()
                                var bad := Game.arg_value("--scs=")
                                if bad != "":
                                        ui.load_screen.path_edit.text = bad
                                        ui.load_screen.attempt_load()
                        "settings":
                                ui.open_settings("title")
                        "pause":
                                if Game.can_drive():
                                        Game.set_state(Game.State.DRIVE)
                                        ui.open_pause()
                        "update":
                                # the update board with a synthetic manifest
                                # (visual checks - the real payload comes from
                                # Updater.check() at launch)
                                ui.open_update(_demo_update_info())
        # --shot=PATH: render a moment, save the viewport, quit (visual checks /
        # trailers — see AGENTS.md; needs a rendering window, not --headless)
        var shot_path := Game.arg_value("--shot=")
        if shot_path != "":
                _take_shot(shot_path)


## (Re)build the 3D world from the loaded content. Without content nothing is
## built (the engine ships no content).
func _rebuild_world() -> void:
        if world != null:
                world.queue_free()
                world = null
        if Game.content == null or not Game.content.HasScene():
                Debug.dlog("[flow] no content scene - no world built (engine ships no content)")
                ui.set_world(null)
                return
        world = WorldScript.new()
        world.name = "World"
        add_child(world)
        world.build()
        ui.set_world(world)


# ---------------------------------------------------------------------------
# global keys (port of input.rs: one-shot actions; driving input is read
# inside the bus; Esc/menus belong to the UI layer)
# ---------------------------------------------------------------------------

func _unhandled_input(event: InputEvent) -> void:
        if not (event is InputEventKey) or not event.pressed or event.echo:
                return
        if event.is_action_pressed("debug_overlay"):
                Debug.overlay_visible = not Debug.overlay_visible
                Debug.dlog("[debug] overlay %s" % ("ON" if Debug.overlay_visible else "OFF"))
                return
        if event.is_action_pressed("debug_log"):
                Debug.enabled = not Debug.enabled
                Debug.dlog("[debug] verbose logging %s" % ("ON" if Debug.enabled else "OFF"))
                return
        if event.is_action_pressed("debug_collisions"):
                # wireframe view of the collision solids (world owns the view)
                if world != null:
                        world.toggle_collision_view()
                return
        # the world is frozen behind the pause board - no gameplay keys
        if get_tree().paused:
                return
        if Game.state != Game.State.DRIVE or world == null:
                return
        if event.is_action_pressed("camera_cycle"):
                world.cycle_camera()
        elif event.is_action_pressed("reset_bus"):
                Debug.dlog("[input] R - resetting bus to its spawn point")
                world.reset_bus()
        elif event.is_action_pressed("horn"):
                world.play_horn()
        elif event.is_action_pressed("mute"):
                Game.toggle_mute()


# ---------------------------------------------------------------------------
# --demo_update_info support (the --ui=update visual check)
# ---------------------------------------------------------------------------

## A plausible manifest payload for the --ui=update visual check - offline
## and deterministic (the real one is fetched by Updater.check()).
func _demo_update_info() -> Dictionary:
        return {
                "version": "1.0.0",
                "url": "",
                "sha256": "",
                "size": 38_400_000,
                "notes_url": "https://github.com/RohanDaCoder/BusSimulator/releases",
                "delay_hours": 24,
        }


# ---------------------------------------------------------------------------
# --shot= support (visual checks / trailers)
# ---------------------------------------------------------------------------

func _take_shot(path: String) -> void:
        # let the content load, the world build and a few frames render
        for i in 90:
                await get_tree().process_frame
        var img := get_viewport().get_texture().get_image()
        DirAccess.make_dir_recursive_absolute(path.get_base_dir())
        img.save_png(path)
        if world != null and world.bus != null:
                var cam := get_viewport().get_camera_3d()
                Debug.dlog("[shot] bus at %s (kmh %.1f, yaw %.2f) - camera at %s, mode %s" % [
                                world.bus.global_position, world.bus.kmh(), world.bus.yaw,
                                cam.global_position, cam.mode_name() if cam != null else "?"])
        print("[shot] saved ", path)
        get_tree().quit()
