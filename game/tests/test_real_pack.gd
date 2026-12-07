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

	# a flat-shaded (no-normals) bus part keeps its uvs through parse —
	# the single-texel smear regression (flags: uv bit set, normal bit
	# clear); real packs ship such parts (collider gizmos, panels)
	var flat_kept := false
	for part in p.bus_parts:
		var b: PackedByteArray = p.file(str(part.get("mesh", "")))
		if b.size() >= 20 and b.decode_u32(8) == 2:
			var m := Bmsh.parse(b)
			if m != null:
				var uv_v = m.surface_get_arrays(0)[Mesh.ARRAY_TEX_UV]
				flat_kept = typeof(uv_v) == TYPE_PACKED_VECTOR2_ARRAY \
						and (uv_v as PackedVector2Array).size() > 0
			break
	_check("real: flat-shaded bus part keeps its uvs", flat_kept)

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
	# collider classification on real content: furniture out, elevated
	# circles stay listed but never hit the ground-level bus
	_check("real: road furniture classified out of the colliders",
			world.solids.all(func(s: Dictionary) -> bool:
					return not RoadNetwork.is_road_marker(str(s.get("name", "")))))
	var elevated: Array = world.solids.filter(func(s: Dictionary) -> bool:
			return (s["pos"] as Vector3).y > world.bus.global_position.y + world.bus.height + 1.0)
	_check("real: the pack has elevated colliders (rooftop circles)", elevated.size() > 100)
	var all_clear := true
	for s in elevated:
		if world.bus.hits_circle(s["pos"], float(s["radius"])):
			all_clear = false
			break
	_check("real: elevated colliders never hit the ground-level bus", all_clear)
	world.bus.test_input = {"fwd": true}
	for i in 240:
		await get_tree().physics_frame
	_check("real: bus drove (distance)", world.bus.distance > 20.0)
	_check("real: stats pushed (debug overlay data)", Debug.stats.has("bus.kmh"))
	main.queue_free()
	await get_tree().process_frame
