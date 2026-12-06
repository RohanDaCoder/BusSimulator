class_name BspkPack
extends RefCounted
## .bspk asset-pack reader — port of src/pack.rs (the Bevy engine this
## rewrite replaced). The engine ships no content (reVC model): every bus,
## map, texture and sound comes from the player's own .bspk, built from
## their own XAPK with tools/bussid_pack.py (>= 0.4, format 2).
##
## Pack layout (a ZIP — Godot reads ZIP packs natively through
## ProjectSettings.load_resource_pack; DEFLATE entries included, verified
## against packer 0.5 output):
##   manifest.json            format/name/buses/map/audio/gameplay pointers
##   buses/<id>/bus.json      name, dims, wheels, max speed
##   buses/<id>/parts.json    visual parts: mesh + texture/color + transform
##   buses/<id>/p*.bmsh       binary mesh (see parse_bmsh)
##   buses/<id>/t*.png        RGBA livery textures
##   map/m*.bmsh, map/t*.png  every unique mesh + texture in the map scene
##   map/terrain.bmsh         terrain heightmap mesh (when extractable)
##   audio/horn.wav, audio/engine.wav
##   gameplay.json            fare / costs / economy values
##
## Coordinates: Unity is left-handed, the engine right-handed. The packer
## exports meshes with X negated (winding reversed for Bevy's CCW front
## faces), so to_transform() mirrors positions on X and conjugates the
## quaternion — and parse_bmsh flips the winding once more, because Godot
## renders clockwise front faces. Pack world and engine world stay in
## exact 1:1 correspondence.
##
## Validation: every shape the engine reads (manifest, map sections, bus
## files, gameplay values, transforms) is checked in _validate/_load_* BEFORE
## anything consumes it. A malformed pack is REJECTED with a readable reason
## (load_from_path sets last_load_error; the load screen shows it and stays
## open for another try) — never crashed on. Missing keys are fine (the
## documented defaults apply); wrong-typed or truncated values are not.

const BMSH_MAGIC := 0x48534D42  # "BMSH" as little-endian u32

var manifest: Dictionary = {}
var map: Dictionary = {}
var gameplay: Dictionary = {}
## every manifest-referenced file, pack path -> bytes (PACK_FILES parity).
var files: Dictionary = {}
var source_path := ""
var has_bus := false
var bus_def: Dictionary = {}   # buses/<id>/bus.json
var bus_parts: Array = []     # buses/<id>/parts.json

var _height: Dictionary = {}              # heightmap def
var _height_data: PackedInt32Array = PackedInt32Array()  # u16 grid
var _meshes: Dictionary = {}             # mesh id -> ArrayMesh (null = bad)
var _mats: Dictionary = {}               # material key -> StandardMaterial3D


## The reason the last load was rejected ("" when the last load succeeded).
## Game.load_pack_path surfaces this to the player; the tests assert on it.
static var last_load_error := ""


## Load a .bspk from a filesystem path. Returns null on any failure — a
## malformed pack is rejected with a reason in last_load_error, never a
## crash.
static func load_from_path(path: String) -> BspkPack:
	last_load_error = ""
	var p := BspkPack.new()
	if p._open(path):
		return p
	return null


## Fail a load with a player-readable reason (returns false for _open).
func _reject(reason: String) -> bool:
	last_load_error = reason
	push_error("[pack] rejected '%s' — %s" % [source_path, reason])
	return false


## ------------------------------------------------------------------ queries

func file(path: String) -> PackedByteArray:
	return files.get(path, PackedByteArray())


## A map exists when the pack carries scene instances or terrain.
func has_scene() -> bool:
	return not map.get("instances", []).is_empty() or map.has("terrain")


## The pack can drive: a bus AND a scene.
func can_drive() -> bool:
	return has_bus and has_scene()


func map_name() -> String:
	return str(map.get("name", "unnamed map"))


func bus_name() -> String:
	if has_bus:
		return str(bus_def.get("name", "no bus"))
	return "no bus"


