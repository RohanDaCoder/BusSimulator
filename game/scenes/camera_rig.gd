extends Camera3D
## Camera rig: chase / driver / cinematic modes, cycle with C.
## Port of src/camera.rs. The camera is its OWN root child of the world -
## never a child of the bus (it would inherit every bump and fight the
## chase smoothing). Updated after the bus moves each frame.
##
## Camera collision: the game has NO physics bodies (collision is the
## solids-circle model, see AGENTS.md), so the pull-in is resolved against
## the world's own collider data - the segment subject->camera is shortened
## to the first solid circle it would enter (XZ, the same circles the bus
## crashes into), and the height is clamped to the content ground grid, so
## the camera never sits inside a building or under the terrain. Driver mode
## is exempt: the seat is inside the bus by design. Road-furniture circles
## never reach this rig or the bus at all — world.gd classifies them out of
## the solids at build time (see _build_instances).

const MODES: PackedStringArray = ["chase", "driver", "cinematic"]

## Meters kept clear of any solid circle and of the pack ground (a little
## over the camera near-plane half size - the probe radius idiom from the
## camera-systems skill).
const CAM_CLEARANCE := 0.9
## Default XZ floor for the pull-in on poses that carry no bus dims (the
## menu pose): the camera never crosses this close to the subject, so a
## degenerate case (a solid overlapping the subject itself) still frames
## the pivot instead of collapsing onto it. The drive modes raise this to
## the bus's own half-extent: the camera never enters the bus bodywork.
const MIN_SUBJECT_DIST := 1.2

var mode := 0
var _first_frame := true
## Weak link to the bus (menu-pose framing only; the drive modes take the
## bus as an explicit argument - see AGENTS.md invariants).
var bus_ref: Node3D = null
## The world's blocking circles {pos: Vector3, radius: float} - another
## weak data reference like bus_ref, set once by world.gd after the solids
## are built. Empty means no collision resolution (tests, packless boot).
var solids: Array = []


func set_menu_subject(bus: Node3D) -> void:
        bus_ref = bus


## Collision data: the world's blocking circles (world.gd::_build_solids
## and the per-instance solids - the same list _check_collisions uses).
func set_collision_solids(list: Array) -> void:
        solids = list


func _init() -> void:
        current = true
        fov = 60.0


## Static menu pose (the camera idles here while the menu is up), framed
## relative to the bus so the menu always shows the content's spawn area - the
## bus itself, close enough to read, sitting right-of-center because the
## menu board hangs on the left edge of the screen.
func set_menu_pose() -> void:
        var c := Vector3(9.0, 11.0, -20.0)
        var look := Vector3(-7.0, 2.2, 40.0)
        if bus_ref != null:
                var b: Vector3 = bus_ref.global_position
                c = b + Vector3(9.0, 11.0, -20.0)
                look = b + Vector3(-7.0, 2.2, 40.0)
                c = _resolve_cam_pos(b, c)
        global_position = c
        look_at(look, Vector3.UP)
        _first_frame = true


func cycle() -> void:
        mode = (mode + 1) % MODES.size()
        _first_frame = true
        Debug.dlog("[input] camera -> %s" % MODES[mode])


func mode_name() -> String:
        return MODES[mode]


