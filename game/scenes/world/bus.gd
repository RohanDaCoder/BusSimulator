extends Node3D
## The player bus: content-source mesh parts, content-defined wheels (or
## estimated from the body dims) and the arcade driving physics. Port of
## src/bus/mod.rs (drive_bus + BusState) + src/bus/pack_bus.rs, now fed by
## the ContentSource interface (SCS models: PMD/PMG geometry, PMC collision,
## materials and interior).
##
## This node holds the whole RUN state (BusState parity: speed, steer, yaw,
## fuel, money, passengers, dwell…) — it is the unit a future multiplayer
## session replicates (MultiplayerSynchronizer on these fields; see the
## AGENTS.md multiplayer roadmap). Services live on the autoloads instead.
##
## Model orientation: content models face local +Z (SCS convention), so the
## bus model's nose is local +Z and forward = (sin(yaw), 0, cos(yaw)); the
## rotation is rebuilt from `yaw` every frame (drive_bus parity).

var max_speed := 25.0           # m/s (setup() from the content)
var reverse_speed := 12.0 / 3.6
var length := 12.0
var width := 2.5
var height := 3.2

# ---- run state (BusState parity) ----
var speed := 0.0                # signed m/s
var steer := 0.0                # -1..1
var yaw := PI                   # heading, radians
var fuel := 100.0               # 0..100
var money := 50000
var passengers := 0
var current_target := -1        # nearest unserved stop (-1 = none)
var dwell := 0.0               # boarding countdown
var crashes := 0
var distance := 0.0
var dry_notified := false
var pending_board := 0
## test/demo override ({"fwd": true} from --demo; keyboard input still
## applies for anything not set here)
var test_input: Dictionary = {}

var _spawn_pos := Vector3(2.25, 0.0, 30.0)
var _spawn_yaw := PI
var _wheels: Array = []         # {node, steered, radius, spin}


## Build visuals from the content source, resolve the spawn point, reset the run.
func setup(content, cfg: Dictionary) -> void:
        var def: Dictionary = content.GetBusDef()
        length = float(def.get("length", 12.0))
        width = float(def.get("width", 2.5))
        height = float(def.get("height", 3.2))
        max_speed = maxf(float(def.get("max_speed_kmh", 90.0)), 20.0) / 3.6
        money = int(cfg.get("start_money", 50000))

        # spawn: the content's own placement (already engine-space — the
        # source mirrors X for everything it hands out), else the config fallback
        var spawn: Dictionary = content.GetSpawn()
        if not spawn.is_empty() and spawn.has("pos"):
                _spawn_pos = spawn["pos"]
                _spawn_yaw = float(spawn.get("yaw", PI))
        else:
                _spawn_pos = cfg.get("bus_start", Vector3(2.25, 0.0, 30.0))
                _spawn_yaw = PI

        speed = 0.0
        steer = 0.0
        yaw = _spawn_yaw
        fuel = 100.0
        passengers = 0
        crashes = 0
        distance = 0.0
        dwell = 0.0
        current_target = -1
        pending_board = 0
        dry_notified = false
        global_position = _spawn_pos

        var t0 := Time.get_ticks_msec()
        var built := 0
        var parts: Array = content.GetBusParts()
        for part_v in parts:
                var part: Dictionary = part_v
                var mesh: ArrayMesh = content.GetMesh(str(part.get("mesh", "")))
                if mesh == null:
                        Debug.dlog("[bus] skip part — model missing '%s'" % str(part.get("mesh", "")))
                        continue
                var mi := MeshInstance3D.new()
                mi.mesh = mesh
                mi.transform = part.get("transform", Transform3D.IDENTITY)
                add_child(mi)
                built += 1
        var body_like := false
        for part_v in parts:
                var part: Dictionary = part_v
                var mesh: ArrayMesh = content.GetMesh(str(part.get("mesh", "")))
                if mesh != null:
                        var aabb: AABB = mesh.get_aabb()
                        if maxf(aabb.size.x, aabb.size.z) >= 4.0:
                                body_like = true
        if not body_like:
                # No resolved model spans a bus-like footprint (the installed
                # archives may only carry accessories — mirrors, lights —
                # like the partially-available BSN truck set): drive the
                # placeholder body so the run stays playable, with the real
                # accessory models riding at their own transforms
                _build_fallback_body()
                Debug.dlog("[bus] fallback body built (no body-sized model in the installed content)")

        _build_wheels(content)
        Debug.dlog("[bus] bus '%s' built: %d parts in %d ms" % [
                        content.BusName(), built, Time.get_ticks_msec() - t0])


