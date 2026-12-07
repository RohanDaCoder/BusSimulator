extends TestCase
## The invalid-pack rejection battery: every malformed shape that used to
## take the engine down must be REJECTED with a player-readable reason —
## never a crash (the load screen shows exactly that string). Old-pack
## compat (bare-string "buses", JSON-null sections) must keep loading.
## Variants are written by helpers/invalid_pack.gd.

const InvalidPack := preload("res://tests/helpers/invalid_pack.gd")

func run() -> void:
	print("=== invalid packs: rejected with a reason, never crashed ===")
	# a file that is not a zip at all
	var garbage := ProjectSettings.globalize_path("user://invalid_garbage.bspk")
	var f := FileAccess.open(garbage, FileAccess.WRITE)
	f.store_string("this is definitely not a zip archive")
	f.close()
	_check("reject: not a zip archive",
			BspkPack.load_from_path(garbage) == null and BspkPack.last_load_error != "")

	# container / manifest level
	_rejects("no manifest.json", null)
	_rejects("garbage manifest", "{ this is not json")
	_rejects("manifest not an object", [1, 2, 3])
	_rejects("map is a string", InvalidPack.map_manifest("jakarta"), {}, "must be an object")
	_rejects("buses is a number", {"format": 2, "buses": 7})

	# map section shapes
	_rejects("instances not a list", InvalidPack.map_manifest({"instances": "many"}))
	_rejects("instance not an object", InvalidPack.map_manifest({"instances": ["oops"]}))
	_rejects("instance short pos", InvalidPack.map_manifest({"instances": [
			{"mesh": "map/m1.bmsh", "transform": {"pos": [1.0, 2.0]}}]}), {}, "pos")
	_rejects("stops short pos", InvalidPack.map_manifest({"stops": [{"name": "X", "pos": [1.0]}]}))
	_rejects("solids not a list", InvalidPack.map_manifest({"solids": 5}))
	_rejects("sky_color is a string", InvalidPack.map_manifest({"sky_color": "blue"}))
	_rejects("spawn short rot", InvalidPack.map_manifest({"spawn": {"pos": [0, 0, 0], "rot": [0.0, 1.0]}}))
	_rejects("heightmap is a string", InvalidPack.map_manifest({"heightmap": "nope"}))
	_rejects("terrain is a string", InvalidPack.map_manifest({"terrain": "flat"}))

	# declared but corrupt bus / gameplay files
	_rejects("bus.json garbage", {"format": 2, "buses": ["buses/bus0"]},
			{"buses/bus0/bus.json": "not json".to_utf8_buffer()})
	_rejects("wheels is a string", {"format": 2, "buses": ["buses/bus0"]},
			{"buses/bus0/bus.json": JSON.stringify({"name": "B", "wheels": "none"}).to_utf8_buffer()})
	_rejects("parts entry not an object", {"format": 2, "buses": ["buses/bus0"]},
			{"buses/bus0/parts.json": JSON.stringify(["oops"]).to_utf8_buffer()})
	_rejects("gameplay fare is a string", {"format": 2, "gameplay": "gameplay.json"},
			{"gameplay.json": JSON.stringify({"fare": "3500"}).to_utf8_buffer()})

	# a missing file
	_check("reject: no such file",
			BspkPack.load_from_path(ProjectSettings.globalize_path("user://nope.bspk")) == null
			and BspkPack.last_load_error != "")

	# very old packs wrote the bare bus id instead of a list — still loads
	var old := BspkPack.load_from_path(InvalidPack.write_variant("old_bare_bus", {"format": 2, "buses": "bus0"}))
	_check("compat: bare-string 'buses' (very old packs) loads", old != null and old.has_bus)

	# the reference packer writes JSON null where a section has no data
	# (real packs carry "terrain": null, "spawn": null, "sky_color": null)
	# — null means ABSENT, these must load, not reject
	var nulls := BspkPack.load_from_path(InvalidPack.write_variant("null_sections", InvalidPack.map_manifest(
			{"terrain": null, "heightmap": null, "spawn": null, "sky_color": null})))
	_check("compat: JSON-null sections mean absent (real packer output)", nulls != null)


## The pack must be rejected AND carry a player-readable reason (optionally
## matching `wants`) — the load screen shows exactly this string.
func _rejects(name: String, manifest, extra: Dictionary = {}, wants := "") -> void:
	var p := BspkPack.load_from_path(InvalidPack.write_variant(name, manifest, extra))
	var ok := p == null and BspkPack.last_load_error != ""
	if ok and wants != "":
		ok = BspkPack.last_load_error.contains(wants)
	_check("reject: %s" % name, ok)
	if p == null and not ok:
		print("       (reason: %s)" % BspkPack.last_load_error)