## Port of update_camera. dt = physics delta; spec = bus dims dictionary
## {length, height}. The bus model's nose is local +Z.
func update_camera(dt: float, bus: Node3D, spec: Dictionary) -> void:
        var p := bus.global_position
        var fwd: Vector3 = bus.global_transform.basis * Vector3(0.0, 0.0, 1.0)
        var length := float(spec.get("length", 12.0))
        var height := float(spec.get("height", 3.2))
        match mode:
                0:  # chase: behind and above the bus, smoothed (frame-rate independent)
                        var want := p - fwd * (length * 1.15 + 6.0) + Vector3.UP * (height * 1.35 + 2.6)
                        var look := p + fwd * 12.0 + Vector3.UP * 1.8
                        # the camera never pulls in past the bus's own rear
                        var cam_floor := maxf(length * 0.5 + CAM_CLEARANCE, MIN_SUBJECT_DIST)
                        if _first_frame or global_position == Vector3.ZERO:
                                global_position = _resolve_cam_pos(p, want, cam_floor)
                                _first_frame = false
                        else:
                                var k := 1.0 - exp(-dt * 3.2)
                                global_position = _resolve_cam_pos(p, global_position.lerp(want, k), cam_floor)
                        look_at(look, Vector3.UP)
                1:  # driver: in the cab behind the windshield, right-hand seat
                        var local := Vector3(-0.45, height * 0.52, length * 0.29)
                        var world_pos: Vector3 = bus.global_transform * local
                        global_position = world_pos
                        look_at(world_pos + fwd * 30.0 + Vector3.UP * -1.2, Vector3.UP)
                2:  # cinematic: fixed tripods every ~400 m along Z
                        var tripod := floorf(p.z / 400.0) * 400.0 + 200.0
                        var want := Vector3(-14.0, 6.5, tripod)
                        var look := p + Vector3.UP * 2.0
                        var cam_floor := maxf(float(spec.get("width", 2.5)) * 0.5 + CAM_CLEARANCE, MIN_SUBJECT_DIST)
                        if global_position.distance_to(want) > 60.0:
                                global_position = _resolve_cam_pos(p, want, cam_floor)
                        look_at(look, Vector3.UP)


## Resolve a camera position against the world's colliders: the segment
## subject->cam is pulled in front of the first solid circle it would enter
## (XZ segment-vs-circle, the same collider model as the bus crash check),
## and the height is lifted onto the content ground when the terrain rises
## above the camera. Taking the NEAREST entry along the segment in one pass
## leaves the shortened segment clear of every circle, so a single pass
## suffices. The occlusion-ray pattern from the camera-systems skill,
## bound to this game's own collision data instead of physics bodies.
## `min_dist` is the pull-in floor (the bus's own half-extent in drive
## modes): the camera never crosses it, and a circle whose entry sits
## closer than that has NO pocket between the obstacle and the bus - the
## subject is grazing it (overlapping urban circles, a wall the bus stands
## against, road-furniture shells) - such a circle could only glue the
## camera onto the bus, never frame it, so it is skipped and the deeper
## circles decide the pull-in.
func _resolve_cam_pos(subject: Vector3, cam: Vector3, min_dist: float = MIN_SUBJECT_DIST) -> Vector3:
        var pos := cam
        var seg := Vector2(cam.x - subject.x, cam.z - subject.z)
        var dist := seg.length()
        if dist > 0.001 and not solids.is_empty():
                var dir := seg / dist
                var keep := dist
                for s_v in solids:
                        var s: Dictionary = s_v
                        var c: Vector3 = s["pos"]
                        var raw := float(s["radius"])
                        if raw <= 0.0:
                                continue
                        var radius := raw + CAM_CLEARANCE
                        var to_c := Vector2(c.x - subject.x, c.z - subject.z)
                        var t := to_c.dot(dir)
                        if t < -radius or t > keep + radius:
                                continue  # circle center behind the subject or past the camera
                        var perp2 := to_c.length_squared() - t * t
                        var rr := radius * radius
                        if perp2 > rr:
                                continue  # the segment passes the circle clear
                        var entry := t - sqrt(rr - perp2)
                        if entry < min_dist:
                                continue  # no pocket between bus and obstacle: grazing clutter
                        keep = minf(keep, entry)
                var u := clampf(keep, minf(min_dist, dist), dist) / dist
                pos = subject + (cam - subject) * u
        if Game.content != null:
                var ground: float = Game.content.GroundHeight(pos.x, pos.z)
                pos.y = maxf(pos.y, ground + CAM_CLEARANCE)
        return pos
