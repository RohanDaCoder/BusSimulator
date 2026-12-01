// BMSH v1 binary mesh parser (see tools/bussid_pack.py mesh_to_bmsh):
//   header:  magic u32 0x48534D42 ("BMSH"), version u32, flags u32,
//            vertex count u32, index count u32 — all little-endian
//   flags:   1 = has normals, 2 = has uvs
//   body:    positions f32×3×n, then normals f32×3×n (flags&1),
//            uvs f32×2×n (flags&2), indices u32×m
// Geometry is already in the engine's right-handed space (the packer
// negated X and reversed winding for Unity→Bevy) — Babylon renders it as-is
// with scene.useRightHandedSystem = true.
export interface Bmsh {
  positions: Float32Array
  normals: Float32Array | null
  uvs: Float32Array | null
  indices: Uint32Array
}

export function parseBmsh(data: Uint8Array): Bmsh | null {
  const dv = new DataView(data.buffer, data.byteOffset, data.byteLength)
  if (data.byteLength < 20) return null
  if (dv.getUint32(0, true) !== 0x48534d42) return null // "BMSH"
  const version = dv.getUint32(4, true)
  if (version !== 1) return null
  const flags = dv.getUint32(8, true)
  const n = dv.getUint32(12, true)
  const m = dv.getUint32(16, true)

  let off = 20
  const f32s = (count: number): Float32Array | null => {
    if (!count) return null
    const out = new Float32Array(count)
    for (let i = 0; i < count; i++, off += 4) out[i] = dv.getFloat32(off, true)
    return out
  }

  const positions = f32s(n * 3)
  const normals = flags & 1 ? f32s(n * 3) : null
  const uvs = flags & 2 ? f32s(n * 2) : null
  const indices = new Uint32Array(m)
  for (let i = 0; i < m; i++, off += 4) indices[i] = dv.getUint32(off, true)
  if (off !== data.byteLength || !positions) return null // truncated
  return { positions, normals, uvs, indices }
}
