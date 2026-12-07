extends Node3D
## The world domain: everything the player drives through, built from the
## pack's REAL map scene. Port of src/world/* + src/flow.rs.
##
## Zero content: without a pack nothing exists (reVC model). Sky/light is
## engine infrastructure (colors from the pack). Everything lives in WORLD
## space; the camera and traffic are root children, never entangled.
##
## Frame chain (SimSet parity): Drive -> Traffic -> Collisions -> Stops ->
## Camera -> Hud/Stats. Do not reorder without a reason.

const CameraRigScript := preload("res://scenes/camera_rig.gd")
const BusScript := preload("res://scenes/world/bus.gd")
const TrafficManagerScript := preload("res://scenes/world/traffic_manager.gd")
const CollisionDebugViewScript := preload("res://scenes/world/collision_debug_view.gd")

var pack = null  # BspkPack (set by build())
var net: RoadNetwork
var bus: Node3D
var traffic: Node3D
var camera: Camera3D
## the F5 wireframe view of the collision solids (collision_debug_view.gd,
## built lazily on first toggle)
var _collision_view = null  # CollisionDebugView or null

## stop/fuel zones + colliders (data, not nodes: the gameplay only needs
## positions and radii - see check_collisions/serve_stops)
var stops: Array = []          # {index, pos, radius, name, passengers}
var fuel_stations: Array = []  # Vector3
var solids: Array = []        # {pos: Vector3, radius: float}
var served: Dictionary = {}

var horn_player: AudioStreamPlayer
var engine_player: AudioStreamPlayer


## Build everything from the pack. Call once after instancing.
func build() -> void:
        pack = Game.pack
        assert(pack != null and pack.has_scene())
        var map: Dictionary = pack.map
        var t0 := Time.get_ticks_msec()

        _build_environment(map)
        var n_spawned := _build_terrain(map)
        # the road network precedes the instances: instance colliders are
        # classified against the road corridor (furniture, footprints)
        net = _build_road_network(map)
        n_spawned += _build_instances(map, net)
        _build_stops(map)
        _build_fuel_stations(map)
        _build_solids(map, net)
        camera.set_collision_solids(solids)
        traffic = TrafficManagerScript.new()
        traffic.name = "Traffic"
        add_child(traffic)
        var n_traffic: int = traffic.build(pack, Game.cfg, net)
        if pack.has_bus:
                bus = BusScript.new()
                bus.name = "Bus"
                add_child(bus)
                bus.setup(pack, Game.cfg)
        _setup_audio()
        camera.set_menu_subject(bus)
        set_menu_camera()
        if "--debug-colliders" in Game.args:
                set_collision_view(true)
        Debug.dlog("[scene] map '%s': %d entities + %d traffic in %d ms" % [
                        pack.map_name(), n_spawned, n_traffic, Time.get_ticks_msec() - t0])


# ---------------------------------------------------------------------------
# per-frame chain (Drive state only)
# ---------------------------------------------------------------------------

func _physics_process(dt: float) -> void:
        if Game.state != Game.State.DRIVE or bus == null:
                return
        bus.update_bus(dt, pack)
        traffic.update_traffic(dt, bus, pack)
        _check_collisions()
        _serve_stops(dt)
        camera.update_camera(dt, bus, bus.spec())
        _update_engine_audio()
        _push_stats()


func _check_collisions() -> void:
        # port of check_collisions: the bus nose circle against the static
        # solid circles (bus.hits_circle owns the geometry: nose point,
        # clearance padding and the height band that keeps the bus from
        # crashing into thin air)
        if absf(bus.speed) < 0.5:
                return
        var nose: Vector3 = bus.nose()
        var fwd: Vector3 = bus.global_transform.basis * Vector3(0.0, 0.0, 1.0)
        var vel: Vector3 = fwd * bus.speed
        for solid in solids:
                var radius: float = solid["radius"]
                if radius <= 0.0:
                        continue
                var q: Vector3 = solid["pos"]
                if not bus.hits_circle(q, radius):
                        continue
                var dx := q.x - nose.x
                var dz := q.z - nose.z
                # only an actual impact: skip while the bounce already carries
                # the bus away from the obstacle (else one graze re-crashes
                # every frame and spams toasts)
                if vel.x * dx + vel.z * dz <= 0.0:
                        continue
                bus.crashes += 1
                bus.speed = -(minf(absf(bus.speed), 2.0) + 1.0)
                var cost := int(Game.cfg["crash_cost"])
                bus.money = maxi(bus.money - cost, 0)
                Debug.dlog("[sim] crash #%d at (%.1f, %.1f) - %s" % [
                                bus.crashes, nose.x, nose.z, Game.fmt_money(cost)])
                Game.toast.emit("CRASH! Repair cost %s" % Game.fmt_money(cost))
                return


