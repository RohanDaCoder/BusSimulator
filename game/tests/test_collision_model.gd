extends TestCase
## The solids-circle collision model (AGENTS.md §3): the bus's own hit test
## (nose circle + height band — nothing collides in thin air), the
## build-time collider classification (road ribbons never block, road
## corridor footprints never block), and the F5 wireframe view that renders
## exactly that model. Runs on the synthetic SCS fixture content (written
## earlier by test_scs_loader).

func run() -> void:
        print("=== collision model ===")
        # ---- the bus hit test: nose circle + height band ----
        var bus: Node3D = (load("res://scenes/world/bus.gd") as GDScript).new()
        add_child(bus)
        bus.length = 10.0
        bus.width = 2.5
        bus.height = 3.0
        bus.global_position = Vector3(0.0, 0.0, 0.0)
        bus.transform.basis = Basis()  # yaw 0: the nose points +Z
        _check("hit: nose sits 45% of the length ahead",
                        bus.nose().is_equal_approx(Vector3(0.0, 0.0, 4.5)))
        _check("hit: in-band circle ahead of the nose hits",
                        bus.hits_circle(Vector3(0.0, 0.0, 6.0), 1.0))
        _check("hit: same circle floating above the band never hits",
                        not bus.hits_circle(Vector3(0.0, 5.0, 6.0), 1.0))
        _check("hit: same circle buried under the road never hits",
                        not bus.hits_circle(Vector3(0.0, -3.0, 6.0), 1.0))
        _check("hit: clear circle misses", not bus.hits_circle(Vector3(0.0, 0.0, 20.0), 1.0))
        _check("hit: zero-radius circle never hits", not bus.hits_circle(Vector3(0.0, 0.0, 6.0), 0.0))
        bus.global_position = Vector3(0.0, 3.0, 0.0)
        _check("hit: the band follows the bus uphill",
                        bus.hits_circle(Vector3(0.0, 5.0, 6.0), 1.0))
        bus.queue_free()

        # ---- the world build classifies its colliders ----
        var prev_content: Variant = Game.content
        Game.content = null
        _check("model: fixture content loads",
                        Game.load_content_path(ProjectSettings.globalize_path("user://scs_fixture")))
        var world: Node3D = (load("res://scenes/world/world.gd") as GDScript).new()
        add_child(world)
        world.build()
        _check("model: road ribbons never enter the bus colliders",
                        world.solids.all(func(s: Dictionary) -> bool:
                                        return str(s.get("name", "")) != "road"))
        _check("model: the building instance solid stays",
                        world.solids.any(func(s: Dictionary) -> bool:
                                        return str(s.get("name", "")) == "building"))
        _check("model: the station footprint circle is dropped (reaches the road corridor)",
                        not world.solids.any(func(s: Dictionary) -> bool:
                                        return str(s.get("name", "")) == "station"))
        _check("model: the tree solid stays (small circle off the corridor)",
                        world.solids.any(func(s: Dictionary) -> bool:
                                        return str(s.get("name", "")) == "tree"))

        # ---- the F5 wireframe view ----
        world.toggle_collision_view()
        var view = world.get_node_or_null("CollisionDebugView")
        _check("view: exists after the first toggle", view != null)
        if view != null:
                _check("view: the toggle turned it on", view.enabled and view.visible)
                var baked: Array = view.get_children().filter(func(c: Node) -> bool: return c is MeshInstance3D)
                var wire_ok := false
                if baked.size() == 2:
                        var verts_v = (baked[0] as MeshInstance3D).mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
                        wire_ok = typeof(verts_v) == TYPE_PACKED_VECTOR3_ARRAY \
                                        and (verts_v as PackedVector3Array).size() >= world.solids.size() * 32
                _check("view: wireframe baked (ring + ticks per solid)", wire_ok)
                # two frames: process_frame resumes before the view's own
                # _process of that frame has run
                await get_tree().process_frame
                await get_tree().process_frame
                _check("view: nose probe rides the bus bumper",
                                (baked[1] as MeshInstance3D).global_position.is_equal_approx(world.bus.nose()))
                world.toggle_collision_view()
                _check("view: the second toggle hides it", not view.visible and not view.enabled)

        Game.content = prev_content
        world.queue_free()
        await get_tree().process_frame