## A list value out of the map section, canonical English key first, legacy
## key as the fallback: "stops"/"haltes", "fuel_stations"/"spbu". Packs
## written by older packers keep loading; new packs use the English keys.
static func map_list(map: Dictionary, canonical: String, legacy: String) -> Array:
	var v = map.get(canonical, null)
	if typeof(v) == TYPE_ARRAY:
		return v
	var lv = map.get(legacy, null)
	return lv if typeof(lv) == TYPE_ARRAY else []


func stop_name(index: int) -> String:
	var stops: Array = map_list(map, "stops", "haltes")
	if index >= 0 and index < stops.size():
		return str(stops[index].get("name", "Stop"))
	var pool: Array = map.get("stop_names", [])
	if not pool.is_empty():
		return str(pool[index % pool.size()])
	return "Stop %d" % (index + 1)


## Ground height at an ENGINE position (X mirrored like all scene data),
## bilinear over the pack's u16 grid. 0.0 when the pack has no grid.
func ground_height(x: float, z: float) -> float:
	if _height.is_empty() or _height_data.is_empty():
		return 0.0
	var w := int(_height["w"])
	var h := int(_height["h"])
	var cell := float(_height["cell"])
	var y_scale := float(_height["y_scale"])
	if w == 0 or h == 0 or cell <= 0.0 or y_scale <= 0.0:
		return 0.0
	var fx := (0.0 - x - float(_height["x0"])) / cell - 0.5  # engine X mirrors Unity X
	var fz := (z - float(_height["z0"])) / cell - 0.5
	var cx := floori(fx)
	var cz := floori(fz)
	var tx := fx - cx
	var tz := fz - cz
	var h00 := _hg(w, h, cx, cz)
	var h10 := _hg(w, h, cx + 1, cz)
	var h01 := _hg(w, h, cx, cz + 1)
	var h11 := _hg(w, h, cx + 1, cz + 1)
	var g := h00 * (1.0 - tx) * (1.0 - tz) + h10 * tx * (1.0 - tz) \
			+ h01 * (1.0 - tx) * tz + h11 * tx * tz
	return float(_height["y_min"]) + g * y_scale


func _hg(w: int, h: int, ix: int, iz: int) -> float:
	var cx := clampi(ix, 0, w - 1)
	var cz := clampi(iz, 0, h - 1)
	return float(_height_data[cz * w + cx])


## Mesh by pack path, cached (failures cache as null — a bad mesh never
## retries on every world rebuild).
func get_mesh(id: String) -> ArrayMesh:
	if id == "":
		return null
	if _meshes.has(id):
		return _meshes[id]
	var m := parse_bmsh(files.get(id, PackedByteArray()))
	_meshes[id] = m
	return m


## Material for a scene/bus part: pack texture when the file exists, else
## the part's plain color, else neutral gray. Cached per (texture, color).
func get_instance_material(texture_id: String, color) -> StandardMaterial3D:
	var key := "%s|%s" % [texture_id, str(color)]
	if _mats.has(key):
		return _mats[key]
	var mat := StandardMaterial3D.new()
	mat.roughness = 0.72
	var bytes: PackedByteArray = files.get(texture_id, PackedByteArray())
	var img := decode_image(bytes) if not bytes.is_empty() else null
	if img != null:
		mat.albedo_texture = ImageTexture.create_from_image(img)
		mat.albedo_color = Color.WHITE
	elif typeof(color) == TYPE_ARRAY and (color as Array).size() >= 3:
		var c: Array = color
		mat.albedo_color = Color(float(c[0]), float(c[1]), float(c[2]))
	else:
		mat.albedo_color = Color(0.8, 0.8, 0.8)
	_mats[key] = mat
	return mat


## ------------------------------------------------------------------ validation

## A number (JSON ints and floats both).
static func _is_num(v) -> bool:
	return typeof(v) == TYPE_FLOAT or typeof(v) == TYPE_INT


