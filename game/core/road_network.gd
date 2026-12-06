class_name RoadNetwork
extends RefCounted
## The map's road network, traced from the pack's own roadside markers
## (fences, cracks, route signs — the same anchors the game's halte route
## uses). Port of the RoadNetwork in src/world/mod.rs.
##
## Traffic cars sample it to steer along real roads. A marker's yaw is the
## road direction there (ambiguous by 180 degrees — resolved toward a
## reference yaw at sample time, so a fence line never flips the result).
##
## The LCG below is a line-for-line port of the Rust TRAFFIC_RNG: the same
## golden-ratio increment, multiplier and increment, the same u32 window.
## Traffic placement must stay deterministic — a future multiplayer
## session depends on every peer simulating the identical traffic stream.
## (GDScript ints are signed 64-bit: the constants exceed i64 max, so they
## are written as their two's-complement negatives.)

const CELL := 16.0

## (engine x, engine z, road yaw) per roadside marker, packed as
## Vector3(x, z, yaw): the z position lives in .y, the yaw in .z.
var pts: PackedVector3Array = PackedVector3Array()
## uniform grid over pts: Vector2i(cell x, cell z) -> PackedInt32Array
var grid: Dictionary = {}

static var _rng_state := -7046029254386353131  # 0x9E3779B97F4A7C15 as i64


## Is this scene instance name a roadside marker that traces the road
## network? Mirrors the packer's ROAD_MARKER_RE.
static func is_road_marker(name: String) -> bool:
	var n := name.to_lower()
	return n.contains("roadfence") or n.contains("roadcrack") \
			or n.contains("signrute") or n.contains("signpertigaan") \
			or n.contains("barikade")


## Deterministic LCG (port of TRAFFIC_RNG): golden-ratio increment, Knuth
## constants, top 32 bits over u32::MAX. Never seed differently — see the
## class doc.
static func _rand() -> float:
	_rng_state = _rng_state + -7046029254386353131
	var s := _rng_state * 6364136223846793005 + 1442695040888963407
	_rng_state = s
	return float((s >> 33) & 0x7FFFFFFF) / 4294967295.0


## Reset the LCG (tests only — the game never resets mid-run).
static func reset_rng() -> void:
	_rng_state = -7046029254386353131


## Shortest-path angle interpolation.
static func lerp_angle(a: float, b: float, t: float) -> float:
	var d := fposmod(b - a + PI, TAU) - PI
	return a + d * t


static func from_markers(points: PackedVector3Array) -> RoadNetwork:
	var net := RoadNetwork.new()
	net.pts = points
	# pts entries are Vector3(x, z, yaw): the z position is .y, the yaw .z
	# (Vector3 has no (x, z) type — see the class doc)
	for i in points.size():
		var p := points[i]
		var key := Vector2i(floori(p.x / CELL), floori(p.y / CELL))
		# NOTE: no cast-and-append here — a PackedInt32Array pulled out of a
		# Dictionary is copy-on-write, so the append would land on a copy
		# and silently vanish. Write the array back into the grid.
		var arr: PackedInt32Array = net.grid.get(key, PackedInt32Array())
		arr.append(i)
		net.grid[key] = arr
	return net


func length() -> int:
	return pts.size()


func is_empty() -> bool:
	return pts.is_empty()


## Is any road marker within r of (x, z)? Used at build time to test
## whether a big collider's circle reaches the road corridor.
func near_marker(x: float, z: float, r: float) -> bool:
	var r2 := r * r
	for gx in range(floori((x - r) / CELL), floori((x + r) / CELL) + 1):
		for gz in range(floori((z - r) / CELL), floori((z + r) / CELL) + 1):
			var cell_arr: PackedInt32Array = grid.get(Vector2i(gx, gz), PackedInt32Array())
			for i in cell_arr:
				var m := pts[i]
				if (m.x - x) * (m.x - x) + (m.y - z) * (m.y - z) <= r2:
					return true
	return false


## Sample the road around (x, z): the centroid of nearby markers, the road
## heading there (marker yaws resolved toward ref_yaw, so the 180°
## ambiguity of a fence line never flips the result) and how many markers
## were found. Empty when no marker is in range (GDScript Dictionaries
## cannot be null — callers test is_empty()).
## Returns {center: Vector2, heading: float, n: int}.
func sample(x: float, z: float, radius: float, ref_yaw: float) -> Dictionary:
	var r2 := radius * radius
	var cx := 0.0
	var cz := 0.0
	var sy := 0.0
	var cy := 0.0
	var n := 0
	for gx in range(floori((x - radius) / CELL), floori((x + radius) / CELL) + 1):
		for gz in range(floori((z - radius) / CELL), floori((z + radius) / CELL) + 1):
			var cell_arr: PackedInt32Array = grid.get(Vector2i(gx, gz), PackedInt32Array())
			for i in cell_arr:
				var m := pts[i]
				var dx := m.x - x
				var dz := m.y - z
				if dx * dx + dz * dz > r2:
					continue
				cx += m.x
				cz += m.y
				# resolve the fence's 180° ambiguity toward the reference
				var delta := fposmod(m.z - ref_yaw + PI, TAU) - PI
				var resolved: float = m.z + PI if absf(delta) > PI / 2.0 else m.z
				sy += sin(resolved)
				cy += cos(resolved)
				n += 1
	if n == 0:
		return {}
	return {"center": Vector2(cx / n, cz / n), "heading": atan2(sy, cy), "n": n}


## A fresh world-space spawn point for a recycled traffic car: a spot on
## the road 90–240 m from the bus, heading with or against the bus's own
## direction. Empty when the map has no road near either candidate.
## Returns {pos: Vector2, heading: float}.
func respawn(bus: Vector2, bus_yaw: float) -> Dictionary:
	for i in 10:
		var ang := _rand() * TAU
		var dist := 90.0 + _rand() * 150.0
		var cand := bus + Vector2(sin(ang), cos(ang)) * dist
		var s := sample(cand.x, cand.y, 26.0, bus_yaw)
		if not s.is_empty() and int(s["n"]) >= 3:
			return _pick(s["center"], s["heading"])
	# nothing off to the side: fall back to the road around the bus
	var fallback := sample(bus.x, bus.y, 40.0, bus_yaw)
	if fallback.is_empty():
		return {}
	return _pick(fallback["center"], fallback["heading"])


func _pick(center: Vector2, heading: float) -> Dictionary:
	# with or against the road's (bus-resolved) direction, 50/50
	var h: float = heading if _rand() < 0.5 else heading + PI
	# keep left: the lane offset is left of the car's own heading
	var d := Vector2(sin(h), cos(h))
	var left := Vector2(d.y, -d.x)
	var lane := 2.4 + _rand() * 0.9
	return {"pos": center + left * lane, "heading": h}
