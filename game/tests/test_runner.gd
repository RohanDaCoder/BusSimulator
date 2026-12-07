extends Node
## Headless test runner (CI gate) — booted as a SCENE, not via --script:
##   godot --headless --path game res://tests/test_scene.tscn
## Full pipeline with a real pack (not committed — build one with
## tools/bussid_pack.py first):
##   godot --headless --path game res://tests/test_scene.tscn -- \
##       --bspack=/path/to/pack.bspk
##
## Why a scene and not `--script`: --script mode parses before the global
## class_name cache and autoload names are registered, so half the project
## cannot even compile there. Booting a scene exercises the SAME load path
## as the real game (autoloads, class cache, main.tscn instantiation).
##
## The exit code reflects failures (get_tree().quit(1)): script errors and
## failed checks do NOT make godot exit non-zero by themselves, so every
## check is counted here (see the godot-gdscript-headless-testing skill).

var _fails := 0
var _checks := 0


func _ready() -> void:
        print("=== test_runner: unit + parse checks ===")
        _parse_all_scripts()
        _unit_bmsh()
        _unit_road_network()
        _fixture_pack()
        _unit_camera_collision()
        _run_invalid_packs()
        if Game.arg_value("--bspack=") != "":
                _run_real_pack_integration()
        else:
                # UI flow first (screens, focus, auto-close of the load screen),
                # then the fixture app boot for the drive pipeline
                await _run_ui_flow()
                _run_fixture_app_boot()


func _check(name: String, ok: bool) -> void:
        _checks += 1
        if ok:
                print("  PASS  %s" % name)
        else:
                _fails += 1
                print("  FAIL  %s" % name)


func _finish() -> void:
        print("=== %d checks, %d failed ===" % [_checks, _fails])
        get_tree().quit(1 if _fails > 0 else 0)


# ---------------------------------------------------------------------------
# every .gd in the project must parse and be instantiable (catches the
# def-instead-of-func class of bugs and unknown statics at parse time)
# ---------------------------------------------------------------------------

func _parse_all_scripts() -> void:
        var scripts := _all_scripts()
        _check("found project scripts (%d)" % scripts.size(), scripts.size() >= 16)
        for path in scripts:
                var s: Script = load(path)
                var ok := s != null and s.can_instantiate()
                _check("parse: %s" % path, ok)


func _all_scripts() -> Array:
        var out: Array = []
        var stack: Array = ["res://"]
        while not stack.is_empty():
                var dir_path: String = stack.pop_back()
                var dir := DirAccess.open(dir_path)
                if dir == null:
                        continue
                dir.list_dir_begin()
                var f := dir.get_next()
                while f != "":
                        var full := dir_path.path_join(f)
                        if dir.current_is_dir():
                                if not f.begins_with("."):
                                        stack.append(full)
                        elif f.ends_with(".gd"):
                                out.append(full)
                        f = dir.get_next()
                dir.list_dir_end()
        return out


# ---------------------------------------------------------------------------
# BMSH + transforms (BspkPack statics)
# ---------------------------------------------------------------------------