## A plain bus-sized box with the content set's dimensions — the drivable
## placeholder when the bus models are missing from the installed archives.
func _build_fallback_body() -> void:
        var mi := MeshInstance3D.new()
        var box := BoxMesh.new()
        box.size = Vector3(width, height, length)
        mi.mesh = box
        var mat := StandardMaterial3D.new()
        mat.albedo_color = Color(0.82, 0.16, 0.12)
        mat.roughness = 0.5
        mat.metallic = 0.2
        mi.material_override = mat
        mi.position = Vector3(0.0, height * 0.5, 0.0)
        add_child(mi)
        # windscreen + side stripe: two-tone so the nose direction reads
        var trim := MeshInstance3D.new()
        var trim_box := BoxMesh.new()
        trim_box.size = Vector3(width * 1.01, height * 0.32, length * 0.99)
        trim.mesh = trim_box
        var trim_mat := StandardMaterial3D.new()
        trim_mat.albedo_color = Color(0.95, 0.93, 0.88)
        trim_mat.roughness = 0.4
        trim.material_override = trim_mat
        trim.position = Vector3(0.0, height * 0.78, 0.0)
        add_child(trim)


## ------------------------------------------------------------- driving loop

func update_bus(dt: float, content) -> void:
        var throttle := bool(test_input.get("fwd", false)) or Input.is_action_pressed("drive_forward")
        var braking := bool(test_input.get("brake", false)) or Input.is_action_pressed("drive_back")
        var steer_in := 0.0
        if bool(test_input.get("left", false)) or Input.is_action_pressed("steer_left"):
                steer_in = -1.0
        elif bool(test_input.get("right", false)) or Input.is_action_pressed("steer_right"):
                steer_in = 1.0
        var handbrake := bool(test_input.get("handbrake", false)) or Input.is_action_pressed("handbrake")

        # dry engine: limp home at 20 km/h
        var dry := fuel <= 0.0
        var limit := 20.0 / 3.6 if dry else max_speed

        if throttle and not handbrake and speed < limit:
                var accel := 6.0 if speed < 0.0 else maxf(3.8 - speed / limit * 1.6, 1.4)
                speed += accel * dt
        if braking:
                if speed > 0.05:
                        speed -= 7.5 * dt
                elif not handbrake:
                        speed -= 2.2 * dt
                        if speed < -reverse_speed:
                                speed = -reverse_speed
        if handbrake:
                speed *= maxf(1.0 - 3.2 * dt, 0.0)
        speed *= 1.0 - 0.18 * dt  # drag
        # deadzone: below the 60 Hz accel step (3.8 / 60 = 0.063 m/s) the bus
        # would never leave the standstill — the Rust engine's 0.08 was tuned
        # for slower variable frame steps (Godot physics always ticks at 60 Hz)
        if absf(speed) < 0.05:
                speed = 0.0

        steer += clampf(steer_in - steer, -3.2 * dt, 3.2 * dt)
        var yaw_rate := steer * maxf(1.35 - (absf(speed) / max_speed) * 0.75, 0.35) \
                        * clampf(absf(speed) / 4.5, 0.0, 1.0)
        yaw -= yaw_rate * dt * (1.0 if speed >= 0.0 else -1.0)
        transform.basis = Basis(Vector3.UP, yaw)

        var dist := speed * dt
        # local +Z is the bus model's nose, so the bus drives the way it faces
        var fwd := Vector3(sin(yaw), 0.0, cos(yaw))
        global_position += fwd * dist
        # follow the real terrain: the content's ground-height samples,
        # smoothed so the bus does not snap on grid steps
        var ground: float = content.GroundHeight(global_position.x, global_position.z)
        global_position.y += (ground - global_position.y) * (1.0 - exp(-dt * 10.0))
        distance += absf(dist)

        # ~4.5 km per liter
        fuel -= (absf(dist) / 4500.0) * 100.0
        if fuel <= 0.0:
                fuel = 0.0
                if not dry_notified:
                        dry_notified = true
                        Debug.dlog("[sim] fuel empty — limp mode (20 km/h)")
                        Game.toast.emit("Out of fuel! Refuel at the nearest fuel station.")

        # wheels: spin around the axle (local X), steered wheels turn
        for w in _wheels:
                w["spin"] += speed / maxf(w["radius"], 0.1) * dt
                var spin_q := Quaternion.from_euler(Vector3(w["spin"], 0.0, 0.0))
                var steer_q := Quaternion.from_euler(Vector3(0.0, steer * -0.45, 0.0)) \
                                if w["steered"] else Quaternion.IDENTITY
                var base_q := Quaternion.from_euler(Vector3(0.0, 0.0, PI / 2.0))
                (w["node"] as Node3D).quaternion = steer_q * spin_q * base_q


