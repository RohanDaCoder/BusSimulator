extends TestCase
## Real-pack integration (--bspack=): the same pipeline against genuine
## player-built content — load, world/bus build, pack wheels, traffic
## placement, and a self-driving smoke (the bus covers distance and stats
## push to the debug overlay). Runs INSTEAD of the UI-flow + fixture-boot
## suites (a pack is already on the command line).

func run() -> void:
	print("=== real pack integration ===")
	var path := Game.arg_value("--bspack=")
	var p := BspkPack.load_from_path(path)
	_check("real: pack loads", p != null)
	if p == null:
		return
	_check("real: has bus", p.has_bus)
	_check("real: has scene", p.has_scene())
	_check("real: bus parts > 0", p.bus_parts.size() > 0)
	_check("real: instances > 0", p.map.get("instances", []).size() > 0)
	_check("real: stops > 0", BspkPack.map_list(p.map, "stops", "haltes").size() > 0)
	var n_road := 0
	for inst in p.map.get("instances", []):
		if RoadNetwork.is_road_marker(str(inst.get("name", ""))):
			n_road += 1
	_check("real: road markers >= 8 (traffic needs them)", n_road >= 8)

	Game.load_pack_path(path)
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
	_check("real: bus has pack wheels", world.bus._wheels.size() >= 4)
	_check("real: traffic cars placed", world.traffic.cars.size() >= 1)
	_check("real: stops built", world.stops.size() > 0)
	_check("real: DRIVE state (--auto-start)", Game.state == Game.State.DRIVE)
	world.bus.test_input = {"fwd": true}
	for i in 240:
		await get_tree().physics_frame
	_check("real: bus drove (distance)", world.bus.distance > 20.0)
	_check("real: stats pushed (debug overlay data)", Debug.stats.has("bus.kmh"))
	main.queue_free()
	await get_tree().process_frame