func _unit_bmsh() -> void:
        var quad := [
                Vector3(-1.0, 0.0, -1.0), Vector3(1.0, 0.0, -1.0),
                Vector3(1.0, 0.0, 1.0), Vector3(-1.0, 0.0, 1.0),
        ]
        var mesh := Bmsh.parse(_bmsh_bytes(3, quad, [0, 1, 2, 0, 2, 3]))
        _check("bmsh: mesh built", mesh != null)
        if mesh != null:
                var arrays := mesh.surface_get_arrays(0)
                var verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
                var idx: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
                _check("bmsh: vertex count", verts.size() == 4)
                _check("bmsh: winding flipped for CW front (Bevy is CCW)",
                                idx.size() == 6 and idx[1] == 2 and idx[2] == 1 and idx[4] == 3 and idx[5] == 2)

        var flat := Bmsh.parse(_bmsh_bytes(0, [Vector3(-1, 0, 0), Vector3(0, 1, 0), Vector3(1, 0, 0)], [0, 1, 2]))
        _check("bmsh: flat-shade path built", flat != null)
        if flat != null:
                var arrays := flat.surface_get_arrays(0)
                var verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
                var nrm: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
                var idx: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
                _check("bmsh: flat expansion (3 verts, 3 indices)",
                                verts.size() == 3 and idx.size() == 3 and idx[0] == 0 and idx[2] == 2)
                _check("bmsh: flat normal", nrm.size() == 3 and absf(nrm[0].z - 1.0) < 0.01)

        _check("bmsh: bad magic rejected", Bmsh.parse(PackedByteArray()) == null)
        _check("bmsh: truncated rejected",
                        Bmsh.parse(_bmsh_bytes(3, quad, [0, 1, 2, 0, 2, 3]).slice(0, 30)) == null)

        var size := Bmsh.size(_bmsh_bytes(0, quad, [0, 1, 2]))
        _check("bmsh: bounding box size", absf(size.x - 2.0) < 0.01 and absf(size.z - 2.0) < 0.01)

        var t := BspkPack.to_transform({"pos": [1.0, 2.0, 3.0], "rot": [0.0, 0.0, 0.0, 1.0]})
        _check("to_transform: X mirrored", t.origin.is_equal_approx(Vector3(-1.0, 2.0, 3.0)))
        var tc := BspkPack.to_transform({"pos": [0.0, 0.0, 0.0], "rot": [0.0, 0.0, 0.7071, 0.7071], "scale": [2.0, 2.0, 2.0]})
        var expected := Transform3D(Basis(Quaternion(0.0, 0.0, -0.7071, 0.7071)).scaled(Vector3(2, 2, 2)), Vector3.ZERO)
        _check("to_transform: quaternion conjugated + scale", tc.basis.is_equal_approx(expected.basis))
        var ts := BspkPack.to_transform({"pos": [5.0, 0.0, 0.0]})
        _check("to_transform: defaults (no rot -> identity, scale 1)", ts.origin.is_equal_approx(Vector3(-5.0, 0.0, 0.0)))


func _bmsh_bytes(flags: int, verts: Array, indices: Array) -> PackedByteArray:
        var buf := StreamPeerBuffer.new()
        buf.put_u32(0x48534D42)  # "BMSH"
        buf.put_u32(1)
        buf.put_u32(flags)
        buf.put_u32(verts.size())
        buf.put_u32(indices.size())
        for v in verts:
                buf.put_float(v.x)
                buf.put_float(v.y)
                buf.put_float(v.z)
        if flags & 1:
                for v in verts:
                        buf.put_float(0.0)
                        buf.put_float(1.0)
                        buf.put_float(0.0)
        if flags & 2:
                for v in verts.size():
                        buf.put_float(0.0)
                        buf.put_float(0.0)
        for i in indices:
                buf.put_u32(i)
        return buf.data_array


# ---------------------------------------------------------------------------
# RoadNetwork + the deterministic traffic LCG
# ---------------------------------------------------------------------------

func _unit_road_network() -> void:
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


# ---------------------------------------------------------------------------
# synthetic .bspk fixture — full pack pipeline without shipping content
# ---------------------------------------------------------------------------