## `d[key]` coerced to a numeric array of at least `n` entries: a missing,
## wrong-typed or short entry degrades to the fallback instead of crashing
## (the loader validates; this is the safety net under to_transform).
static func _nums(d: Dictionary, key: String, fallback: Array) -> Array:
	var v = d.get(key, fallback)
	if typeof(v) != TYPE_ARRAY:
		return fallback
	var out: Array = fallback.duplicate()
	for i in out.size():
		if i < (v as Array).size() and _is_num((v as Array)[i]):
			out[i] = (v as Array)[i]
	return out


## `d[key]` must be a numeric array of at least `n` entries when present;
## returns "" when ok, else a reason naming the entry.
static func _v_nums(d: Dictionary, key: String, n: int, where: String) -> String:
	if not d.has(key):
		return ""
	var v = d[key]
	if typeof(v) != TYPE_ARRAY or (v as Array).size() < n:
		return "%s: '%s' must be an array of %d numbers" % [where, key, n]
	for x in v:
		if not _is_num(x):
			return "%s: '%s' must contain only numbers" % [where, key]
	return ""


## A transform value must be an object with well-formed pos/rot/scale.
static func _v_transform_pt(t, where: String) -> String:
	if typeof(t) != TYPE_DICTIONARY:
		return "%s: 'transform' must be an object" % where
	var r := _v_nums(t, "pos", 3, where)
	if r != "":
		return r
	r = _v_nums(t, "rot", 4, where)
	if r != "":
		return r
	return _v_nums(t, "scale", 3, where)


