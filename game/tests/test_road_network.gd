extends TestCase
## RoadNetwork units: marker network building, near_marker/sample queries
## (with the (x, z, yaw) component-order trap — the z position must
## differ from the yaw value or the bug cannot be caught), and the
## deterministic traffic LCG: the respawn stream must be identical after
## an RNG reset — multiplayer peers depend on it (RoadNetwork's class doc).

func run() -> void:
	print("=== units: road network + traffic LCG ===")
	# markers along X at z = 7 with yaw 0 — z position MUST differ from the
	# yaw value, else a (x, z, yaw) component-order bug cannot be caught
	var markers := PackedVector3Array()
	for i in 9:
		markers.append(Vector3(i * 10.0, 7.0, 0.0))  # (x, z, yaw) — road along X
	var net := RoadNetwork.from_markers(markers)
	_check("road: length", net.length() == 9)
	_check("road: near_marker hit", net.near_marker(5.0, 7.0, 6.0))
	_check("road: near_marker miss", not net.near_marker(100.0, 100.0, 10.0))
	var s: Dictionary = net.sample(5.0, 7.0, 30.0, PI)
	_check("road: sample found", not s.is_empty() and int(s["n"]) >= 3)
	if not s.is_empty():
		_check("road: sample centroid (z really is the z position)",
				absf((s["center"] as Vector2).x - 15.0) < 0.5 and absf((s["center"] as Vector2).y - 7.0) < 0.01)
		_check("road: 180° ambiguity resolved toward ref yaw",
				absf(float(s["heading"]) - PI) < 0.01)
	_check("road: empty sample", net.sample(100.0, 100.0, 5.0, 0.0).is_empty())

	# the respawn stream must be identical after an RNG reset (multiplayer
	# depends on this determinism — see RoadNetwork's class doc)
	RoadNetwork.reset_rng()
	var a: Array = []
	for i in 6:
		a.append(net.respawn(Vector2(5.0, 0.0), 0.0))
	RoadNetwork.reset_rng()
	var b: Array = []
	for i in 6:
		b.append(net.respawn(Vector2(5.0, 0.0), 0.0))
	_check("road: LCG deterministic (respawn stream)", str(a) == str(b))