func _fixture_pack() -> void:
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

        var manifest := {
                "format": 2,
                "name": "Synthetic Test Pack",
                "packer": "test_runner",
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
                        ],
                        "stops": [{"name": "Depot Stop", "pos": [5.0, 0.0, 5.0]}],
                        "fuel_stations": [{"name": "Depot Fuel", "pos": [-5.0, 0.0, -5.0]}],
                        "solids": [{"pos": [5.0, 0.0, 5.0], "radius": 3.0}],
                        "traffic": [{"mesh": "map/car.bmsh", "color": [1.0, 0.0, 0.0, 1.0]}],
                        "grass_texture": "map/grass.png",
                        "terrain": {"size": [200.0, 10.0, 200.0], "pos": [0.0, 0.0, 0.0], "texture": "map/grass.png"},
                        "heightmap": {"file": "map/heights.bin", "w": 2, "h": 2, "x0": 0.0, "z0": 0.0, "cell": 10.0, "y_min": 0.0, "y_scale": 1.0},
                        "spawn": {"pos": [2.0, 0.0, 10.0], "rot": [0.0, 0.7071, 0.0, 0.7071]},
                },
        }

        var path := ProjectSettings.globalize_path("user://test_fixture.bspk")
        var ok := _write_stored_zip(path, {
                "manifest.json": JSON.stringify(manifest).to_utf8_buffer(),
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
                "buses/bus0/p1.bmsh": _bmsh_bytes(3, quad, [0, 1, 2, 0, 2, 3]),
                "buses/bus0/collider.bmsh": _bmsh_bytes(3, big_slab, [0, 1, 2, 0, 2, 3]),
                "buses/bus0/t1.png": png.save_png_to_buffer(),
                "map/m1.bmsh": _bmsh_bytes(3, quad, [0, 1, 2, 0, 2, 3]),
                "map/car.bmsh": _bmsh_bytes(3, quad, [0, 1, 2, 0, 2, 3]),
                "map/t1.png": png.save_png_to_buffer(),
                "map/grass.png": grass.save_png_to_buffer(),
                "map/heights.bin": heights,
        })
        _check("fixture: zip written", ok and FileAccess.file_exists(path))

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


# ---------------------------------------------------------------------------
# camera collision: the chase/cinematic pull-in against the world's solid
# circles + the pack ground grid (camera_rig.gd::_resolve_cam_pos)
# ---------------------------------------------------------------------------

func _unit_camera_collision() -> void:
        print("=== camera collision ===")
        var p := BspkPack.load_from_path(ProjectSettings.globalize_path("user://test_fixture.bspk"))
        _check("cam: fixture pack available", p != null)
        if p == null:
                return
        var prev_pack: Variant = Game.pack
        Game.pack = p
        var rig: Camera3D = (load("res://scenes/camera_rig.gd") as GDScript).new()
        add_child(rig)
        var bus := Node3D.new()
        add_child(bus)
        # yaw 0 -> nose +Z, so the chase camera wants to sit 17.5 m BEHIND (-Z)
        # and 6.65 m above the bus; the fixture terrain is flat 0 around
        # x = -5, z = 5 (the 0-corner of the 2x2 height grid) - a clean corridor
        bus.global_position = Vector3(-5.0, 0.0, 5.0)
        var spec := {"length": 10.0, "width": 2.5, "height": 3.0}

        # no solids: the first-frame snap lands exactly at the raw wanted pose
        rig.set_collision_solids([])
        rig.update_camera(1.0 / 60.0, bus, spec)
        _check("cam: chase snap without solids is the raw want",
                        rig.global_position.is_equal_approx(Vector3(-5.0, 6.65, -12.5)))

        # a solid circle between the bus and the chase cam pulls the camera in
        # front of it: the 8 m circle sits 15 m behind the bus, so the camera
        # lands on its inflated boundary 6.1 m behind the bus center - 1.1 m
        # behind the rear bumper, 0.9 m clear of the wall, never inside the bus
        rig._first_frame = true
        rig.set_collision_solids([{"pos": Vector3(-5.0, 0.0, -10.0), "radius": 8.0}])
        rig.update_camera(1.0 / 60.0, bus, spec)
        _check("cam: chase pulled in front of the solid circle",
                        absf(rig.global_position.z + 1.1) < 0.15)
        _check("cam: pulled-in camera sits outside the circle",
                        Vector2(rig.global_position.x + 5.0, rig.global_position.z + 10.0).length() >= 8.0)

        # driver mode is never resolved: the seat stays exact even with a solid
        # parked right on top of the cab
        rig.set_collision_solids([{"pos": Vector3(-5.0, 0.0, 7.9), "radius": 2.0}])
        rig.cycle()  # chase -> driver
        rig.update_camera(1.0 / 60.0, bus, spec)
        _check("cam: driver seat never collision-resolved",
                        rig.global_position.is_equal_approx(Vector3(-5.45, 1.56, 7.9)))

        # grazing-clutter rule: a circle whose entry starts AT or BEHIND the
        # subject (road-edge furniture shells, overlapping urban circles - like
        # a fence circle centered on the bus) can only glue the camera onto the
        # pivot, never frame it: it is skipped and the deeper circles decide
        rig.set_collision_solids([{"pos": Vector3(-5.0, 0.0, 5.0), "radius": 13.4}])
        rig.mode = 0
        rig._first_frame = true
        rig.update_camera(1.0 / 60.0, bus, spec)
        _check("cam: circle around the subject never blocks (fence corridor)",
                        rig.global_position.is_equal_approx(Vector3(-5.0, 6.65, -12.5)))

        # the ground clamp: a camera below the pack terrain is lifted onto it
        # (the fixture grid is 100 m tall at z = 25)
        rig.set_collision_solids([])
        var lifted: Vector3 = rig._resolve_cam_pos(Vector3(-5.0, 0.0, 5.0), Vector3(-5.0, 1.0, 25.0))
        _check("cam: under-terrain camera lifted onto the ground grid",
                        absf(lifted.y - 100.9) < 0.01 and absf(lifted.x + 5.0) < 0.01 and absf(lifted.z - 25.0) < 0.01)

        # driving past the circle: the smoothed chase cam is resolved every
        # frame and must never enter the solid
        rig.set_collision_solids([{"pos": Vector3(-5.0, 0.0, -10.0), "radius": 8.0}])
        rig.mode = 0
        rig._first_frame = true
        var inside := false
        for i in 60:
                bus.global_position = Vector3(-5.0, 0.0, 5.0 + 8.0 * i / 60.0)
                rig.update_camera(1.0 / 60.0, bus, spec)
                if Vector2(rig.global_position.x + 5.0, rig.global_position.z + 10.0).length() < 7.9:
                        inside = true
        _check("cam: chase never enters the solid while driving", not inside)
        _check("cam: chase rides the pull-in boundary while blocked",
                        absf(rig.global_position.z + 1.1) < 0.5)

        Game.pack = prev_pack
        rig.queue_free()
        bus.queue_free()


