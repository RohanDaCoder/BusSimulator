extends Node3D
## The world domain: everything the player drives through, built from the
## loaded content source's REAL map. Port of src/world/* + src/flow.rs.
##
## Zero content: without a content source nothing exists (reVC model). Sky
## and light are engine infrastructure (colors from the content). Everything
## lives in WORLD space; the camera and traffic are root children, never
## entangled.
##
## Frame chain (SimSet parity): Drive -> Traffic -> Collisions -> Stops ->
## Camera -> Hud/Stats. Do not reorder without a reason. Region streaming
## runs before the chain (it only toggles visibility of far groups).
##
## Static geometry arrives as instances from the source (SCS sector items:
## buildings, trees, road ribbons), grouped into MultiMeshes per
## (mesh, material) and per REGION; regions around the bus are visible,
## far ones hidden — the map streams without rebuilding nodes.

const CameraRigScript := preload("res://scenes/camera_rig.gd")
const BusScript := preload("res://scenes/world/bus.gd")
const TrafficManagerScript := preload("res://scenes/world/traffic_manager.gd")
const CollisionDebugViewScript := preload("res://scenes/world/collision_debug_view.gd")

## Visible radius around the bus, meters (regions outside are hidden).
const STREAM_RADIUS := 700.0

var content = null  # ContentSource (set by build())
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
## region key (Vector2i) -> Node3D group (streaming)
var _regions: Dictionary = {}
var _region_nodes: Array = []

var horn_player: AudioStreamPlayer
var engine_player: AudioStreamPlayer


## Build everything from the content source. Call once after instancing.
func build() -> void:
        content = Game.content
        assert(content != null and content.HasScene())
        var t0 := Time.get_ticks_msec()

        _build_environment()
        _build_terrain()
        # the road network precedes the instances: instance colliders are
        # classified against the road corridor (footprints)
        net = _build_road_network()
        var n_spawned := _build_instances()
        _build_stops()
        _build_fuel_stations()
        camera.set_collision_solids(solids)
        traffic = TrafficManagerScript.new()
        traffic.name = "Traffic"
        add_child(traffic)
        var n_traffic: int = traffic.build(content, Game.cfg, net)
        if content.HasBus():
                bus = BusScript.new()
                bus.name = "Bus"
                add_child(bus)
                bus.setup(content, Game.cfg)
        _setup_audio()
        camera.set_menu_subject(bus)
        set_menu_camera()
        if "--debug-colliders" in Game.args:
                set_collision_view(true)
        Debug.dlog("[scene] map '%s': %d entities + %d traffic in %d ms" % [
                        content.MapName(), n_spawned, n_traffic, Time.get_ticks_msec() - t0])


# ---------------------------------------------------------------------------
# per-frame chain (Drive state only)
# ---------------------------------------------------------------------------

func _physics_process(dt: float) -> void:
        if Game.state != Game.State.DRIVE or bus == null:
                return
        _stream_regions()
        bus.update_bus(dt, content)
        traffic.update_traffic(dt, bus, content)
        _check_collisions()
        _serve_stops(dt)
        camera.update_camera(dt, bus, bus.spec())
        _update_engine_audio()
        _push_stats()


## Toggle far region groups by distance to the bus (the streaming half of
## the world build: geometry outside the radius costs nothing to render).
func _stream_regions() -> void:
        if _region_nodes.is_empty() or bus == null:
                return
        var bus_x := bus.global_position.x
        var bus_z := bus.global_position.z
        for region in _region_nodes:
                var pos: Vector3 = region.get_meta("center", Vector3.ZERO)
                region.visible = (pos.x - bus_x) * (pos.x - bus_x) \
                                + (pos.z - bus_z) * (pos.z - bus_z) \
                                <= STREAM_RADIUS * STREAM_RADIUS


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
                        Game.toast.emit("+%s (%d passengers) - %s" % [Game.fmt_money(fare), n, str(stops[target]["name"])])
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
# building (port of pack_scene.rs, now fed by the ContentSource interface)
# ---------------------------------------------------------------------------

func _build_environment() -> void:
        var sky: Array = content.GetSkyColor()
        var ambient: Array = content.GetAmbientColor()
        if sky.is_empty():
                sky = [0.55, 0.72, 0.94]
        if ambient.is_empty():
                ambient = [1.0, 0.98, 0.92]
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
        if not sky.is_empty():
                Debug.dlog("[sky] content sky color %s, ambient %s" % [str(sky), str(ambient)])


func _build_terrain() -> void:
        # the map's terrain arrives as content instances (SCS terrain quads);
        # the engine only adds the horizon plane the source cannot provide
        var plane := MeshInstance3D.new()
        var box := BoxMesh.new()
        box.size = Vector3(4000.0, 0.1, 4000.0)
        plane.mesh = box
        var ground := StandardMaterial3D.new()
        ground.albedo_color = Color(0.24, 0.34, 0.18)
        ground.roughness = 1.0
        plane.material_override = ground
        plane.position = Vector3(0.0, -0.06, 0.0)
        add_child(plane)
        Debug.dlog("[scene] ground plane 4000x4000 (content terrain instances ride on top)")