func kmh() -> float:
        return absf(speed * 3.6)


## ------------------------------------------------------------- collision probe

## Meters of clearance the crash test pads every solid circle with. The
## collision debug view draws this as the nose probe ring: a crash fires
## exactly when that ring overlaps a solid's own ring.
const NOSE_CLEARANCE := 2.2

## The bumper point the crash test drives into solids (45% of the length
## ahead of the bus origin — port of the original nose calculation).
func nose() -> Vector3:
        return global_position + global_transform.basis * Vector3(0.0, 0.0, 1.0) * (length * 0.45)


## Does this solid circle hit the bus? Colliders are XZ circles that carry
## a Y: one outside the bus's own vertical band (a rooftop, a collider
## buried under a hill) can never touch the bodywork — height decides, XZ
## alone did not (that was the "crashes into thin air" bug).
func hits_circle(pos: Vector3, radius: float) -> bool:
        if radius <= 0.0:
                return false
        if pos.y > global_position.y + height + 1.0 or pos.y < global_position.y - 2.0:
                return false
        var n := nose()
        var dx := pos.x - n.x
        var dz := pos.z - n.z
        var r := radius + NOSE_CLEARANCE
        return dx * dx + dz * dz < r * r


func spec() -> Dictionary:
        return {"length": length, "width": width, "height": height, "max_speed": max_speed}


## Snap the bus back to its spawn point (R key).
func reset_bus() -> void:
        global_position = _spawn_pos
        yaw = _spawn_yaw
        speed = 0.0
        steer = 0.0


## ------------------------------------------------------------- wheel build

func _build_wheels(content) -> void:
        _wheels.clear()
        # content wheels are already engine-space (the source mirrors X);
        # the estimated set is engine-space too
        var specs: Array = []
        var defs: Array = content.GetBusWheels()
        if defs.is_empty():
                var wz := length * 0.31
                var wx := maxf(width * 0.5 - 0.15, 0.8)
                var r := clampf(height * 0.14, 0.4, 0.62)
                specs = [
                        {"pos": Vector3(-wx, r, wz), "radius": r, "steered": true},
                        {"pos": Vector3(wx, r, wz), "radius": r, "steered": true},
                        {"pos": Vector3(-wx, r, -wz), "radius": r, "steered": false},
                        {"pos": Vector3(wx, r, -wz), "radius": r, "steered": false},
                ]
                Debug.dlog("[bus] wheels estimated from body dims")
        else:
                for d in defs:
                        specs.append({
                                "pos": d.get("pos", Vector3(0.0, 0.5, 0.0)),
                                "radius": float(d.get("radius", 0.5)),
                                "steered": bool(d.get("steered", false)),
                        })

        for spec in specs:
                var radius := maxf(spec["radius"], 0.1)
                var wheel := Node3D.new()
                wheel.position = spec["pos"]
                # axle axis = local X; spin and steer are applied by update_bus
                wheel.quaternion = Quaternion.from_euler(Vector3(0.0, 0.0, PI / 2.0))
                add_child(wheel)

                var tire := MeshInstance3D.new()
                var tm := CylinderMesh.new()
                tm.top_radius = radius
                tm.bottom_radius = radius
                tm.height = 0.35
                tire.mesh = tm
                var tire_mat := StandardMaterial3D.new()
                tire_mat.albedo_color = Color(0.06, 0.06, 0.07)
                tire.material_override = tire_mat
                wheel.add_child(tire)

                var hub := MeshInstance3D.new()
                var hm := CylinderMesh.new()
                hm.top_radius = radius * 0.55
                hm.bottom_radius = radius * 0.55
                hm.height = 0.37
                hub.mesh = hm
                var hub_mat := StandardMaterial3D.new()
                hub_mat.albedo_color = Color(0.72, 0.74, 0.78)
                hub_mat.metallic = 0.8
                hub_mat.roughness = 0.3
                hub.material_override = hub_mat
                wheel.add_child(hub)

                _wheels.append({"node": wheel, "steered": spec["steered"], "radius": radius, "spin": 0.0})
        if not _wheels.is_empty():
                Debug.dlog("[bus] %d wheels" % _wheels.size())
