extends RefCounted
## Invalid .bspk variant writer — the fixture half of the rejection
## battery: writes packs with malformed manifests, corrupt bus/gameplay
## files and missing entries to user://invalid_<name>.bspk. The checks
## that load these and demand a rejection live in test_invalid_packs.gd.

const ZipWriter := preload("res://tests/helpers/zip_writer.gd")
const BmshBuilder := preload("res://tests/helpers/bmsh_builder.gd")


## A minimal manifest whose `map` section is replaced by `map_section`
## (the battery varies it one shape at a time).
static func map_manifest(map_section) -> Dictionary:
	return {"format": 2, "name": "X", "buses": ["buses/bus0"], "map": map_section}


## The base files every variant shares (one valid bus + one mesh).
static func base_bus_files() -> Dictionary:
	var quad := [
		Vector3(-1.0, 0.0, -1.0), Vector3(1.0, 0.0, -1.0),
		Vector3(1.0, 0.0, 1.0), Vector3(-1.0, 0.0, 1.0),
	]
	return {
		"buses/bus0/bus.json": JSON.stringify({"name": "Test Bus",
				"dims": {"length": 10.0, "width": 2.5, "height": 3.0},
				"max_speed_kmh": 80.0, "wheels": []}).to_utf8_buffer(),
		"buses/bus0/parts.json": JSON.stringify([]).to_utf8_buffer(),
		"map/m1.bmsh": BmshBuilder.build(3, quad, [0, 1, 2, 0, 2, 3]),
	}


## Writes an invalid pack: `manifest` is a Dictionary/Array (stringified),
## a raw String (verbatim bytes) or null (the entry is omitted); `extra`
## overrides entries (corrupt bus.json, gameplay.json...).
## Returns the GLOBALIZED path of the written pack.
static func write_variant(name: String, manifest, extra: Dictionary = {}) -> String:
	var path := ProjectSettings.globalize_path("user://invalid_%s.bspk" % name)
	var entries := base_bus_files()
	if manifest is Dictionary or manifest is Array:
		entries["manifest.json"] = JSON.stringify(manifest).to_utf8_buffer()
	elif manifest is String:
		entries["manifest.json"] = (manifest as String).to_utf8_buffer()
	for k in extra.keys():
		entries[k] = extra[k]
	ZipWriter.write(path, entries)
	return path
