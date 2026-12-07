class_name Bmsh
extends RefCounted
## BMSH binary codec + pack image decode — the binary half of the .bspk
## format (see BspkPack for the container, BspkValidate for the shapes).
## Pure statics, no state: everything here is a bytes -> value function,
## testable in isolation (tests/test_bmsh.gd).
##
## ## Binary mesh format ("BMSH" v1), little-endian:
##   magic u32 | version u32 | flags u32 (1=normals, 2=uvs)
##   vertex_count u32 | index_count u32          <- 20-byte header
##   positions f32*3*N [normals f32*3*N] [uvs f32*2*N] indices u32*N
##
## Coordinates: Unity is left-handed, the engine right-handed. The packer
## exports meshes with X negated and winding reversed for Bevy (CCW front
## faces), and Godot renders clockwise front faces — so parse() flips the
## winding once more. UVs follow the same two-source convention: the pack
## stores Unity's bottom-left origin with V up, the engine samples from
## the top-left with V down, so parse() flips V (v' = 1 - v) — the vertical
## half of the packer's X image pre-mirror. Pack world and engine world
## stay in exact 1:1 correspondence (the transform half of that convention
## is BspkPack.to_transform; never hand-mirror in gameplay code — always go
## through these two functions, see AGENTS.md §3).

const BMSH_MAGIC := 0x48534D42  # "BMSH" as little-endian u32


static func parse(bytes: PackedByteArray) -> ArrayMesh:
	if bytes.size() < 20:
		return null
	var buf := StreamPeerBuffer.new()
	buf.data_array = bytes
	if buf.get_u32() != BMSH_MAGIC or buf.get_u32() != 1:
		return null
	var flags := buf.get_u32()
	var vertex_count := buf.get_u32()
	var index_count := buf.get_u32()
	if vertex_count == 0 or index_count == 0 or index_count % 3 != 0:
		return null
	var expected := 20 + vertex_count * 12
	if flags & 1:
		expected += vertex_count * 12
	if flags & 2:
		expected += vertex_count * 8
	expected += index_count * 4
	if bytes.size() < expected:
		return null

	# NOTE: never call buf.get_float() more than once inside a single
	# constructor call's argument list — the GDScript compiler treats the
	# identical subexpressions as one and the stream reads desynchronize
	# (verified: Vector3(get, get, get) yields (f1, f1, f2)). Read into
	# locals first.
	var positions := PackedVector3Array()
	positions.resize(vertex_count)
	for i in vertex_count:
		var vx := buf.get_float()
		var vy := buf.get_float()
		var vz := buf.get_float()
		positions[i] = Vector3(vx, vy, vz)
	var normals := PackedVector3Array()
	if flags & 1:
		normals.resize(vertex_count)
		for i in vertex_count:
			var nx := buf.get_float()
			var ny := buf.get_float()
			var nz := buf.get_float()
			var n := Vector3(nx, ny, nz)
			var l := n.length()
			normals[i] = n / l if l > 1e-6 else Vector3.UP
	var uvs := PackedVector2Array()
	if flags & 2:
		uvs.resize(vertex_count)
		for i in vertex_count:
			var uu := buf.get_float()
			var uvv := buf.get_float()
			# Unity's UV origin is bottom-left (V up); the engine's
			# is top-left (V down) — flip V here, once, for every
			# consumer (bus, map, traffic). The X half of this
			# convention is the packer's image pre-mirror.
			uvs[i] = Vector2(uu, 1.0 - uvv)
	var indices := PackedInt32Array()
	indices.resize(index_count)
	for i in index_count:
		var idx := int(buf.get_u32())
		if idx < 0 or idx >= vertex_count:
			return null  # corrupt mesh (bad index) — fail, don't crash the frame
		indices[i] = idx

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = positions
	if flags & 1:
		arrays[Mesh.ARRAY_NORMAL] = normals
		if not uvs.is_empty():
			arrays[Mesh.ARRAY_TEX_UV] = uvs
		arrays[Mesh.ARRAY_INDEX] = _flip_winding(indices)
	else:
		# no normals: expand to per-face vertices and shade flat
		# (Bevy: duplicate_vertices + compute_flat_normals). UVs ride
		# along through the same expansion (b/c swapped exactly like
		# the positions — dropping them here once left every
		# normals-less part a single-texel smear).
		var flat_pos := PackedVector3Array()
		var flat_nrm := PackedVector3Array()
		var flat_idx := PackedInt32Array()
		var flat_uvs := PackedVector2Array()
		flat_pos.resize(index_count)
		flat_nrm.resize(index_count)
		flat_idx.resize(index_count)
		if flags & 2:
			flat_uvs.resize(index_count)
		for t in index_count / 3:
			var a := indices[t * 3]
			var b := indices[t * 3 + 1]
			var c := indices[t * 3 + 2]
			var pa := positions[a]
			var pb := positions[c]  # b/c swapped: flip the winding here too
			var pc := positions[b]
			var n := (pb - pa).cross(pc - pa).normalized()
			flat_pos[t * 3] = pa
			flat_pos[t * 3 + 1] = pb
			flat_pos[t * 3 + 2] = pc
			if flags & 2:
				flat_uvs[t * 3] = uvs[a]
				flat_uvs[t * 3 + 1] = uvs[c]
				flat_uvs[t * 3 + 2] = uvs[b]
			for k in 3:
				flat_nrm[t * 3 + k] = n
				flat_idx[t * 3 + k] = t * 3 + k
		arrays[Mesh.ARRAY_VERTEX] = flat_pos
		arrays[Mesh.ARRAY_NORMAL] = flat_nrm
		arrays[Mesh.ARRAY_INDEX] = flat_idx
		if flags & 2:
			arrays[Mesh.ARRAY_TEX_UV] = flat_uvs

	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	if mesh.get_surface_count() == 0:
		return null
	return mesh