## Validate every shape the engine reads. Returns "" when the pack is
## structurally sound, else a player-readable reason. Missing keys are fine
## (the documented defaults apply); wrong-typed or truncated values are not.
func _validate() -> String:
	# JSON null means "absent" in pack sections: the reference packer writes
	# null where a section has no data (real packs carry "terrain": null,
	# "spawn": null, "sky_color": null...). Strip them first so every check
	# below — and every consumer after — sees a plain missing key.
	for d in [manifest, map]:
		for k in d.keys():
			if typeof(d[k]) == TYPE_NIL:
				d.erase(k)
	# --- manifest ---
	var buses_v = manifest.get("buses", [])
	if typeof(buses_v) == TYPE_STRING:
		# very old packs wrote the bare bus id, not a list — accept that
		buses_v = [buses_v]
		manifest["buses"] = buses_v
	if typeof(buses_v) != TYPE_ARRAY:
		return "manifest 'buses' must be a list of bus directories"
	for b in buses_v:
		if typeof(b) != TYPE_STRING:
			return "manifest 'buses' entries must be strings"
	if manifest.has("map") and typeof(manifest["map"]) != TYPE_DICTIONARY:
		return "manifest 'map' must be an object"
	if manifest.has("audio") and typeof(manifest["audio"]) != TYPE_DICTIONARY:
		return "manifest 'audio' must be an object"
	if manifest.has("gameplay") and typeof(manifest["gameplay"]) != TYPE_STRING:
		return "manifest 'gameplay' must be a path string"

	# --- map: the scene instances ---
	if map.has("instances"):
		var iv = map["instances"]
		if typeof(iv) != TYPE_ARRAY:
			return "map 'instances' must be a list"
		for i in (iv as Array).size():
			var e = (iv as Array)[i]
			if typeof(e) != TYPE_DICTIONARY:
				return "map instances[%d] is not an object" % i
			var where := "map instances[%d] ('%s')" % [i, str(e.get("name", "?"))]
			if e.has("mesh") and typeof(e["mesh"]) != TYPE_STRING:
				return "%s: 'mesh' must be a string" % where
			if e.has("transform"):
				var r := _v_transform_pt(e["transform"], where)
				if r != "":
					return r

	# --- map: placed zones (both key spellings; see map_list) ---
	for pair in [["stops", "haltes"], ["fuel_stations", "spbu"]]:
		for k in pair:
			if not map.has(k):
				continue
			var v = map[k]
			if typeof(v) != TYPE_ARRAY:
				return "map '%s' must be a list" % k
			for i in (v as Array).size():
				var e = (v as Array)[i]
				if typeof(e) != TYPE_DICTIONARY:
					return "map '%s'[%d] is not an object" % [k, i]
				var r := _v_nums(e, "pos", 3, "map '%s'[%d]" % [k, i])
				if r != "":
					return r
	if map.has("solids"):
		var sv = map["solids"]
		if typeof(sv) != TYPE_ARRAY:
			return "map 'solids' must be a list"
		for i in (sv as Array).size():
			var e = (sv as Array)[i]
			if typeof(e) != TYPE_DICTIONARY:
				return "map 'solids'[%d] is not an object" % i
			var where := "map 'solids'[%d]" % i
			var r := _v_nums(e, "pos", 3, where)
			if r != "":
				return r
			if e.has("radius") and not _is_num(e["radius"]):
				return "%s: 'radius' must be a number" % where

	# --- map: traffic, terrain, heightmap, spawn, colors, names ---
	if map.has("traffic"):
		var tv = map["traffic"]
		if typeof(tv) != TYPE_ARRAY:
			return "map 'traffic' must be a list"
		for i in (tv as Array).size():
			var e = (tv as Array)[i]
			if typeof(e) != TYPE_DICTIONARY:
				return "map 'traffic'[%d] is not an object" % i
			if e.has("mesh") and typeof(e["mesh"]) != TYPE_STRING:
				return "map 'traffic'[%d]: 'mesh' must be a string" % i
	if map.has("terrain"):
		var t = map["terrain"]
		if typeof(t) != TYPE_DICTIONARY:
			return "map 'terrain' must be an object"
		var r := _v_nums(t, "size", 3, "map 'terrain'")
		if r != "":
			return r
		r = _v_nums(t, "pos", 3, "map 'terrain'")
		if r != "":
			return r
		if t.has("mesh") and typeof(t["mesh"]) != TYPE_STRING:
			return "map 'terrain': 'mesh' must be a string"
	if map.has("heightmap"):
		var hm = map["heightmap"]
		if typeof(hm) != TYPE_DICTIONARY:
			return "map 'heightmap' must be an object"
		for k in ["w", "h", "cell", "y_min", "y_scale"]:
			if hm.has(k) and not _is_num(hm[k]):
				return "map 'heightmap': '%s' must be a number" % k
		if hm.has("file") and typeof(hm["file"]) != TYPE_STRING:
			return "map 'heightmap': 'file' must be a string"
	var rc := _v_nums(map, "sky_color", 3, "map")
	if rc != "":
		return rc
	rc = _v_nums(map, "ambient_color", 3, "map")
	if rc != "":
		return rc
	if map.has("spawn"):
		var sp = map["spawn"]
		if typeof(sp) != TYPE_DICTIONARY:
			return "map 'spawn' must be an object"
		var r := _v_nums(sp, "pos", 3, "map 'spawn'")
		if r != "":
			return r
		r = _v_nums(sp, "rot", 4, "map 'spawn'")
		if r != "":
			return r
	if map.has("stop_names") and typeof(map["stop_names"]) != TYPE_ARRAY:
		return "map 'stop_names' must be a list"
	if map.has("grass_texture") and typeof(map["grass_texture"]) != TYPE_STRING:
		return "map 'grass_texture' must be a string"
	return ""


## ------------------------------------------------------------------ loading