# ---------------------------------------------------------------------------
# invalid / old packs are REJECTED with a reason, never crashed on (the
# crash battery: every malformed shape that used to take the engine down)
# ---------------------------------------------------------------------------

func _map_manifest(map_section) -> Dictionary:
        return {"format": 2, "name": "X", "buses": ["buses/bus0"], "map": map_section}


func _base_bus_files() -> Dictionary:
        var quad := [
                Vector3(-1.0, 0.0, -1.0), Vector3(1.0, 0.0, -1.0),
                Vector3(1.0, 0.0, 1.0), Vector3(-1.0, 0.0, 1.0),
        ]
        return {
                "buses/bus0/bus.json": JSON.stringify({"name": "Test Bus",
                                "dims": {"length": 10.0, "width": 2.5, "height": 3.0},
                                "max_speed_kmh": 80.0, "wheels": []}).to_utf8_buffer(),
                "buses/bus0/parts.json": JSON.stringify([]).to_utf8_buffer(),
                "map/m1.bmsh": _bmsh_bytes(3, quad, [0, 1, 2, 0, 2, 3]),
        }


## Write an invalid pack: `manifest` is a Dictionary/Array (stringified), a
## raw String (verbatim bytes) or null (the entry is omitted); `extra`
## overrides entries (corrupt bus.json, gameplay.json...).
func _write_variant(name: String, manifest, extra: Dictionary = {}) -> String:
        var path := ProjectSettings.globalize_path("user://invalid_%s.bspk" % name)
        var entries := _base_bus_files()
        if manifest is Dictionary or manifest is Array:
                entries["manifest.json"] = JSON.stringify(manifest).to_utf8_buffer()
        elif manifest is String:
                entries["manifest.json"] = (manifest as String).to_utf8_buffer()
        for k in extra.keys():
                entries[k] = extra[k]
        _write_stored_zip(path, entries)
        return path


## The pack must be rejected AND carry a player-readable reason (optionally
## matching `wants`) — the load screen shows exactly this string.
func _rejects(name: String, manifest, extra: Dictionary = {}, wants := "") -> void:
        var p := BspkPack.load_from_path(_write_variant(name, manifest, extra))
        var ok := p == null and BspkPack.last_load_error != ""
        if ok and wants != "":
                ok = BspkPack.last_load_error.contains(wants)
        _check("reject: %s" % name, ok)
        if p == null and not ok:
                print("       (reason: %s)" % BspkPack.last_load_error)