func _serve_stops(dt: float) -> void:
        # port of serve_stops: board at real stops, refuel at real fuel stations
        if stops.is_empty():
                return
        if bus.dwell <= 0.0:
                bus.current_target = _nearest_unserved_stop()
        var target: int = bus.current_target
        if target < 0:
                bus.dwell = 0.0
                return

        if bus.dwell <= 0.0:
                var zone: Dictionary = stops[target]
                var spos: Vector3 = zone["pos"]
                var dx := spos.x - bus.global_position.x
                var dz := spos.z - bus.global_position.z
                var d := sqrt(dx * dx + dz * dz)
                if d < float(zone["radius"]) and absf(bus.speed) < 0.6:
                        bus.dwell = 1.1
                        var waiting: int = maxi((zone["passengers"] as Array).filter(func(p: MeshInstance3D) -> bool: return p.visible).size(), 1)
                        bus.pending_board = waiting
                        Debug.dlog("[sim] stopping at stop #%d '%s' - %d waiting" % [target, str(zone["name"]), waiting])

        if bus.dwell > 0.0:
                bus.dwell -= dt
                if bus.dwell <= 0.0:
                        var n: int = mini(bus.pending_board, int(Game.cfg["board_batch"]))
                        bus.passengers += n
                        var fare := int(Game.cfg["fare"]) * n
                        bus.money += fare
                        Debug.dlog("[sim] stop #%d served: +%d pax, +%s" % [target, n, Game.fmt_money(fare)])
                        Game.toast.emit("+%s (%d passengers) - %s" % [Game.fmt_money(fare), n, pack.stop_name(target)])
                        for p in stops[target]["passengers"]:
                                (p as MeshInstance3D).visible = false
                        served[target] = true
                        if served.size() >= maxi(stops.size(), 1):
                                Game.toast.emit("All stops served - the route restarts.")
                                Debug.dlog("[sim] all stops served - route restarted")
                                served.clear()
                        bus.current_target = -1

        # refuel at a real fuel station when stopped on one (XZ distance - stop
        # props sit on platforms at their own elevation)
        for p in fuel_stations:
                var dx: float = p.x - bus.global_position.x
                var dz: float = p.z - bus.global_position.z
                if dx * dx + dz * dz < 8.0 * 8.0 and absf(bus.speed) < 0.6 and bus.fuel < 99.0:
                        var cost := int(Game.cfg["fuel_refill_cost"])
                        if bus.money >= cost:
                                bus.money -= cost
                                bus.fuel = 100.0
                                bus.dry_notified = false
                                Debug.dlog("[sim] refuelled for %s" % Game.fmt_money(cost))
                                Game.toast.emit("Refuelled to full - %s" % Game.fmt_money(cost))


func _nearest_unserved_stop() -> int:
        var best_d := INF
        var best_i := -1
        for zone in stops:
                if served.has(zone["index"]):
                        continue
                var pos: Vector3 = zone["pos"]
                var dx := pos.x - bus.global_position.x
                var dz := pos.z - bus.global_position.z
                var d := sqrt(dx * dx + dz * dz)
                if d < best_d:
                        best_d = d
                        best_i = zone["index"]
        return best_i


# ---------------------------------------------------------------------------
# building (port of pack_scene.rs)
# ---------------------------------------------------------------------------

func _build_environment(map: Dictionary) -> void:
        var sky: Array = map.get("sky_color", [0.55, 0.72, 0.94])
        var ambient: Array = map.get("ambient_color", [1.0, 0.98, 0.92])
        var sky_color := Color(sky[0], sky[1], sky[2])
        var env := Environment.new()
        env.background_mode = Environment.BG_COLOR
        env.background_color = sky_color
        env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
        env.ambient_light_color = Color(minf(ambient[0], 1.5), minf(ambient[1], 1.5), minf(ambient[2], 1.5))
        env.ambient_light_energy = 1.7
        env.tonemap_mode = Environment.TONE_MAPPER_LINEAR  # old engine: no tonemap
        var we := WorldEnvironment.new()
        we.environment = env
        add_child(we)

        var sun := DirectionalLight3D.new()
        sun.light_color = Color(1.0, 0.96, 0.88)
        sun.light_energy = 1.6
        sun.shadow_enabled = false
        add_child(sun)
        sun.global_position = Vector3(-30.0, 60.0, -40.0)
        sun.look_at(Vector3(60.0, 0.0, 160.0))

        camera = CameraRigScript.new()
        camera.name = "CameraRig"
        add_child(camera)
        camera.set_menu_pose()
        if map.has("sky_color"):
                Debug.dlog("[sky] pack sky color %s, ambient %s" % [str(sky), str(ambient)])