func _open(path: String) -> bool:
	source_path = path
	if not FileAccess.file_exists(path):
		return _reject("no such file: %s" % path)
	# NOTE: res:// overlay persists for the process lifetime — entries from
	# a previously loaded pack linger. Files are only ever read through the
	# CURRENT manifest's paths, so staleness is harmless in practice.
	var zip_path := _stage_zip(path)
	if zip_path == "" or not ProjectSettings.load_resource_pack(zip_path, true):
		return _reject("not a valid .bspk (ZIP) archive")
	var t0 := Time.get_ticks_msec()
	var mbytes := _read("manifest.json")
	if mbytes.is_empty():
		return _reject("no manifest.json inside — not a .bspk pack")
	# parse into an untyped local first: parse_string returns null on garbage
	# or an Array on valid-but-wrong JSON, and assigning either into the
	# typed `manifest` Dictionary is itself a script crash (this was the
	# original invalid-pack crash)
	var parsed = JSON.parse_string(mbytes.get_string_from_utf8())
	if typeof(parsed) != TYPE_DICTIONARY:
		return _reject("manifest.json is not a JSON object")
	manifest = parsed
	var map_v = manifest.get("map", {})
	map = map_v if typeof(map_v) == TYPE_DICTIONARY else {}

	# Validate every shape the engine reads before anything consumes it: a
	# malformed pack is rejected here with a readable reason instead of
	# crashing the world build later.
	var reason := _validate()
	if reason != "":
		return _reject(reason)

	Debug.dlog("[pack] manifest ok: '%s' (format %s, packer %s, unity %s, buses %s)" % [
			str(manifest.get("name", "?")), str(manifest.get("format", "?")),
			str(manifest.get("packer", "-")), str(manifest.get("unity_version", "-")),
			str(manifest.get("buses", []))])
	_load_heightmap()
	_preload_map_files()
	reason = _load_gameplay()
	if reason != "":
		return _reject(reason)
	reason = _load_bus()
	if reason != "":
		return _reject(reason)
	Debug.dlog("[pack] map '%s': %d instances, %d stops, %d fuel stations, %d solids, terrain %s, traffic %d, spawn %s, heightmap %s" % [
		map_name(), map.get("instances", []).size(), map_list(map, "stops", "haltes").size(),
		map_list(map, "fuel_stations", "spbu").size(), map.get("solids", []).size(),
			str(map.has("terrain")), map.get("traffic", []).size(),
			str(map.has("spawn")), str(_height.is_empty() == false)])
	Debug.dlog("[pack] parsed in %d ms" % (Time.get_ticks_msec() - t0))
	return true


func _read(path: String) -> PackedByteArray:
	return FileAccess.get_file_as_bytes("res://" + path)


## Godot's pack loader only accepts paths ending in .pck or .zip — stage
## the .bspk (itself a ZIP) to a stable user:// path and load that one.
func _stage_zip(path: String) -> String:
	if path.ends_with(".zip") or path.ends_with(".pck"):
		return path
	var target := ProjectSettings.globalize_path("user://_loaded_pack.zip")
	var abs_path := ProjectSettings.globalize_path(path)
	if abs_path == target:
		return target
	if DirAccess.copy_absolute(abs_path, target) != OK:
		push_error("[pack] cannot stage '%s' for loading" % path)
		return ""
	return target


func _preload_file(path: String) -> void:
	if path != "" and not files.has(path):
		files[path] = _read(path)


func _preload_map_files() -> void:
	for inst in map.get("instances", []):
		_preload_file(str(inst.get("mesh", "")))
		_preload_file(str(inst.get("texture", "")))
	var terrain_v = map.get("terrain", {})
	var terrain: Dictionary = terrain_v if typeof(terrain_v) == TYPE_DICTIONARY else {}
	if not terrain.is_empty():
		_preload_file(str(terrain.get("mesh", "")))
		_preload_file(str(terrain.get("texture", "")))
	_preload_file(str(map.get("grass_texture", "")))
	for t in map.get("traffic", []):
		_preload_file(str(t.get("mesh", "")))
		_preload_file(str(t.get("texture", "")))
	if map.has("heightmap"):
		_preload_file(str(map["heightmap"].get("file", "")))
	var audio_v = manifest.get("audio", {})
	var audio: Dictionary = audio_v if typeof(audio_v) == TYPE_DICTIONARY else {}
	_preload_file(str(audio.get("horn", "")))
	_preload_file(str(audio.get("engine", "")))


