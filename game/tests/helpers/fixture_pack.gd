extends RefCounted
## The synthetic .bspk fixture: a complete, valid format-2 pack built
## entirely in code (manifest, bus + parts, meshes, textures, heightmap,
## spawn) and written to user://test_fixture.bspk — the engine's own
## drivable pack from PACK_SPEC.md §12. CI needs no committed content
## because of this (AGENTS.md §2, the reVC model).
##
## Suites that read the fixture run AFTER test_pack_pipeline.gd — the
## runner's order guarantees the file exists.

const ZipWriter := preload("res://tests/helpers/zip_writer.gd")
const BmshBuilder := preload("res://tests/helpers/bmsh_builder.gd")

const PATH := "user://test_fixture.bspk"


## The manifest — the authoritative PACK_SPEC.md §12 shape.
static func manifest() -> Dictionary:
	return {
		"format": 2,
		"name": "Synthetic Test Pack",
		"packer": "fixture_pack",
		"buses": ["bus0"],
		"gameplay": "gameplay.json",
		"audio": {},
		"map": {
			"name": "testmap",
			"sky_color": [0.1, 0.2, 0.3],
			"ambient_color": [1.0, 1.0, 1.0],
			"instances": [
				{"mesh": "map/m1.bmsh", "texture": "map/t1.png", "name": "RoadFence-1",
					"transform": {"pos": [1.0, 0.0, 1.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [1.0, 1.0, 1.0]},
					"solid": true, "radius": 2.0},
				{"mesh": "map/m1.bmsh", "texture": "map/t1.png", "name": "House",
					"transform": {"pos": [10.0, 0.0, 10.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [1.0, 1.0, 1.0]},
					"solid": false, "radius": 0.0},
				{"mesh": "map/m1.bmsh", "texture": "map/t1.png", "name": "DepotWall",
					"transform": {"pos": [30.0, 0.0, 30.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [1.0, 1.0, 1.0]},
					"solid": true, "radius": 1.5},
				{"mesh": "map/m1.bmsh", "texture": "map/t1.png", "name": "Mall",
					"transform": {"pos": [4.0, 0.0, 4.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [1.0, 1.0, 1.0]},
					"solid": true, "radius": 10.0},
			],
			"stops": [{"name": "Depot Stop", "pos": [5.0, 0.0, 5.0]}],
			"fuel_stations": [{"name": "Depot Fuel", "pos": [-5.0, 0.0, -5.0]}],
			"solids": [{"pos": [5.0, 0.0, 5.0], "radius": 3.0},
				{"pos": [2.0, 8.0, 2.0], "radius": 3.0}],
			"traffic": [{"mesh": "map/car.bmsh", "color": [1.0, 0.0, 0.0, 1.0]}],
			"grass_texture": "map/grass.png",
			"terrain": {"size": [200.0, 10.0, 200.0], "pos": [0.0, 0.0, 0.0], "texture": "map/grass.png"},
			"heightmap": {"file": "map/heights.bin", "w": 2, "h": 2, "x0": 0.0, "z0": 0.0, "cell": 10.0, "y_min": 0.0, "y_scale": 1.0},
			"spawn": {"pos": [2.0, 0.0, 10.0], "rot": [0.0, 0.7071, 0.0, 0.7071]},
		},
	}


## Every zip entry of the pack, bytes ready.
static func entries() -> Dictionary:
	var png := Image.create(2, 2, false, Image.FORMAT_RGBA8)
	png.fill(Color.CRIMSON)
	var grass := Image.create(2, 2, false, Image.FORMAT_RGBA8)
	grass.fill(Color.DARK_GREEN)

	var quad := [
		Vector3(-1.0, 0.0, -1.0), Vector3(1.0, 0.0, -1.0),
		Vector3(1.0, 0.0, 1.0), Vector3(-1.0, 0.0, 1.0),
	]
	var big_slab := [
		Vector3(-5.0, -5.0, -5.0), Vector3(5.0, -5.0, -5.0),
		Vector3(5.0, 5.0, 5.0), Vector3(-5.0, 5.0, 5.0),
	]
	var heights := PackedByteArray()
	heights.resize(8)
	heights.encode_u16(0, 0)
	heights.encode_u16(2, 100)
	heights.encode_u16(4, 100)
	heights.encode_u16(6, 200)

	return {
		"manifest.json": JSON.stringify(manifest()).to_utf8_buffer(),
		"gameplay.json": JSON.stringify({"fare": 4200, "crash_cost": 9000, "start_money": 60000, "board_batch": 5, "fuel_refill_cost": 2500, "currency_symbol": "$"}).to_utf8_buffer(),
		"buses/bus0/bus.json": JSON.stringify({"name": "Test Bus",
				"dims": {"length": 10.0, "width": 2.5, "height": 3.0, "center": [0.0, 1.5, 0.0]},
				"max_speed_kmh": 80.0,
				"wheels": [
					{"pos": [1.1, 0.5, 3.5], "radius": 0.5, "steered": true, "driven": true},
					{"pos": [-1.1, 0.5, 3.5], "radius": 0.5, "steered": true, "driven": true},
					{"pos": [1.1, 0.5, -3.5], "radius": 0.5, "steered": false, "driven": false},
					{"pos": [-1.1, 0.5, -3.5], "radius": 0.5, "steered": false, "driven": false},
				]}).to_utf8_buffer(),
		"buses/bus0/parts.json": JSON.stringify([
			{"mesh": "buses/bus0/p1.bmsh", "texture": "buses/bus0/t1.png",
				"transform": {"pos": [0.0, 1.0, 0.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [1.0, 1.0, 1.0]}},
			{"mesh": "buses/bus0/collider.bmsh",
				"transform": {"pos": [0.0, 0.0, 0.0], "rot": [0.0, 0.0, 0.0, 1.0], "scale": [3.0, 3.0, 3.0]}},
		]).to_utf8_buffer(),
		"buses/bus0/p1.bmsh": BmshBuilder.build(3, quad, [0, 1, 2, 0, 2, 3]),
		"buses/bus0/collider.bmsh": BmshBuilder.build(3, big_slab, [0, 1, 2, 0, 2, 3]),
		"buses/bus0/t1.png": png.save_png_to_buffer(),
		"map/m1.bmsh": BmshBuilder.build(3, quad, [0, 1, 2, 0, 2, 3]),
		"map/car.bmsh": BmshBuilder.build(3, quad, [0, 1, 2, 0, 2, 3]),
		"map/t1.png": png.save_png_to_buffer(),
		"map/grass.png": grass.save_png_to_buffer(),
		"map/heights.bin": heights,
	}


## Writes the pack to user://test_fixture.bspk. Returns the GLOBALIZED
## path on success, "" when the write failed.
static func write() -> String:
	var path := ProjectSettings.globalize_path(PATH)
	if not ZipWriter.write(path, entries()):
		return ""
	return path