func _build_terrain(map: Dictionary) -> int:
        var t = map.get("terrain", null)
        if typeof(t) != TYPE_DICTIONARY:
                return 0
        var terrain: Dictionary = t
        var pos: Array = terrain.get("pos", [0.0, 0.0, 0.0])
        if terrain.has("mesh") and pos.size() >= 3:
                var mesh: ArrayMesh = pack.get_mesh(str(terrain["mesh"]))
                if mesh != null:
                        var mi := MeshInstance3D.new()
                        mi.mesh = mesh
                        mi.material_override = pack.get_instance_material(str(terrain.get("texture", "")), null)
                        mi.position = Vector3(-float(pos[0]), float(pos[1]), float(pos[2]))
                        add_child(mi)
                        Debug.dlog("[scene] terrain mesh '%s' at %s (size %s)" % [str(terrain["mesh"]), str(pos), str(terrain.get("size", null))])
                        return 1
        # no heightmap mesh: a ground plane at the terrain's size + position
        var size: Array = terrain.get("size", [1000.0, 50.0, 1000.0])
        var plane := MeshInstance3D.new()
        var box := BoxMesh.new()
        box.size = Vector3(maxf(float(size[0]), 50.0), 0.1, maxf(float(size[2]), 50.0))
        plane.mesh = box
        plane.material_override = pack.get_instance_material(
                        str(terrain.get("texture", "")) if terrain.has("texture") else str(map.get("grass_texture", "")), null)
        plane.position = Vector3(-float(pos[0]), -0.05, -float(pos[2]) + float(size[2]) * 0.5)
        add_child(plane)
        Debug.dlog("[scene] terrain ground plane %s at %s" % [str(size), str(pos)])
        return 1


## Every scene instance at its real world transform. Instances sharing a
## (mesh, material) pair go into ONE MultiMesh - the Godot equivalent of
## the old engine's draw-call batching (21k instances -> ~mesh-count draws).
func _build_instances(map: Dictionary, road_net: RoadNetwork) -> int:
        var instances: Array = map.get("instances", [])
        var n_solid := 0
        var n_furniture := 0
        var n_footprint := 0
        var n_bad := 0
        var groups: Dictionary = {}  # mesh_id -> {mat_id -> {mesh, mat, transforms}}
        for inst_v in instances:
                var inst: Dictionary = inst_v
                var mesh: ArrayMesh = pack.get_mesh(str(inst.get("mesh", "")))
                if mesh == null:
                        n_bad += 1
                        continue
                var mat: StandardMaterial3D = pack.get_instance_material(str(inst.get("texture", "")), inst.get("color", null))
                var t := BspkPack.to_transform(inst.get("transform", {}))
                var mk := mesh.get_instance_id()
                if not groups.has(mk):
                        groups[mk] = {}
                var matk := mat.get_instance_id()
                if not groups[mk].has(matk):
                        groups[mk][matk] = {"mesh": mesh, "mat": mat, "transforms": []}
                groups[mk][matk]["transforms"].append(t)
                if bool(inst.get("solid", false)) and float(inst.get("radius", 0.0)) > 0.0:
                        var rad := float(inst["radius"])
                        var iname := str(inst.get("name", ""))
                        # road furniture (fence corridors, road cracks, route signs,
                        # barricades) never blocks the bus: the pack exports every
                        # furniture piece as an XZ circle far bigger than the thin
                        # mesh, and the pieces line every road corridor — the same
                        # circles already never reached the camera
                        if RoadNetwork.is_road_marker(iname):
                                n_furniture += 1
                        # building footprints: circles overshooting their real
                        # footprint that reach the road corridor never block (the
                        # same rule the map's own solids follow, _build_solids)
                        elif rad >= 9.0 and road_net.near_marker(t.origin.x, t.origin.z, rad + 6.0):
                                n_footprint += 1
                        else:
                                solids.append({"pos": t.origin, "radius": rad, "name": iname})
                                n_solid += 1
        var spawned := 0
        for g in groups.values():
                for entry in g.values():
                        var transforms: Array = entry["transforms"]
                        if transforms.is_empty():
                                continue
                        var mmi := MultiMeshInstance3D.new()
                        var mm := MultiMesh.new()
                        mm.transform_format = MultiMesh.TRANSFORM_3D
                        mm.mesh = entry["mesh"]
                        mm.instance_count = transforms.size()
                        for i in transforms.size():
                                mm.set_instance_transform(i, transforms[i])
                        mmi.multimesh = mm
                        mmi.material_override = entry["mat"]
                        add_child(mmi)
                        spawned += transforms.size()
        Debug.dlog("[scene] %d instances in %d draw groups (%d solid, %d road furniture, %d footprints, %d bad meshes)" % [
                        instances.size(), groups.size(), n_solid, n_furniture, n_footprint, n_bad])
        return spawned


