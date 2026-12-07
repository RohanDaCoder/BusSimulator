extends TestCase
## Synthetic pack pipeline: writes the code-built fixture
## (helpers/fixture_pack.gd — PACK_SPEC.md §12) and drives the whole
## BspkPack container/loader surface over it — bus/scene queries, legacy
## key aliases, gameplay values, mesh cache, materials and the bilinear
## ground-height grid. No real content needed (CI gate).

const FixturePack := preload("res://tests/helpers/fixture_pack.gd")

func run() -> void:
	print("=== synthetic pack pipeline (fixture) ===")
	var path := FixturePack.write()
	_check("fixture: zip written", path != "" and FileAccess.file_exists(path))

	var p := BspkPack.load_from_path(path)
	_check("fixture: pack loads", p != null)
	if p == null:
		return
	_check("fixture: has_bus", p.has_bus)
	_check("fixture: has_scene", p.has_scene())
	_check("fixture: can_drive", p.can_drive())
	_check("fixture: bus name", p.bus_name() == "Test Bus")
	_check("fixture: map name", p.map_name() == "testmap")
	_check("fixture: stop name", p.stop_name(0) == "Depot Stop")
	_check("fixture: stop fallback name", p.stop_name(5) == "Stop 6")
	_check("fixture: legacy 'haltes' key aliases to stops",
			BspkPack.map_list({"haltes": [{"name": "Old Pack Stop"}]}, "stops", "haltes").size() == 1)
	_check("fixture: legacy 'spbu' key aliases to fuel stations",
			BspkPack.map_list({"spbu": [{"name": "Old Fuel"}]}, "fuel_stations", "spbu").size() == 1)
	_check("fixture: canonical keys win over legacy",
			BspkPack.map_list({"stops": [{"name": "New"}], "haltes": [{"name": "Old"}]}, "stops", "haltes").size() == 1
			and BspkPack.map_list({"stops": [{"name": "New"}], "haltes": [{"name": "Old"}]}, "stops", "haltes")[0]["name"] == "New")
	_check("fixture: gameplay fuel cost", int(p.gameplay.get("fuel_refill_cost", 0)) == 2500)
	_check("fixture: gameplay fare", int(p.gameplay.get("fare", 0)) == 4200)
	_check("fixture: mesh cached + valid", p.get_mesh("map/m1.bmsh") != null)
	_check("fixture: missing mesh caches null", p.get_mesh("map/nope.bmsh") == null)
	var mat: StandardMaterial3D = p.get_instance_material("map/t1.png", null)
	_check("fixture: textured material", mat != null and mat.albedo_texture != null)
	var cmat: StandardMaterial3D = p.get_instance_material("", [0.25, 0.5, 0.75, 1.0])
	_check("fixture: colored material", cmat != null and cmat.albedo_color.is_equal_approx(Color(0.25, 0.5, 0.75)))
	_check("fixture: ground height (0,0)", absf(p.ground_height(-5.0, 5.0) - 0.0) < 0.01)
	_check("fixture: ground height (edge z)", absf(p.ground_height(-5.0, 15.0) - 100.0) < 0.01)
	_check("fixture: ground height (bilinear center)", absf(p.ground_height(-10.0, 10.0) - 100.0) < 0.01)
	_check("fixture: collider part flagged by bmsh_size", Bmsh.size(p.file("buses/bus0/collider.bmsh")).x > 9.0)
