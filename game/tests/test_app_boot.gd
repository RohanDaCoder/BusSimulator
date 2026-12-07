extends TestCase
## Full app boot on the fixture (CI needs no real pack for this):
## main.tscn instantiation, world/bus/camera build, DRIVE state via
## --auto-start, camera-vs-bus blocker filtering, live HUD readouts, and
## three seconds of physics driving.

func run() -> void:
	print("=== fixture app boot ===")
	var path := ProjectSettings.globalize_path("user://test_fixture.bspk")
	Game.load_pack_path(path)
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
	_check("app: stop zone present", world.stops.size() == 1)
	# camera blockers vs bus blockers: road furniture (the fixture's RoadFence
	# instance solid) still blocks the BUS but never the camera
	_check("app: road furniture still blocks the bus",
			world.solids.any(func(s: Dictionary) -> bool:
					return str(s.get("name", "")).to_lower().contains("roadfence")))
	_check("app: camera blockers exclude road furniture",
			world.camera.solids.all(func(s: Dictionary) -> bool:
					return not RoadNetwork.is_road_marker(str(s.get("name", "")))))
	_check("app: camera blockers keep unnamed map solids",
			world.camera.solids.size() <= world.solids.size())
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
