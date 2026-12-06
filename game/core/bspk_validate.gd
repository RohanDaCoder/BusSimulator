class_name BspkValidate
extends RefCounted
## .bspk shape validation — every manifest/map/bus/gameplay shape the
## engine reads, in ONE place (the other halves of the format: BspkPack is
## the container/loader, Bmsh is the binary codec). Pure statics.
##
## A pack passes when validate() + bus() + gameplay() all return "".
## Rejections are player-readable reasons — Game.load_pack_path shows
## them in the load screen's status line; the tests assert on their exact
## wording (tests/test_runner.gd::_run_invalid_packs), so change a string
## here and the battery fails until the docs table is updated too.
##
## The contract: missing keys are fine (the documented defaults apply);
## wrong-typed or truncated values are not. JSON null means "absent" (the
## reference packer writes null where a section has no data — real packs
## carry "terrain": null, "spawn": null, "sky_color": null).


## A number (JSON ints and floats both).
static func is_num(v) -> bool:
	return typeof(v) == TYPE_FLOAT or typeof(v) == TYPE_INT


## `d[key]` coerced to a numeric array of at least `n` entries: a missing,
## wrong-typed or short entry degrades to the fallback instead of crashing
## (the loader validates; this is the safety net under to_transform).
static func nums(d: Dictionary, key: String, fallback: Array) -> Array:
	var v = d.get(key, fallback)
	if typeof(v) != TYPE_ARRAY:
		return fallback
	var out: Array = fallback.duplicate()
	for i in out.size():
		if i < (v as Array).size() and is_num((v as Array)[i]):
			out[i] = (v as Array)[i]
	return out


## `d[key]` must be a numeric array of at least `n` entries when present;
## returns "" when ok, else a reason naming the entry.
static func v_nums(d: Dictionary, key: String, n: int, where: String) -> String:
	if not d.has(key):
		return ""
	var v = d[key]
	if typeof(v) != TYPE_ARRAY or (v as Array).size() < n:
		return "%s: '%s' must be an array of %d numbers" % [where, key, n]
	for x in v:
		if not is_num(x):
			return "%s: '%s' must contain only numbers" % [where, key]
	return ""


## A transform value must be an object with well-formed pos/rot/scale.
static func v_transform_pt(t, where: String) -> String:
	if typeof(t) != TYPE_DICTIONARY:
		return "%s: 'transform' must be an object" % where
	var r := v_nums(t, "pos", 3, where)
	if r != "":
		return r
	r = v_nums(t, "rot", 4, where)
	if r != "":
		return r
	return v_nums(t, "scale", 3, where)


## Validate the manifest + map sections. Mutates `manifest`/`map` only to
## strip JSON-null sections and coerce a very old bare-string "buses" into
## a one-element list (both documented compat conventions).
static func validate(manifest: Dictionary, map: Dictionary) -> String:
	# JSON null means "absent" in pack sections: the reference packer writes
	# null where a section has no data. Strip them first so every check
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
				var r := v_transform_pt(e["transform"], where)
				if r != "":
					return r

	# --- map: placed zones (both key spellings; see BspkPack.map_list) ---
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
				var r := v_nums(e, "pos", 3, "map '%s'[%d]" % [k, i])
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
			var r := v_nums(e, "pos", 3, where)
			if r != "":
				return r
			if e.has("radius") and not is_num(e["radius"]):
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
		var r := v_nums(t, "size", 3, "map 'terrain'")
		if r != "":
			return r
		r = v_nums(t, "pos", 3, "map 'terrain'")
		if r != "":
			return r
		if t.has("mesh") and typeof(t["mesh"]) != TYPE_STRING:
			return "map 'terrain': 'mesh' must be a string"
	if map.has("heightmap"):
		var hm = map["heightmap"]
		if typeof(hm) != TYPE_DICTIONARY:
			return "map 'heightmap' must be an object"
		for k in ["w", "h", "cell", "y_min", "y_scale"]:
			if hm.has(k) and not is_num(hm[k]):
				return "map 'heightmap': '%s' must be a number" % k
		if hm.has("file") and typeof(hm["file"]) != TYPE_STRING:
			return "map 'heightmap': 'file' must be a string"
	var rc := v_nums(map, "sky_color", 3, "map")
	if rc != "":
		return rc
	rc = v_nums(map, "ambient_color", 3, "map")
	if rc != "":
		return rc
	if map.has("spawn"):
		var sp = map["spawn"]
		if typeof(sp) != TYPE_DICTIONARY:
			return "map 'spawn' must be an object"
		var r := v_nums(sp, "pos", 3, "map 'spawn'")
		if r != "":
			return r
		r = v_nums(sp, "rot", 4, "map 'spawn'")
		if r != "":
			return r
	if map.has("stop_names") and typeof(map["stop_names"]) != TYPE_ARRAY:
		return "map 'stop_names' must be a list"
	if map.has("grass_texture") and typeof(map["grass_texture"]) != TYPE_STRING:
		return "map 'grass_texture' must be a string"
	return ""


## Validate a parsed bus.json + parts.json pair (`where` names the bus for
## the reason strings, e.g. bus 'PMV Mercedes').
static func bus(bus_def: Dictionary, bus_parts: Array, where: String) -> String:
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
			var r := v_nums(w, "pos", 3, "%s wheels[%d]" % [where, i])
			if r != "":
				return r
	for i in bus_parts.size():
		var part = bus_parts[i]
		if typeof(part) != TYPE_DICTIONARY:
			return "%s: parts[%d] is not an object" % [where, i]
		var pt = part.get("transform", null)
		if pt != null:
			var r2 := v_transform_pt(pt, "%s parts[%d]" % [where, i])
			if r2 != "":
				return r2
	return ""


## Validate a parsed gameplay.json (the economy values Game.cfg reads).
static func gameplay(g: Dictionary) -> String:
	for k in ["fare", "crash_cost", "start_money", "board_batch",
			"fuel_refill_cost", "spbu_refill_cost"]:
		if g.has(k) and not is_num(g[k]):
			return "gameplay '%s' must be a number" % k
	if g.has("currency_symbol") and typeof(g["currency_symbol"]) != TYPE_STRING:
		return "gameplay 'currency_symbol' must be a string"
	return ""