func _build_road_network(map: Dictionary) -> RoadNetwork:
        var markers := PackedVector3Array()
        var instances: Array = map.get("instances", [])
        for inst_v in instances:
                var inst: Dictionary = inst_v
                var name_v = inst.get("name", "")
                if RoadNetwork.is_road_marker(str(name_v)):
                        var t := BspkPack.to_transform(inst.get("transform", {}))
                        var q := t.basis.get_rotation_quaternion()
                        var yaw := 2.0 * atan2(q.y, q.w)
                        markers.append(Vector3(t.origin.x, t.origin.z, yaw))
        var road_net := RoadNetwork.from_markers(markers)
        Debug.dlog("[scene] road network: %d markers" % road_net.length())
        return road_net


func _build_stops(map: Dictionary) -> void:
        var stop_defs: Array = BspkPack.map_list(map, "stops", "haltes")
        var solids_defs: Array = map.get("solids", [])
        var person_mat := StandardMaterial3D.new()
        person_mat.albedo_color = Color(0.75, 0.2, 0.2)
        person_mat.roughness = 0.8
        for i in stop_defs.size():
                var h: Dictionary = stop_defs[i]
                var pos_arr: Array = h.get("pos", [0.0, 0.0, 0.0])
                var pos := Vector3(-float(pos_arr[0]), float(pos_arr[1]), float(pos_arr[2]))
                # the game places a trigger collider (up to ~15 m) on every stop:
                # the zone the bus may board from. The coinciding entry in solids IS
                # that zone - its radius becomes the boarding radius.
                var radius := 9.5
                for s in solids_defs:
                        var sd: Dictionary = s
                        var spos: Array = sd.get("pos", [])
                        if spos.size() < 3:
                                continue
                        var dx := float(spos[0]) - float(pos_arr[0])
                        var dz := float(spos[2]) - float(pos_arr[2])
                        if dx * dx + dz * dz < 2.5 * 2.5:
                                radius = maxf(radius, float(sd.get("radius", 0.0)))
                var zone := Node3D.new()
                zone.position = pos
                add_child(zone)
                var passengers: Array = []
                var count := 2 + (i % 3)
                for k in count:
                        var p := MeshInstance3D.new()
                        var cap := CapsuleMesh.new()
                        cap.radius = 0.18
                        cap.height = 0.6
                        p.mesh = cap
                        p.material_override = person_mat
                        p.position = Vector3(-0.8 + k * 0.8, 0.75, 0.25)
                        zone.add_child(p)
                        passengers.append(p)
                stops.append({"index": i, "pos": pos, "radius": radius,
                                "name": str(h.get("name", "")), "passengers": passengers})


func _build_fuel_stations(map: Dictionary) -> void:
        for s in BspkPack.map_list(map, "fuel_stations", "spbu"):
                var sd: Dictionary = s
                var pos: Array = sd.get("pos", [0.0, 0.0, 0.0])
                fuel_stations.append(Vector3(-float(pos[0]), float(pos[1]), float(pos[2])))