func _load_heightmap() -> void:
	var hm_v = map.get("heightmap", {})
	var hm: Dictionary = hm_v if typeof(hm_v) == TYPE_DICTIONARY else {}
	if hm.is_empty():
		return
	var bytes: PackedByteArray = _read(str(hm.get("file", "")))
	var w := int(hm.get("w", 0))
	var h := int(hm.get("h", 0))
	var n := w * h
	if w <= 0 or h <= 0 or bytes.size() < n * 2:
		Debug.dlog("[pack] heightmap file truncated — no ground grid")
		return
	var buf := StreamPeerBuffer.new()
	buf.data_array = bytes
	var data := PackedInt32Array()
	data.resize(n)
	for i in n:
		data[i] = buf.get_u16()
	_height = hm
	_height_data = data
	Debug.dlog("[pack] height grid %dx%d (cell %s m, y_min %s, y_scale %s)" % [
			w, h, str(hm.get("cell", 0)), str(hm.get("y_min", 0)), str(hm.get("y_scale", 0))])


func _load_gameplay() -> String:
	var path := str(manifest.get("gameplay", ""))
	if path == "":
		return ""
	_preload_file(path)
	var g = JSON.parse_string(files.get(path, PackedByteArray()).get_string_from_utf8())
	if typeof(g) != TYPE_DICTIONARY:
		return "'%s' is not valid gameplay JSON (expected an object)" % path
	gameplay = g
	for k in ["fare", "crash_cost", "start_money", "board_batch",
			"fuel_refill_cost", "spbu_refill_cost"]:
		if gameplay.has(k) and not _is_num(gameplay[k]):
			return "gameplay '%s' must be a number" % k
	if gameplay.has("currency_symbol") and typeof(gameplay["currency_symbol"]) != TYPE_STRING:
		return "gameplay 'currency_symbol' must be a string"
	Debug.dlog("[pack] gameplay: fare %s, crash %s, start %s" % [
			str(gameplay.get("fare", "-")), str(gameplay.get("crash_cost", "-")),
			str(gameplay.get("start_money", "-"))])
	return ""


func _load_bus() -> String:
	var buses: Array = manifest.get("buses", [])
	if buses.is_empty():
		Debug.dlog("[pack] no bus in pack — this engine ships no buses of its own")
		return ""
	# packer 0.5 writes the full "buses/bus0" path, older packs the bare
	# "bus0" — accept both
	var dir := "buses/" + str(buses[0]).trim_prefix("buses/")
	_preload_file(dir + "/bus.json")
	_preload_file(dir + "/parts.json")
	var bj = JSON.parse_string(files.get(dir + "/bus.json", PackedByteArray()).get_string_from_utf8())
	var pj = JSON.parse_string(files.get(dir + "/parts.json", PackedByteArray()).get_string_from_utf8())
	if typeof(bj) != TYPE_DICTIONARY:
		return "bus '%s': bus.json is missing or not a JSON object" % dir
	if typeof(pj) != TYPE_ARRAY:
		return "bus '%s': parts.json is missing or not a JSON list" % dir
	bus_def = bj
	bus_parts = pj
	has_bus = true
	var where := "bus '%s'" % bus_name()
	if bus_def.has("dims") and typeof(bus_def["dims"]) != TYPE_DICTIONARY:
		return "%s: 'dims' must be an object" % where
	if bus_def.has("wheels"):
		var wv = bus_def["wheels"]
		if typeof(wv) != TYPE_ARRAY:
			return "%s: 'wheels' must be a list" % where
		for i in (wv as Array).size():
			var w = (wv as Array)[i]
			if typeof(w) != TYPE_DICTIONARY:
				return "%s: wheels[%d] is not an object" % [where, i]
			var r := _v_nums(w, "pos", 3, "%s wheels[%d]" % [where, i])
			if r != "":
				return r
	for i in bus_parts.size():
		var part = bus_parts[i]
		if typeof(part) != TYPE_DICTIONARY:
			return "%s: parts[%d] is not an object" % [where, i]
		var pt = part.get("transform", null)
		if pt != null:
			var r2 := _v_transform_pt(pt, "%s parts[%d]" % [where, i])
			if r2 != "":
				return r2
		_preload_file(str(part.get("mesh", "")))
		_preload_file(str(part.get("texture", "")))
	Debug.dlog("[pack] bus '%s': %d parts, %d wheels, dims %s" % [
			bus_name(), bus_parts.size(), (bus_def.get("wheels", []) as Array).size(),
			str(bus_def.get("dims", {}))])
	return ""