static func _flip_winding(indices: PackedInt32Array) -> PackedInt32Array:
	var out := PackedInt32Array(indices)
	var i := 0
	while i + 2 < out.size():
		var tmp := out[i + 1]
		out[i + 1] = out[i + 2]
		out[i + 2] = tmp
		i += 3
	return out


## Bounding-box size (x, y, z) of a BMSH mesh — spots collider gizmo parts
## whose scaled size dwarfs the actual bus. Vector3.ZERO on any failure
## (callers treat zero as "unknown, keep the part").
static func size(bytes: PackedByteArray) -> Vector3:
	if bytes.size() < 20:
		return Vector3.ZERO
	if bytes.decode_u32(0) != BMSH_MAGIC:
		return Vector3.ZERO
	var nv := bytes.decode_u32(12)
	if nv == 0 or 20 + nv * 12 > bytes.size():
		return Vector3.ZERO
	var mn := Vector3(INF, INF, INF)
	var mx := Vector3(-INF, -INF, -INF)
	var o := 20
	for i in nv:
		# stateless reads at explicit offsets (StreamPeerBuffer.seek()
		# corrupts subsequent get_float() reads on 4.7.2 — do not use it)
		var fx := bytes.decode_float(o)
		var fy := bytes.decode_float(o + 4)
		var fz := bytes.decode_float(o + 8)
		var v := Vector3(fx, fy, fz)
		mn = mn.min(v)
		mx = mx.max(v)
		o += 12
	return mx - mn


## Decode a PNG or JPEG (the packer writes opaque map textures as JPEG and
## liveries as PNG).
static func decode_image(bytes: PackedByteArray) -> Image:
	if bytes.size() >= 4 and bytes[0] == 0x89 and bytes[1] == 0x50:
		var img := Image.new()
		if img.load_png_from_buffer(bytes) == OK:
			return img
	elif bytes.size() >= 2 and bytes[0] == 0xFF and bytes[1] == 0xD8:
		var img := Image.new()
		if img.load_jpg_from_buffer(bytes) == OK:
			return img
	return null
