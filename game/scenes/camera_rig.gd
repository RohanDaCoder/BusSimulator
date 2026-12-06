extends Camera3D
## Camera rig: chase / driver / cinematic modes, cycle with C.
## Port of src/camera.rs. The camera is its OWN root child of the world -
## never a child of the bus (it would inherit every bump and fight the
## chase smoothing). Updated after the bus moves each frame.

const MODES: PackedStringArray = ["chase", "driver", "cinematic"]

var mode := 0
var _first_frame := true
## Weak link to the bus (menu-pose framing only; the drive modes take the
## bus as an explicit argument - see AGENTS.md invariants).
var bus_ref: Node3D = null


func set_menu_subject(bus: Node3D) -> void:
        bus_ref = bus


func _init() -> void:
        current = true
        fov = 60.0


## Static menu pose (the camera idles here while the menu is up), framed
## relative to the bus so the menu always shows the pack's spawn area - the
## bus itself, close enough to read, sitting right-of-center because the
## menu board hangs on the left edge of the screen.
func set_menu_pose() -> void:
        var c := Vector3(9.0, 11.0, -20.0)
        var look := Vector3(-7.0, 2.2, 40.0)
        if bus_ref != null:
                var b: Vector3 = bus_ref.global_position
                c = b + Vector3(9.0, 11.0, -20.0)
                look = b + Vector3(-7.0, 2.2, 40.0)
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
                        if _first_frame or global_position == Vector3.ZERO:
                                global_position = want
                                _first_frame = false
                        else:
                                var k := 1.0 - exp(-dt * 3.2)
                                global_position = global_position.lerp(want, k)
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
                        if global_position.distance_to(want) > 60.0:
                                global_position = want
                        look_at(look, Vector3.UP)