## ------------------------------------------------------- transforms + meshes

## Unity LH -> engine RH mirror: negate X, conjugate the quaternion
## (matches the packer's mesh export with X negated + winding reversed).
static func to_transform(d: Dictionary) -> Transform3D:
	var pos := _nums(d, "pos", [0.0, 0.0, 0.0])
	var rot := _nums(d, "rot", [0.0, 0.0, 0.0, 1.0])
	var scale := _nums(d, "scale", [1.0, 1.0, 1.0])
	var q := Quaternion(float(rot[0]), -float(rot[1]), -float(rot[2]), float(rot[3]))
	var b := Basis(q).scaled(Vector3(float(scale[0]), float(scale[1]), float(scale[2])))
	return Transform3D(b, Vector3(-float(pos[0]), float(pos[1]), float(pos[2])))


## Binary mesh format ("BMSH" v1), little-endian:
##   magic u32 | version u32 | flags u32 (1=normals, 2=uvs)
##   vertex_count u32 | index_count u32          <- 20-byte header
##   positions f32*3*N [normals f32*3*N] [uvs f32*2*N] indices u32*N
## Bevy meshes are CCW-front, Godot renders CW-front: the winding is
## flipped here (the packer already reversed it for Bevy once).
static func parse_bmsh(bytes: PackedByteArray) -> ArrayMesh:
	if bytes.size() < 20:
		return null
	var buf := StreamPeerBuffer.new()
	buf.data_array = bytes
	if buf.get_u32() != BMSH_MAGIC or buf.get_u32() != 1:
		return null
	var flags := buf.get_u32()
	var vertex_count := buf.get_u32()
	var index_count := buf.get_u32()
	if vertex_count == 0 or index_count == 0 or index_count % 3 != 0:
		return null
	var expected := 20 + vertex_count * 12
	if flags & 1:
		expected += vertex_count * 12
	if flags & 2:
		expected += vertex_count * 8
	expected += index_count * 4
	if bytes.size() < expected:
		return null

	# NOTE: never call buf.get_float() more than once inside a single
	# constructor call's argument list — the GDScript compiler treats the
	# identical subexpressions as one and the stream reads desynchronize
	# (verified: Vector3(get, get, get) yields (f1, f1, f2)). Read into
	# locals first.
	var positions := PackedVector3Array()
	positions.resize(vertex_count)
	for i in vertex_count:
		var vx := buf.get_float()
		var vy := buf.get_float()
		var vz := buf.get_float()
		positions[i] = Vector3(vx, vy, vz)
	var normals := PackedVector3Array()
	if flags & 1:
		normals.resize(vertex_count)
		for i in vertex_count:
			var nx := buf.get_float()
			var ny := buf.get_float()
			var nz := buf.get_float()
			var n := Vector3(nx, ny, nz)
			var l := n.length()
			normals[i] = n / l if l > 1e-6 else Vector3.UP
	var uvs := PackedVector2Array()
	if flags & 2:
		uvs.resize(vertex_count)
		for i in vertex_count:
			var uu := buf.get_float()
			var uvv := buf.get_float()
			uvs[i] = Vector2(uu, uvv)
	var indices := PackedInt32Array()
	indices.resize(index_count)
	for i in index_count:
		var idx := int(buf.get_u32())
		if idx < 0 or idx >= vertex_count:
			return null  # corrupt mesh (bad index) — fail, don't crash the frame
		indices[i] = idx

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = positions
	if flags & 1:
		arrays[Mesh.ARRAY_NORMAL] = normals
		if not uvs.is_empty():
			arrays[Mesh.ARRAY_TEX_UV] = uvs
		arrays[Mesh.ARRAY_INDEX] = _flip_winding(indices)
	else:
		# no normals: expand to per-face vertices and shade flat
		# (Bevy: duplicate_vertices + compute_flat_normals)
		var flat_pos := PackedVector3Array()
		var flat_nrm := PackedVector3Array()
		var flat_idx := PackedInt32Array()
		flat_pos.resize(index_count)
		flat_nrm.resize(index_count)
		flat_idx.resize(index_count)
		for t in index_count / 3:
			var a := indices[t * 3]
			var b := indices[t * 3 + 1]
			var c := indices[t * 3 + 2]
			var pa := positions[a]
			var pb := positions[c]  # b/c swapped: flip the winding here too
			var pc := positions[b]
			var n := (pb - pa).cross(pc - pa).normalized()
			flat_pos[t * 3] = pa
			flat_pos[t * 3 + 1] = pb
			flat_pos[t * 3 + 2] = pc
			for k in 3:
				flat_nrm[t * 3 + k] = n
				flat_idx[t * 3 + k] = t * 3 + k
		arrays[Mesh.ARRAY_VERTEX] = flat_pos
		arrays[Mesh.ARRAY_NORMAL] = flat_nrm
		arrays[Mesh.ARRAY_INDEX] = flat_idx

	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	if mesh.get_surface_count() == 0:
		return null
	return mesh


