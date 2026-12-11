extends TestCase
## Camera collision: the chase/cinematic pull-in against the world's solid
## circles + the content ground samples (camera_rig.gd::_resolve_cam_pos) —
## cameras never sit inside geometry (AGENTS.md §3: the camera is its own
## root child, updated after the bus moves).

func run() -> void:
	print("=== camera collision ===")
	_check("cam: fixture content loads",
			Game.load_content_path(ProjectSettings.globalize_path("user://scs_fixture")))
	var rig: Camera3D = (load("res://scenes/camera_rig.gd") as GDScript).new()
	add_child(rig)
	var bus := Node3D.new()
	add_child(bus)
	# yaw 0 -> nose +Z, so the chase camera wants to sit 17.5 m BEHIND (-Z)
	# and 6.65 m above the bus; the fixture terrain is flat 0 around
	# x = -5, z = 5 (the 0-corner of the 2x2 height grid) - a clean corridor
	bus.global_position = Vector3(-5.0, 0.0, 5.0)
	var spec := {"length": 10.0, "width": 2.5, "height": 3.0}

	# (the fixture terrain is flat y=0 everywhere: every ground clamp lands
	# at ground + 0.9)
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

	# the ground clamp: a camera below the content terrain is lifted onto it
	# (the fixture terrain is flat y=0, so the clamp lands at ground + 0.9)
	rig.set_collision_solids([])
	var lifted: Vector3 = rig._resolve_cam_pos(Vector3(-5.0, 0.0, 5.0), Vector3(-5.0, -4.0, 25.0))
	_check("cam: under-terrain camera lifted onto the ground",
			absf(lifted.y - 0.9) < 0.01 and absf(lifted.x + 5.0) < 0.01 and absf(lifted.z - 25.0) < 0.01)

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

	rig.queue_free()
	bus.queue_free()
