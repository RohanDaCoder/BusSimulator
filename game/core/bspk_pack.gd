class_name BspkPack
extends RefCounted
## .bspk asset-pack container and loader — port of src/pack.rs (the Bevy
## engine this rewrite replaced). The engine ships no content (reVC model):
## every bus, map, texture and sound comes from the player's own .bspk,
## built from their own XAPK with tools/bussid_pack.py (>= 0.4, format 2).
##
## The format is split in three (one responsibility each):
##   BspkPack (this file)   container: open/stage, preload, queries, the
##                          Unity->engine transform convention
##   BspkValidate           every manifest/map/bus/gameplay shape check
##   Bmsh                  the binary codec: meshes, images, bounding boxes
##
## Pack layout (a ZIP — Godot reads ZIP packs natively through
## ProjectSettings.load_resource_pack; DEFLATE entries included, verified
## against packer 0.5 output):
##   manifest.json            format/name/buses/map/audio/gameplay pointers
##   buses/<id>/bus.json      name, dims, wheels, max speed
##   buses/<id>/parts.json    visual parts: mesh + texture/color + transform
##   buses/<id>/p*.bmsh       binary mesh (see Bmsh.parse)
##   buses/<id>/t*.png        RGBA livery textures
##   map/m*.bmsh, map/t*.png  every unique mesh + texture in the map scene
##   map/terrain.bmsh         terrain heightmap mesh (when extractable)
##   audio/horn.wav, audio/engine.wav
##   gameplay.json            fare / costs / economy values
##
## Coordinates: Unity is left-handed, the engine right-handed. The packer
## exports meshes with X negated (winding reversed for Bevy's CCW front
## faces), so to_transform() mirrors positions on X and conjugates the
## quaternion — and Bmsh.parse() flips the winding once more, because Godot
## renders clockwise front faces. Pack world and engine world stay in
## exact 1:1 correspondence.
##
## Validation: every shape the engine reads is checked (BspkValidate)
## BEFORE anything consumes it. A malformed pack is REJECTED with a
## readable reason (load_from_path sets last_load_error; the load screen
## shows it and stays open for another try) — never crashed on. Missing
## keys are fine (the documented defaults apply); wrong-typed or truncated
## values are not.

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
	var m := Bmsh.parse(files.get(id, PackedByteArray()))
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
	var img := Bmsh.decode_image(bytes) if not bytes.is_empty() else null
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


## ------------------------------------------------------- the load pipeline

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
	var reason := BspkValidate.validate(manifest, map)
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
	var reason := BspkValidate.gameplay(gameplay)
	if reason != "":
		return reason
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
	var reason := BspkValidate.bus(bus_def, bus_parts, "bus '%s'" % bus_name())
	if reason != "":
		return reason
	for part in bus_parts:
		_preload_file(str(part.get("mesh", "")))
		_preload_file(str(part.get("texture", "")))
	Debug.dlog("[pack] bus '%s': %d parts, %d wheels, dims %s" % [
		bus_name(), bus_parts.size(), (bus_def.get("wheels", []) as Array).size(),
		str(bus_def.get("dims", {}))])
	return ""


## ------------------------------------------------------- transforms

## Unity LH -> engine RH mirror: negate X, conjugate the quaternion
## (matches the packer's mesh export with X negated + winding reversed).
## The mesh half of this convention is Bmsh.parse.
static func to_transform(d: Dictionary) -> Transform3D:
	var pos := BspkValidate.nums(d, "pos", [0.0, 0.0, 0.0])
	var rot := BspkValidate.nums(d, "rot", [0.0, 0.0, 0.0, 1.0])
	var scale := BspkValidate.nums(d, "scale", [1.0, 1.0, 1.0])
	var q := Quaternion(float(rot[0]), -float(rot[1]), -float(rot[2]), float(rot[3]))
	var b := Basis(q).scaled(Vector3(float(scale[0]), float(scale[1]), float(scale[2])))
	return Transform3D(b, Vector3(-float(pos[0]), float(pos[1]), float(pos[2])))
