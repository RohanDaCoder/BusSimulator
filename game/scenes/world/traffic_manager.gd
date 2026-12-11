extends Node3D
## AI traffic: the content set's own vehicle models placed as WORLD-space
## cars on the map's road network. Port of build_traffic (pack_scene.rs) +
## update_traffic (world/mod.rs), now fed by the ContentSource interface
## (AI vehicle defs from the mod's def/vehicle traffic units).
##
## Cars are children of this node, which sits at the world origin — their
## positions are world positions, never anchored to the bus or the camera.
## Each frame every car samples the road network around itself, steers
## toward the local road heading, eases into its left-hand lane and moves
## forward under its own steam. Cars the player leaves ~300 m behind (or
## that lose the mapped road) are recycled to a fresh road spot near the
## bus — traffic drives the map's real roads and nothing else.
##
## Multiplayer note: car placement goes through RoadNetwork.respawn's
## deterministic LCG and per-frame motion is closed-form — a host can own
## this list and replicate {heading, speed, lane} + spawn seeds later.

var cars: Array = []  # {node: MeshInstance3D, speed, lane, heading, lost}

var _net: RoadNetwork = null
var _content = null


## Spawn cars around the content's own bus placement. Returns cars spawned.
func build(content, cfg: Dictionary, net: RoadNetwork) -> int:
        cars.clear()
        _content = content
        _net = net
        var defs: Array = content.GetTrafficVehicles()
        if defs.is_empty():
                return 0
        if net.length() < 8:
                Debug.dlog("[scene] only %d road samples — no AI traffic (nothing to steer by)" % net.length())
                return 0
        # the content's own placement of the player bus: traffic spawns on
        # the road around it, facing along the same road
        var spawn: Dictionary = content.GetSpawn()
        var base := Vector2(0.0, 0.0)
        var base_yaw := PI
        if not spawn.is_empty() and spawn.has("pos"):
                var pos: Vector3 = spawn["pos"]
                base = Vector2(pos.x, pos.z)
                base_yaw = float(spawn.get("yaw", PI))
        var count: int = maxi(int(cfg.get("traffic_count", 12)), 1)
        var per: int = maxi(int(count / max(defs.size(), 1)), 1)

        for i in defs.size():
                var def: Dictionary = defs[i]
                var mesh: ArrayMesh = content.GetMesh(str(def.get("mesh", "")))
                if mesh == null:
                        continue
                for k in per:
                        var spot: Dictionary = net.respawn(base, base_yaw)
                        if spot.is_empty():
                                break  # no road spot left to place this car on
                        var heading: float = spot["heading"]
                        var p: Vector2 = spot["pos"]
                        var car := MeshInstance3D.new()
                        car.mesh = mesh
                        var mat = content.GetMaterial(str(def.get("material", "")))
                        if mat != null:
                                car.material_override = mat
                        add_child(car)
                        car.global_position = Vector3(p.x, _content.GroundHeight(p.x, p.y) + 0.05, p.y)
                        car.basis = Basis(Vector3.UP, heading)
                        var cruise := float(cfg.get("traffic_speed_kmh", 40.0)) / 3.6 \
                                        * (0.8 + float((i * 7 + k * 3) % 5) * 0.1)
                        var lane := 2.4 + float((i + k) % 3) * 0.45
                        cars.append({"node": car, "speed": cruise, "lane": lane, "heading": heading, "lost": 0.0})
        Debug.dlog("[scene] %d traffic cars placed on the road network" % cars.size())
        return cars.size()


## Per-frame steering + recycling (update_traffic port). dt is clamped at
## 0.1 s so a hitch never teleports a car through a bend.
func update_traffic(dt: float, bus, content) -> void:
        if _net == null or _net.is_empty() or cars.is_empty():
                return
        var dts := minf(dt, 0.1)
        var bus_xz := Vector2(bus.global_position.x, bus.global_position.z)
        var bus_yaw: float = bus.yaw

        for car in cars:
                var node: MeshInstance3D = car["node"]
                var pxz := Vector2(node.global_position.x, node.global_position.z)
                # recycle: too far from the bus, or lost the road for too long
                if pxz.distance_squared_to(bus_xz) > 300.0 * 300.0 or car["lost"] > 1.5:
                        var spot: Dictionary = _net.respawn(bus_xz, bus_yaw)
                        if not spot.is_empty():
                                car["heading"] = spot["heading"]
                                car["lost"] = 0.0
                                pxz = spot["pos"]
                                node.global_position = Vector3(pxz.x, node.global_position.y, pxz.y)
                        else:
                                # no road near the bus at all — park the car where it is
                                # (out of sight) and try again next frame
                                car["lost"] = 0.0
                                continue
                # steer along the road: samples around the car set its heading and
                # pull it laterally into its lane
                var sampled: Dictionary = _net.sample(node.global_position.x, node.global_position.z, 26.0, car["heading"])
                if not sampled.is_empty():
                        if int(sampled["n"]) >= 2:
                                car["lost"] = 0.0
                                car["heading"] = RoadNetwork.lerp_angle(car["heading"], sampled["heading"], minf(6.0 * dts, 1.0))
                                var d := Vector2(sin(car["heading"]), cos(car["heading"]))
                                var left := Vector2(d.y, -d.x)
                                # lateral error only: distance off the lane line
                                var center: Vector2 = sampled["center"]
                                var err: float = (pxz - center).dot(left) - float(car["lane"])
                                var k := minf(2.5 * dts, 1.0)
                                node.global_position.x -= left.x * err * k
                                node.global_position.z -= left.y * err * k
                        else:
                                car["lost"] += dts
                else:
                        # off the mapped road (parking lot, unmapped stretch): keep the
                        # heading; a car without marker support for 1.5 s is recycled
                        car["lost"] += dts
                # move forward under its own steam, in world space
                var d := Vector2(sin(car["heading"]), cos(car["heading"]))
                node.global_position.x += d.x * car["speed"] * dts
                node.global_position.z += d.y * car["speed"] * dts
                node.global_position.y = _content.GroundHeight(node.global_position.x, node.global_position.z) + 0.05
                node.basis = Basis(Vector3.UP, car["heading"])
