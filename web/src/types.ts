// Shared pack + math types (the .bspk file format, mirrored from the Rust
// engine's pack.rs and the Python packer's bussid_pack.py).

export type V3 = [number, number, number]
export type V4 = [number, number, number, number]

/** One unzipped file from a .bspk (a zip). */
export interface PackFile {
  name: string
  data: Uint8Array<ArrayBufferLike>
}

/** Blob() rejects TS's ArrayBufferLike-typed views under strict generics. */
export const asBlob = (d: Uint8Array<ArrayBufferLike>): BlobPart => d as unknown as BlobPart

export interface PartTransform {
  pos: V3
  rot: V4 // quaternion (x, y, z, w)
  scale: V3
}

/** buses/<id>/parts.json entry. */
export interface PartDef {
  mesh: string // pack-relative, e.g. "buses/bus0/p0.bmsh"
  texture: string | null // pack-relative, e.g. "buses/bus0/t0.png"
  color: V3 | null // linear rgb 0..1
  transform: PartTransform
}

/** buses/<id>/bus.json. */
export interface BusDef {
  name: string
  dims: {
    length: number
    width: number
    height: number
    center: V3
  }
  wheels: { pos: V3; radius: number }[]
  max_speed_kmh: number
}

export interface MapHalte {
  name: string
  pos: V3
}

/** map section of manifest.json. */
export interface MapDef {
  name: string
  instances: number
  haltes: MapHalte[]
  spbu: { pos: V3 }[]
  solids: { pos: V3; radius: number }[]
  terrain: { pos: V3; size: V3 } | null
  traffic: { mesh: string | null; texture: string | null; color: V3 | null }[]
  spawn: { pos: V3; rot: V4 } | null
  heightmap: {
    file: string
    w: number
    h: number
    x0: number
    z0: number
    cell: number
    y_min: number
    y_scale: number
  } | null
}

/** manifest.json of a .bspk. */
export interface Manifest {
  format: number
  name: string
  source: string | null
  created: string | null
  packer: string | null
  unity_version: string | null
  buses: string[] // "buses/bus0" (packer ≥0.5) or "bus0" (older)
  map: MapDef | null
  audio?: Record<string, string>
  gameplay?: Record<string, number>
}

export const GameState = { Boot: 0, Menu: 1, Drive: 2, Reload: 3 } as const
export type GameState = (typeof GameState)[keyof typeof GameState]