func _run_invalid_packs() -> void:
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
        _rejects("map is a string", _map_manifest("jakarta"), {}, "must be an object")
        _rejects("buses is a number", {"format": 2, "buses": 7})

        # map section shapes
        _rejects("instances not a list", _map_manifest({"instances": "many"}))
        _rejects("instance not an object", _map_manifest({"instances": ["oops"]}))
        _rejects("instance short pos", _map_manifest({"instances": [
                        {"mesh": "map/m1.bmsh", "transform": {"pos": [1.0, 2.0]}}]}), {}, "pos")
        _rejects("stops short pos", _map_manifest({"stops": [{"name": "X", "pos": [1.0]}]}))
        _rejects("solids not a list", _map_manifest({"solids": 5}))
        _rejects("sky_color is a string", _map_manifest({"sky_color": "blue"}))
        _rejects("spawn short rot", _map_manifest({"spawn": {"pos": [0, 0, 0], "rot": [0.0, 1.0]}}))
        _rejects("heightmap is a string", _map_manifest({"heightmap": "nope"}))
        _rejects("terrain is a string", _map_manifest({"terrain": "flat"}))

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
        var old := BspkPack.load_from_path(_write_variant("old_bare_bus", {"format": 2, "buses": "bus0"}))
        _check("compat: bare-string 'buses' (very old packs) loads", old != null and old.has_bus)

        # the reference packer writes JSON null where a section has no data
        # (real packs carry "terrain": null, "spawn": null, "sky_color": null)
        # — null means ABSENT, these must load, not reject
        var nulls := BspkPack.load_from_path(_write_variant("null_sections", _map_manifest(
                        {"terrain": null, "heightmap": null, "spawn": null, "sky_color": null})))
        _check("compat: JSON-null sections mean absent (real packer output)", nulls != null)


## Minimal ZIP writer (STORED entries only) — the fixture needs no
## compression, and hand-rolling it keeps the test self-contained.
func _write_stored_zip(path: String, entries: Dictionary) -> bool:
        var out := PackedByteArray()
        var central := PackedByteArray()
        var names: Array = entries.keys()
        var offsets := {}
        for name: String in names:
                var data: PackedByteArray = entries[name]
                var nb := name.to_utf8_buffer()
                var crc := _crc32(data)
                offsets[name] = out.size()
                out += _u32(0x04034B50)      # local file header
                out += _u16(20)               # version needed
                out += _u16(0)                # flags
                out += _u16(0)                # method: stored
                out += _u16(0)                # mod time
                out += _u16(0)                # mod date
                out += _u32(crc)
                out += _u32(data.size())      # compressed size
                out += _u32(data.size())      # uncompressed size
                out += _u16(nb.size())
                out += _u16(0)                # extra length
                out += nb
                out += data
        for name: String in names:
                var data: PackedByteArray = entries[name]
                var nb := name.to_utf8_buffer()
                var crc := _crc32(data)
                central += _u32(0x02014B50)  # central directory entry
                central += _u16(20)          # version made by
                central += _u16(20)          # version needed
                central += _u16(0)           # flags
                central += _u16(0)           # method
                central += _u16(0)           # mod time
                central += _u16(0)           # mod date
                central += _u32(crc)
                central += _u32(data.size())
                central += _u32(data.size())
                central += _u16(nb.size())
                central += _u16(0)           # extra
                central += _u16(0)           # comment
                central += _u16(0)           # disk start
                central += _u16(0)           # internal attrs
                central += _u32(0)           # external attrs
                central += _u32(offsets[name])
                central += nb
        var cd_offset := out.size()
        out += central
        out += _u32(0x06054B50)          # end of central directory
        out += _u16(0)                   # disk
        out += _u16(0)                   # cd start disk
        out += _u16(names.size())
        out += _u16(names.size())
        out += _u32(central.size())
        out += _u32(cd_offset)
        out += _u16(0)                    # comment length

        var f := FileAccess.open(path, FileAccess.WRITE)
        if f == null:
                return false
        f.store_buffer(out)
        f.close()
        return true