static func _flip_winding(indices: PackedInt32Array) -> PackedInt32Array:
	var out := PackedInt32Array(indices)
	var i := 0
	while i + 2 < out.size():
		var tmp := out[i + 1]
		out[i + 1] = out[i + 2]
		out[i + 2] = tmp
		i += 3
	return out


## Bounding-box size (x, y, z) of a BMSH mesh — spots collider gizmo parts
## whose scaled size dwarfs the actual bus. Vector3.ZERO on any failure
## (callers treat zero as "unknown, keep the part").
static func bmsh_size(bytes: PackedByteArray) -> Vector3:
	if bytes.size() < 20:
		return Vector3.ZERO
	if bytes.decode_u32(0) != BMSH_MAGIC:
		return Vector3.ZERO
	var nv := bytes.decode_u32(12)
	if nv == 0 or 20 + nv * 12 > bytes.size():
		return Vector3.ZERO
	var mn := Vector3(INF, INF, INF)
	var mx := Vector3(-INF, -INF, -INF)
	var o := 20
	for i in nv:
		# stateless reads at explicit offsets (StreamPeerBuffer.seek()
		# corrupts subsequent get_float() reads on 4.7.2 — do not use it)
		var fx := bytes.decode_float(o)
		var fy := bytes.decode_float(o + 4)
		var fz := bytes.decode_float(o + 8)
		var v := Vector3(fx, fy, fz)
		mn = mn.min(v)
		mx = mx.max(v)
		o += 12
	return mx - mn


## Decode a PNG or JPEG (the packer writes opaque map textures as JPEG and
## liveries as PNG).
static func decode_image(bytes: PackedByteArray) -> Image:
	if bytes.size() >= 4 and bytes[0] == 0x89 and bytes[1] == 0x50:
		var img := Image.new()
		if img.load_png_from_buffer(bytes) == OK:
			return img
	elif bytes.size() >= 2 and bytes[0] == 0xFF and bytes[1] == 0xD8:
		var img := Image.new()
		if img.load_jpg_from_buffer(bytes) == OK:
			return img
	return null