## Every static instance at its engine-space transform. Instances sharing a
## (mesh, material) pair go into ONE MultiMesh per REGION - the Godot
## equivalent of the old engine's draw-call batching, and the streaming unit
## (regions around the bus stay visible, far ones are hidden).
func _build_instances() -> int:
        var instances: Array = content.GetStaticInstances()
        var n_solid := 0
        var n_footprint := 0
        var n_bad := 0
        # region -> (mesh key, material key) -> {mesh, mat, transforms, centers}
        var groups: Dictionary = {}
        for inst_v in instances:
                var inst: Dictionary = inst_v
                var mesh_key := str(inst.get("mesh", ""))
                var mesh: ArrayMesh = content.GetMesh(mesh_key)
                if mesh == null:
                        n_bad += 1
                        continue
                var mat = content.GetMaterial(str(inst.get("material", "")))
                var t: Transform3D = inst.get("transform", Transform3D.IDENTITY)
                var region: Vector2i = inst.get("region", Vector2i.ZERO)
                if not groups.has(region):
                        groups[region] = {}
                var mk := mesh.get_instance_id()
                if not groups[region].has(mk):
                        groups[region][mk] = {"mesh": mesh, "mat": mat, "transforms": []}
                groups[region][mk]["transforms"].append(t)
                # the instance's own collision circles (SCS .pmc proxies),
                # transformed into world space: big footprints that reach the
                # road corridor never block (the same rule the map's own
                # solids follow)
                var colliders: Array = inst.get("colliders", [])
                var i := 0
                while i + 1 < colliders.size():
                        var local: Vector2 = colliders[i]
                        var radius := (colliders[i + 1] as Vector2).x
                        if radius > 0.0 and bool(inst.get("solid", true)):
                                # the instance transform carries the map item's
                                # scale — the local circle center rides it, and
                                # so must the radius (a 2x building, a 2x circle)
                                var sc := t.basis.get_scale()
                                radius *= absf((sc.x + sc.z) * 0.5)
                                var world := t * Vector3(local.x, 0.0, local.y)
                                if radius >= 9.0 and net.near_marker(world.x, world.z, radius + 6.0):
                                        n_footprint += 1
                                else:
                                        solids.append({"pos": Vector3(world.x, t.origin.y, world.z),
                                                        "radius": radius, "name": str(inst.get("name", ""))})
                                        n_solid += 1
                        i += 2
        var spawned := 0
        for region_key: Vector2i in groups:
                var region_node := Node3D.new()
                region_node.name = "Region_%d_%d" % [region_key.x, region_key.y]
                add_child(region_node)
                var center := Vector3.ZERO
                var count := 0
                for g in groups[region_key].values():
                        var transforms: Array = g["transforms"]
                        if transforms.is_empty():
                                continue
                        var mmi := MultiMeshInstance3D.new()
                        var mm := MultiMesh.new()
                        mm.transform_format = MultiMesh.TRANSFORM_3D
                        mm.mesh = g["mesh"]
                        mm.instance_count = transforms.size()
                        for i in transforms.size():
                                mm.set_instance_transform(i, transforms[i])
                                center += (transforms[i] as Transform3D).origin
                                count += 1
                        mmi.multimesh = mm
                        if g["mat"] != null:
                                mmi.material_override = g["mat"]
                        region_node.add_child(mmi)
                        spawned += transforms.size()
                region_node.set_meta("center", center / maxf(count, 1.0))
                _region_nodes.append(region_node)
        _stream_regions()
        Debug.dlog("[scene] %d instances in %d regions (%d solid circles, %d footprints, %d bad meshes)" % [
                        instances.size(), groups.size(), n_solid, n_footprint, n_bad])
        return spawned


func _build_road_network() -> RoadNetwork:
        # the content source's road samples are already engine-space
        # Vector3(x, z, yaw) — the packing RoadNetwork.from_markers expects
        var samples: Array = content.GetRoadNetwork()
        var markers := PackedVector3Array()
        for v in samples:
                markers.append(v)
        var road_net := RoadNetwork.from_markers(markers)
        Debug.dlog("[scene] road network: %d samples" % road_net.length())
        return road_net


func _build_stops() -> void:
        var stop_defs: Array = content.GetStops()
        var person_mat := StandardMaterial3D.new()
        person_mat.albedo_color = Color(0.75, 0.2, 0.2)
        person_mat.roughness = 0.8
        for i in stop_defs.size():
                var h: Dictionary = stop_defs[i]
                var pos: Vector3 = h.get("pos", Vector3.ZERO)
                var radius := float(h.get("radius", 9.5))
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


func _build_fuel_stations() -> void:
        for p in content.GetFuelStations():
                fuel_stations.append(p)


func _setup_audio() -> void:
        var horn: AudioStream = content.GetHorn()
        if horn != null:
                horn_player = AudioStreamPlayer.new()
                horn_player.stream = horn
                horn_player.volume_db = -6.0
                add_child(horn_player)
        var engine: AudioStream = content.GetEngineSound()
        if engine != null:
                engine_player = AudioStreamPlayer.new()
                engine_player.stream = engine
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
        Debug.set_stat("map", content.MapName())
        Debug.set_stat("colliders", "%d circles%s" % [solids.size(),
                        " - F5 view ON" if _collision_view != null and _collision_view.enabled else ""])