func _crc32(data: PackedByteArray) -> int:
        var crc := 0xFFFFFFFF
        for b in data:
                crc ^= b
                for i in 8:
                        crc = (crc >> 1) ^ (0xEDB88320 if (crc & 1) != 0 else 0)
        return crc ^ 0xFFFFFFFF


func _u16(v: int) -> PackedByteArray:
        var a := PackedByteArray()
        a.resize(2)
        a.encode_u16(0, v)
        return a


func _u32(v: int) -> PackedByteArray:
        var a := PackedByteArray()
        a.resize(4)
        a.encode_u32(0, v)
        return a


# ---------------------------------------------------------------------------
# UI flow: separated screens, focus, and the load screen's auto-close
# ---------------------------------------------------------------------------

func _run_ui_flow() -> void:
        print("=== ui flow (screens + auto-close) ===")
        # fresh-boot equivalent for the no-content title checks (a local
        # user:// may remember the last pack and autoload it at boot)
        Game.pack = null
        Game.auto_start = false
        var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
        await get_tree().process_frame
        get_tree().root.add_child(main)
        await get_tree().process_frame
        await get_tree().process_frame
        var ui: CanvasLayer = main.get_node_or_null("UI")
        _check("ui: coordinator exists", ui != null)
        if ui == null:
                _finish()
                return
        _check("ui: fonts loaded", ui.fonts_loaded())
        _check("ui: title visible in MENU", ui.title_screen.visible)
        _check("ui: drive hud hidden in MENU", not ui.drive_hud.visible)
        _check("ui: title explains the no-content state", ui.title_screen.explainer_label.visible)
        _check("ui: drive disabled without a pack", ui.title_screen.drive_button.disabled)

        # the load screen opens on top of the title and keeps focus on the path
        ui.open_load()
        await get_tree().process_frame
        _check("ui: load screen opens", ui.load_screen.visible)
        _check("ui: title hidden behind the load screen", not ui.title_screen.visible)

        # a FAILED load keeps the screen open with the reason — the player
        # fixes the path and tries another pack (never a crash)
        var bad := ProjectSettings.globalize_path("user://invalid_garbage.bspk")
        _check("ui: invalid pack rejected from the loader", not Game.load_pack_path(bad))
        await get_tree().process_frame
        _check("ui: load screen stays open on failure", ui.load_screen.visible)
        _check("ui: failure reason shown in the status line", ui.load_screen.status_label.text != "")

        # a successful load closes the load screen AUTOMATICALLY and unlocks
        # Drive on the title screen
        var fixture := ProjectSettings.globalize_path("user://test_fixture.bspk")
        _check("ui: fixture pack loads from the loader", Game.load_pack_path(fixture))
        await get_tree().process_frame
        _check("ui: load screen auto-closed after a load", not ui.load_screen.visible)
        _check("ui: title back after the load", ui.title_screen.visible)
        _check("ui: drive unlocked after a load", not ui.title_screen.drive_button.disabled)
        _check("ui: title manifest shows the pack", ui.title_screen.manifest_rows[0].value.text == "Synthetic Test Pack")
        _check("ui: money formatted with the pack currency", Game.fmt_money(60000) == "$ 60,000")

        # pause: Esc freezes the world, the pause board comes up, Esc resumes
        Game.set_state(Game.State.DRIVE)
        await get_tree().process_frame
        _check("ui: drive hud visible in DRIVE", ui.drive_hud.visible)
        ui.open_pause()
        await get_tree().process_frame
        _check("ui: pause freezes the tree", get_tree().paused and ui.pause_menu.visible)
        ui.open_settings("pause")
        await get_tree().process_frame
        _check("ui: settings stacks over pause", ui.settings_screen.visible and ui.pause_menu.visible == false)
        ui.close_settings()
        await get_tree().process_frame
        _check("ui: closing settings returns to pause", ui.pause_menu.visible)
        ui.close_pause()
        await get_tree().process_frame
        _check("ui: resume unfreezes the tree", not get_tree().paused and not ui.pause_menu.visible)

        # settings persist through the Game service
        Game.set_volume(0.5)
        Game.set_muted(true)
        _check("ui: settings persist", absf(Game.volume() - 0.5) < 0.001 and Game.is_muted())
        Game.set_muted(false)

        Game.set_state(Game.State.MENU)
        await get_tree().process_frame
        _check("ui: back to the title screen", ui.title_screen.visible and not ui.drive_hud.visible)
        main.queue_free()
        await get_tree().process_frame


