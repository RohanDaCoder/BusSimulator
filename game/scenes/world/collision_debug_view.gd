extends Node3D
## Wireframe debug view of the collision solids (F5 / --debug-colliders).
## The game has NO physics bodies — collisions are the solids-circle model
## (world.gd::_check_collisions), so Godot's own --debug-collisions shows
## nothing. This is that view for this model: one wireframe ring per solid
## circle, drawn at the circle's own height and radius, plus the bus's nose
## probe (the NOSE_CLEARANCE ring riding the bumper point — a crash fires
## exactly when the probe ring overlaps a solid's ring). Unlit, drawn over
## everything: a collider hidden behind a building still shows. Purely a
## viewer — it never feeds anything back into gameplay.

const BusScript := preload("res://scenes/world/bus.gd")

const RING_SEGMENTS := 16
## height of the four vertical depth ticks on every ring: a flat circle at
## roof height only reads as "floating in the air" if it is drawn in space
const TICK := 0.6
const RING_COLOR := Color(1.0, 0.25, 0.1, 0.9)
const PROBE_COLOR := Color(1.0, 0.95, 0.85, 0.95)

var enabled := false

var _bus = null  # bus.gd node or null (packs without a bus show no probe)
var _probe: MeshInstance3D = null


## Bake the static wireframe: every solid circle as a ring + depth ticks,
## then the nose probe ring (built OFF — world.gd turns it on).
func build(solids: Array, bus) -> void:
        _bus = bus
        var pts := PackedVector3Array()
        var cols := PackedColorArray()
        for s_v in solids:
                var s: Dictionary = s_v
                var c: Vector3 = s["pos"]
                var r := maxf(float(s["radius"]), 0.3)
                _append_ring(pts, cols, c, r, RING_COLOR)
        add_child(_lines_mesh(pts, cols))
        var ppts := PackedVector3Array()
        var pcols := PackedColorArray()
        _append_ring(ppts, pcols, Vector3.ZERO, BusScript.NOSE_CLEARANCE, PROBE_COLOR)
        var k := BusScript.NOSE_CLEARANCE * 0.4
        for d in [Vector3(-k, 0.0, 0.0), Vector3(k, 0.0, 0.0),
                        Vector3(0.0, 0.0, -k), Vector3(0.0, 0.0, k)]:
                ppts.append(d)
                pcols.append(PROBE_COLOR)
        _probe = _lines_mesh(ppts, pcols)
        add_child(_probe)
        set_enabled(false)


func set_enabled(on: bool) -> void:
        enabled = on
        visible = on
        set_process(on)


func toggle() -> void:
        set_enabled(not enabled)


func _process(_dt: float) -> void:
        # the probe rides the bus's bumper point while driving
        if _bus != null and is_instance_valid(_bus):
                _probe.global_position = _bus.nose()
        elif _probe != null:
                _probe.visible = false


# ---------------------------------------------------------------------------
# wireframe baking
# ---------------------------------------------------------------------------

## One ring (line segments) + four vertical depth ticks, all colored alike.
func _append_ring(pts: PackedVector3Array, cols: PackedColorArray, center: Vector3, r: float, color: Color) -> void:
        for i in RING_SEGMENTS:
                var a0 := TAU * i / RING_SEGMENTS
                var a1 := TAU * (i + 1) / RING_SEGMENTS
                pts.append(center + Vector3(cos(a0) * r, 0.0, sin(a0) * r))
                pts.append(center + Vector3(cos(a1) * r, 0.0, sin(a1) * r))
                cols.append(color)
                cols.append(color)
        for k in 4:
                var d := Vector3(cos(PI * k / 2.0) * r, 0.0, sin(PI * k / 2.0) * r)
                pts.append(center + d)
                pts.append(center + d + Vector3(0.0, TICK, 0.0))
                cols.append(color)
                cols.append(color)


func _lines_mesh(pts: PackedVector3Array, cols: PackedColorArray) -> MeshInstance3D:
        var arrays := []
        arrays.resize(Mesh.ARRAY_MAX)
        arrays[Mesh.ARRAY_VERTEX] = pts
        arrays[Mesh.ARRAY_COLOR] = cols
        var mesh := ArrayMesh.new()
        mesh.add_surface_from_arrays(Mesh.PRIMITIVE_LINES, arrays)
        var mi := MeshInstance3D.new()
        mi.mesh = mesh
        mi.material_override = _line_material()
        return mi


static func _line_material() -> StandardMaterial3D:
        var m := StandardMaterial3D.new()
        m.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
        m.vertex_color_use_as_albedo = true
        m.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
        m.no_depth_test = true  # colliders must show through buildings — that is the point
        return m
