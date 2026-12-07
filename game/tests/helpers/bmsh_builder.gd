extends RefCounted
## BMSH byte builder — the fixture half of core Bmsh: packs positions
## (+ optional normals/uvs via the flags bits) and triangle indices into
## the binary layout Bmsh.parse reads (see the format in bmsh.gd's header).
## Pure statics, no state.


## Builds a "BMSH" v1 buffer. `flags`: 1 = zeroed normals, 2 = zeroed uvs.
## `uvs` (optional, one Vector2 per vertex) overrides the zeroed default so
## tests can assert on real UV values through the parse.
static func build(flags: int, verts: Array, indices: Array, uvs: Array = []) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u32(0x48534D42)  # "BMSH"
	buf.put_u32(1)
	buf.put_u32(flags)
	buf.put_u32(verts.size())
	buf.put_u32(indices.size())
	for v in verts:
		buf.put_float(v.x)
		buf.put_float(v.y)
		buf.put_float(v.z)
	if flags & 1:
		for v in verts:
			buf.put_float(0.0)
			buf.put_float(1.0)
			buf.put_float(0.0)
	if flags & 2:
		for i in verts.size():
			if i < uvs.size():
				buf.put_float(float(uvs[i].x))
				buf.put_float(float(uvs[i].y))
			else:
				buf.put_float(0.0)
				buf.put_float(0.0)
	for i in indices:
		buf.put_u32(i)
	return buf.data_array
