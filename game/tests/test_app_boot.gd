extends TestCase
## Full app boot on the synthetic SCS fixture (CI needs no real content for
## this): main.tscn instantiation, world/bus/camera build, DRIVE state via
## --auto-start, camera-vs-bus blocker parity, live HUD readouts, and three
## seconds of physics driving — the headless drive smoke.

func run() -> void:
        print("=== fixture app boot (drive smoke) ===")
        var path := ProjectSettings.globalize_path("user://scs_fixture")
        Game.load_content_path(path)
        Game.auto_start = true
        var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
        await get_tree().process_frame  # root is busy during _ready — add once idle
        get_tree().root.add_child(main)
        await get_tree().process_frame
        await get_tree().process_frame
        var world: Node3D = main.get_node_or_null("World")
        _check("app: world built", world != null)
        if world == null:
                return
        _check("app: bus built", world.bus != null)
        _check("app: camera rig exists", world.camera != null)
        _check("app: DRIVE state (--auto-start)", Game.state == Game.State.DRIVE)
        _check("app: stop zones present", world.stops.size() == 3)
        _check("app: fuel station present", world.fuel_stations.size() == 1)
        # road ribbons are classified out of the solids at build time — they
        # never block the bus NOR the camera
        _check("app: road ribbons never block the bus",
                        world.solids.all(func(s: Dictionary) -> bool:
                                        return str(s.get("name", "")) != "road"))
        _check("app: traffic cars placed on the road network", world.traffic.cars.size() >= 1)
        _check("app: camera blockers equal the bus blockers (one list)",
                        world.camera.solids.size() == world.solids.size())
        # a 2x-scaled map item scales its collision circle: the fixture's
        # second building (a 10x10 box, 7.07 m half-diagonal) is scaled 2x,
        # so a ~14.1 m solid must exist alongside the unscaled ~7.1 m ones
        var has_scaled: bool = world.solids.any(func(s: Dictionary) -> bool:
                        return (str(s.get("name", "")) == "building"
                                        and absf(float(s.get("radius", 0.0)) - 14.14) < 0.35))
        var has_unscaled: bool = world.solids.any(func(s: Dictionary) -> bool:
                        return (str(s.get("name", "")) == "building"
                                        and absf(float(s.get("radius", 0.0)) - 7.07) < 0.25))
        _check("app: scaled instance scales its collider circle", has_scaled and has_unscaled)
        # UI (the drive HUD is part of the boot - fonts must load, the HUD
        # must be up, and the readouts must tick)
        var ui: CanvasLayer = main.get_node_or_null("UI")
        _check("app: ui exists", ui != null)
        if ui != null:
                _check("app: ui fonts loaded", ui.fonts_loaded())
                _check("app: drive hud visible", ui.drive_hud.visible)
                _check("app: speed readout live", ui.drive_hud.speed_label.text != "")
        world.bus.test_input = {"fwd": true}
        for i in 180:
                await get_tree().physics_frame
        _check("app: bus drove (distance)", world.bus.distance > 10.0)
        _check("app: bus speed sane", world.bus.speed > 0.5 and world.bus.speed < world.bus.max_speed + 1.0)
        if ui != null:
                _check("app: readout followed the bus", ui.drive_hud.speed_label.text != "0" and int(ui.drive_hud.speed_label.text) > 0)
        main.queue_free()
        await get_tree().process_frame
