extends TestCase
## BMSH codec units + the transform half of BspkPack: parse/winding/
## flat-shade paths, rejection of malformed buffers, bounding size, and
## the mirrored Unity→Godot transform rules (AGENTS.md §3 — never
## hand-mirror gameplay code, these two functions are the convention).

const BmshBuilder := preload("res://tests/helpers/bmsh_builder.gd")

func run() -> void:
	print("=== units: bmsh codec + transforms ===")
	var quad := [
		Vector3(-1.0, 0.0, -1.0), Vector3(1.0, 0.0, -1.0),
		Vector3(1.0, 0.0, 1.0), Vector3(-1.0, 0.0, 1.0),
	]
	var mesh := Bmsh.parse(BmshBuilder.build(3, quad, [0, 1, 2, 0, 2, 3]))
	_check("bmsh: mesh built", mesh != null)
	if mesh != null:
		var arrays := mesh.surface_get_arrays(0)
		var verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		var idx: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
		_check("bmsh: vertex count", verts.size() == 4)
		_check("bmsh: winding flipped for CW front (Bevy is CCW)",
				idx.size() == 6 and idx[1] == 2 and idx[2] == 1 and idx[4] == 3 and idx[5] == 2)

	var flat := Bmsh.parse(BmshBuilder.build(0, [Vector3(-1, 0, 0), Vector3(0, 1, 0), Vector3(1, 0, 0)], [0, 1, 2]))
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
			Bmsh.parse(BmshBuilder.build(3, quad, [0, 1, 2, 0, 2, 3]).slice(0, 30)) == null)

	var size := Bmsh.size(BmshBuilder.build(0, quad, [0, 1, 2]))
	_check("bmsh: bounding box size", absf(size.x - 2.0) < 0.01 and absf(size.z - 2.0) < 0.01)

	var t := BspkPack.to_transform({"pos": [1.0, 2.0, 3.0], "rot": [0.0, 0.0, 0.0, 1.0]})
	_check("to_transform: X mirrored", t.origin.is_equal_approx(Vector3(-1.0, 2.0, 3.0)))
	var tc := BspkPack.to_transform({"pos": [0.0, 0.0, 0.0], "rot": [0.0, 0.0, 0.7071, 0.7071], "scale": [2.0, 2.0, 2.0]})
	var expected := Transform3D(Basis(Quaternion(0.0, 0.0, -0.7071, 0.7071)).scaled(Vector3(2, 2, 2)), Vector3.ZERO)
	_check("to_transform: quaternion conjugated + scale", tc.basis.is_equal_approx(expected.basis))
	var ts := BspkPack.to_transform({"pos": [5.0, 0.0, 0.0]})
	_check("to_transform: defaults (no rot -> identity, scale 1)", ts.origin.is_equal_approx(Vector3(-5.0, 0.0, 0.0)))