# ---------------------------------------------------------------------------
# full app boot on the fixture (CI needs no real pack for this)
# ---------------------------------------------------------------------------

func _run_fixture_app_boot() -> void:
        print("=== fixture app boot ===")
        var path := ProjectSettings.globalize_path("user://test_fixture.bspk")
        Game.load_pack_path(path)
        Game.auto_start = true
        var main: Node = (load("res://scenes/main.tscn") as PackedScene).instantiate()
        await get_tree().process_frame  # root is busy during _ready — add once idle
        get_tree().root.add_child(main)
        await get_tree().process_frame
        await get_tree().process_frame
        var world: Node3D = main.get_node_or_null("World")
        _check("app: world built", world != null)
        if world == null:
                _finish()
                return
        _check("app: bus built", world.bus != null)
        _check("app: camera rig exists", world.camera != null)
        _check("app: DRIVE state (--auto-start)", Game.state == Game.State.DRIVE)
        _check("app: stop zone present", world.stops.size() == 1)
        # camera blockers vs bus blockers: road furniture (the fixture's RoadFence
        # instance solid) still blocks the BUS but never the camera
        _check("app: road furniture still blocks the bus",
                        world.solids.any(func(s: Dictionary) -> bool:
                                return str(s.get("name", "")).to_lower().contains("roadfence")))
        _check("app: camera blockers exclude road furniture",
                        world.camera.solids.all(func(s: Dictionary) -> bool:
                                return not RoadNetwork.is_road_marker(str(s.get("name", "")))))
        _check("app: camera blockers keep unnamed map solids",
                        world.camera.solids.size() <= world.solids.size())
        # UI (the drive HUD is part of the boot - fonts must load, the HUD
        # must be up, and the readouts must tick)
        var ui: CanvasLayer = main.get_node_or_null("UI")
        _check("app: ui exists", ui != null)
        if ui != null:
                _check("app: ui fonts loaded", ui.fonts_loaded())
                _check("app: drive hud visible", ui.drive_hud.visible)
                _check("app: speed readout live", ui.drive_hud.speed_label.text != "")
        world.bus.test_input = {"fwd": true}
        for i in 180:
                await get_tree().physics_frame
        _check("app: bus drove (distance)", world.bus.distance > 10.0)
        _check("app: bus speed sane", world.bus.speed > 0.5 and world.bus.speed < world.bus.max_speed + 1.0)
        if ui != null:
                _check("app: readout followed the bus", ui.drive_hud.speed_label.text != "0" and int(ui.drive_hud.speed_label.text) > 0)
        main.queue_free()
        await get_tree().process_frame
        _finish()


# ---------------------------------------------------------------------------
# real pack integration + self-driving smoke (--bspack=)
# ---------------------------------------------------------------------------

func _run_real_pack_integration() -> void:
        print("=== real pack integration ===")
        var path := Game.arg_value("--bspack=")
        var p := BspkPack.load_from_path(path)
        _check("real: pack loads", p != null)
        if p == null:
                _finish()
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
                _finish()
                return
        _check("real: bus built", world.bus != null)
        _check("real: bus has pack wheels", world.bus._wheels.size() >= 4)
        _check("real: traffic cars placed", world.traffic.cars.size() >= 1)
        _check("real: stops built", world.stops.size() > 0)
        _check("real: DRIVE state (--auto-start)", Game.state == Game.State.DRIVE)
        world.bus.test_input = {"fwd": true}
        for i in 240:
                await get_tree().physics_frame
        _check("real: bus drove (distance)", world.bus.distance > 20.0)
        _check("real: stats pushed (debug overlay data)", Debug.stats.has("bus.kmh"))
        main.queue_free()
        await get_tree().process_frame
        _finish()
