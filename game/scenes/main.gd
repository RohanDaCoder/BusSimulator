extends Node
## Root: owns the HUD overlay and the World node, routes global keys,
## swaps the world when a pack is (re)loaded. Port of src/flow.rs +
## src/input.rs.

const WorldScript := preload("res://scenes/world/world.gd")
const HudScript := preload("res://scenes/hud/hud.gd")

var hud: CanvasLayer
var world: Node3D


func _ready() -> void:
        hud = HudScript.new()
        hud.name = "HUD"
        add_child(hud)
        Game.toast.connect(hud.show_toast)
        Game.pack_changed.connect(_rebuild_world)
        Game.state_changed.connect(func(_from: int, to: int) -> void:
                if to == Game.State.MENU and world != null:
                        world.set_menu_camera()
                hud.refresh_menu())
        _rebuild_world()
        hud.refresh_menu()
        if Game.auto_start and Game.can_drive():
                Game.set_state(Game.State.DRIVE)
        if "--demo" in Game.args and Game.state == Game.State.DRIVE and world != null and world.bus != null:
                # demo drive (screenshots/trailers): auto-throttle, keep the chase cam
                world.bus.test_input = {"fwd": true}
        # --at=X,Z[,YAW]: start the bus somewhere else (visual checks / trailers
        # — the pack spawn is a depot parking bay, facing its wall)
        var at := _arg_value("--at=")
        if at != "" and world != null and world.bus != null:
                var parts := at.split(",")
                if parts.size() >= 2:
                        world.bus.global_position = Vector3(float(parts[0]), world.bus.global_position.y, float(parts[1]))
                        if parts.size() >= 3:
                                world.bus.yaw = float(parts[2])
                        Debug.dlog("[demo] bus placed at %s" % at)
        # --shot=PATH: render a moment, save the viewport, quit (visual checks /
        # trailers — see AGENTS.md; needs a rendering window, not --headless)
        var shot_path := _arg_value("--shot=")
        if shot_path != "":
                _take_shot(shot_path)


## (Re)build the 3D world from the loaded pack. Without a pack nothing is
## built (the engine ships no content).
func _rebuild_world() -> void:
        if world != null:
                world.queue_free()
                world = null
        if Game.pack == null or not Game.pack.has_scene():
                Debug.dlog("[flow] no pack scene - no world built (engine ships no content)")
                hud.world = null
                return
        world = WorldScript.new()
        world.name = "World"
        add_child(world)
        world.build()
        hud.world = world


# ---------------------------------------------------------------------------
# global keys (port of input.rs: state transitions + one-shot actions;
# driving input is read inside the bus)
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
        match Game.state:
                Game.State.MENU:
                        if event.is_action_pressed("start_drive"):
                                if Game.can_drive():
                                        Debug.dlog("[input] Enter - entering drive")
                                        Game.set_state(Game.State.DRIVE)
                                else:
                                        # visible feedback, not a dead key (the menu board explains the fix)
                                        if Game.pack == null:
                                                Game.toast.emit("Belum ada paket — bangun .bspk dari XAPK milikmu dengan tools/bussid_pack.py, lalu muat di menu.")
                                        elif not Game.pack.has_bus:
                                                Game.toast.emit("Paket tanpa bus — bangun ulang dengan tools/bussid_pack.py.")
                                        else:
                                                Game.toast.emit("Paket tanpa peta — bangun ulang dengan bussid_pack.py 0.5 ke atas.")
                Game.State.DRIVE:
                        if event.is_action_pressed("back_menu"):
                                Debug.dlog("[input] Escape - back to menu")
                                Game.set_state(Game.State.MENU)
                        elif event.is_action_pressed("camera_cycle") and world != null:
                                world.cycle_camera()
                        elif event.is_action_pressed("reset_bus") and world != null:
                                Debug.dlog("[input] R - resetting bus to its spawn point")
                                world.reset_bus()
                        elif event.is_action_pressed("horn") and world != null:
                                world.play_horn()
                        elif event.is_action_pressed("mute") and world != null:
                                world.toggle_mute()


# ---------------------------------------------------------------------------
# --shot= support (visual checks / trailers)
# ---------------------------------------------------------------------------

func _take_shot(path: String) -> void:
        # let the pack load, the world build and a few frames render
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


func _arg_value(prefix: String) -> String:
        for a in Game.args:
                if a.begins_with(prefix):
                        return a.substr(prefix.length())
        return ""
