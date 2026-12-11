extends TestCase
## Real-content integration (--scs=): the same pipeline against the player's
## own .scs set — open, world/bus build, traffic placement, and a
## self-driving smoke (the bus covers distance and stats push to the debug
## overlay). Runs INSTEAD of the UI-flow + fixture-boot suites (content is
## already on the command line). No copyrighted assets are committed for
## this: the directory is wherever the player put their archives.

func run() -> void:
	print("=== real content integration ===")
	var path := Game.arg_value("--scs=")
	_check("real: content loads", Game.load_content_path(path))
	var content = Game.content
	if content == null:
		return
	_check("real: has a map or a fallback scene", content.HasScene())
	_check("real: bus resolvable or the documented fallback", content.HasBus())
	var stats: Dictionary = content.GetStats()
	var n_objects: int = int(stats.get("objects", 0))
	_check("real: world data present (objects > 0)", n_objects > 0)
	_check("real: road data present (traffic needs it)", int(stats.get("roads", 0)) >= 8)
	_check("real: stops available (map-native or sidecar)", int(stats.get("stops", 0)) > 0)

	Game.auto_start = true
	var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
	await get_tree().process_frame  # root is busy during _ready — add once idle
	get_tree().root.add_child(main)
	await get_tree().process_frame
	await get_tree().process_frame
	var world: Node3D = main.get_node_or_null("World")
	_check("real: world built", world != null)
	if world == null:
		return
	_check("real: bus built", world.bus != null)
	_check("real: bus has wheels", world.bus._wheels.size() >= 4)
	_check("real: traffic cars placed", world.traffic.cars.size() >= 1)
	_check("real: stops built", world.stops.size() > 0)
	_check("real: DRIVE state (--auto-start)", Game.state == Game.State.DRIVE)
	# collider classification on real content: road ribbons and footprints
	# that reach the road corridor never block the bus
	_check("real: road ribbons never block the bus",
			world.solids.all(func(s: Dictionary) -> bool:
					return str(s.get("name", "")) != "road"))
	world.bus.test_input = {"fwd": true}
	for i in 240:
		await get_tree().physics_frame
	_check("real: bus drove (distance)", world.bus.distance > 20.0)
	_check("real: stats pushed (debug overlay data)", Debug.stats.has("bus.kmh"))
	main.queue_free()
	await get_tree().process_frame