## The game's own collider solids (invisible blocking circles). Two
## exceptions keep the player's road drivable (port comments preserved):
## 1. a collider on a stop/fuel station is that stop's interaction zone;
## 2. big colliders (r >= 9) are building footprints whose circles overshoot
##    their real footprint - one that reaches the road corridor never blocks.
func _build_solids(map: Dictionary, road_net: RoadNetwork) -> void:
        var stop_defs: Array = BspkPack.map_list(map, "stops", "haltes")
        var fuel_defs: Array = BspkPack.map_list(map, "fuel_stations", "spbu")
        var n_zone := 0
        var n_road := 0
        for s in map.get("solids", []):
                var sd: Dictionary = s
                var pos: Array = sd.get("pos", [0.0, 0.0, 0.0])
                if pos.size() < 3:
                        continue
                var on_stop := false
                for h in stop_defs:
                        var hp: Array = h.get("pos", [])
                        if hp.size() >= 3:
                                var dx := float(hp[0]) - float(pos[0])
                                var dz := float(hp[2]) - float(pos[2])
                                if dx * dx + dz * dz < 2.5 * 2.5:
                                        on_stop = true
                                        break
                if not on_stop:
                        for b in fuel_defs:
                                var bp: Array = b.get("pos", [])
                                if bp.size() >= 3:
                                        var dx := float(bp[0]) - float(pos[0])
                                        var dz := float(bp[2]) - float(pos[2])
                                        if dx * dx + dz * dz < 2.5 * 2.5:
                                                on_stop = true
                                                break
                var radius := float(sd.get("radius", 0.0))
                if on_stop:
                        n_zone += 1
                        continue
                if radius >= 9.0 and road_net.near_marker(-float(pos[0]), float(pos[2]), radius + 6.0):
                        n_road += 1
                        continue
                solids.append({"pos": Vector3(-float(pos[0]), float(pos[1]), float(pos[2])),
                                "radius": radius})
        if n_zone > 0 or n_road > 0:
                Debug.dlog("[scene] %d stop/fuel zone colliders and %d over-broad building circles board or clear instead of block" % [n_zone, n_road])


func _setup_audio() -> void:
        var audio: Dictionary = pack.manifest.get("audio", {})
        var horn_path := str(audio.get("horn", ""))
        if horn_path != "" and pack.files.has(horn_path):
                var stream = AudioStreamWAV.load_from_buffer(pack.file(horn_path))
                if stream != null:
                        horn_player = AudioStreamPlayer.new()
                        horn_player.stream = stream
                        horn_player.volume_db = -6.0
                        add_child(horn_player)
        var engine_path := str(audio.get("engine", ""))
        if engine_path != "" and pack.files.has(engine_path):
                var stream = AudioStreamWAV.load_from_buffer(pack.file(engine_path))
                if stream != null:
                        engine_player = AudioStreamPlayer.new()
                        engine_player.stream = stream
                        engine_player.volume_db = -14.0
                        add_child(engine_player)
                        engine_player.play()


func _update_engine_audio() -> void:
        if engine_player == null:
                return
        var target_pitch := 0.85 + clampf(bus.kmh() / 90.0, 0.0, 1.2) * 0.5
        engine_player.pitch_scale = lerpf(engine_player.pitch_scale, target_pitch, 0.1)


# ---------------------------------------------------------------------------
# actions routed from main.gd
# ---------------------------------------------------------------------------

func set_menu_camera() -> void:
        if camera != null:
                camera.set_menu_pose()


func cycle_camera() -> void:
        if camera != null:
                camera.cycle()


func reset_bus() -> void:
        if bus != null:
                bus.reset_bus()


func play_horn() -> void:
        if horn_player != null:
                horn_player.play()


## Toggle the wireframe view of the collision solids (F5 in-game, or
## --debug-colliders at boot). Built lazily on first use.
func toggle_collision_view() -> void:
        if _collision_view == null:
                _build_collision_view()
        _collision_view.toggle()
        Debug.dlog("[debug] collision view %s" % ("ON" if _collision_view.enabled else "OFF"))


func set_collision_view(on: bool) -> void:
        if _collision_view == null:
                if not on:
                        return
                _build_collision_view()
        _collision_view.set_enabled(on)
        Debug.dlog("[debug] collision view %s" % ("ON" if on else "OFF"))


func _build_collision_view() -> void:
        _collision_view = CollisionDebugViewScript.new()
        _collision_view.name = "CollisionDebugView"
        add_child(_collision_view)
        _collision_view.build(solids, bus)


func _push_stats() -> void:
        Debug.set_stat("fps", Engine.get_frames_per_second())
        Debug.set_stat("state", Game.STATE_NAMES[Game.state])
        Debug.set_stat("bus.kmh", int(bus.kmh()))
        Debug.set_stat("bus.pos", "(%.1f, %.1f, %.1f)" % [bus.global_position.x, bus.global_position.y, bus.global_position.z])
        Debug.set_stat("bus.fuel", "%.1f%%" % bus.fuel)
        Debug.set_stat("bus.money", Game.fmt_money(bus.money))
        Debug.set_stat("bus.passengers", bus.passengers)
        Debug.set_stat("bus.crashes", bus.crashes)
        Debug.set_stat("traffic.count", traffic.cars.size())
        Debug.set_stat("camera", camera.mode_name())
        Debug.set_stat("stops.served", "%d/%d" % [served.size(), stops.size()])
        Debug.set_stat("map", pack.map_name())
        Debug.set_stat("colliders", "%d circles%s" % [solids.size(),
                        " - F5 view ON" if _collision_view != null and _collision_view.enabled else ""])
