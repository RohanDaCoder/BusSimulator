//! .bspk asset-pack loading: structs, binary mesh format, VFS and JS bridge.
//!
//! Pack layout (zip, created by tools/bussid_pack.py ≥ 0.4, format 2):
//!   manifest.json              format/name/buses/map/audio/gameplay pointers
//!   buses/<id>/bus.json        name, dims, wheels, max speed
//!   buses/<id>/parts.json      visual parts: mesh + texture/color + transform
//!   buses/<id>/p*.bmsh         binary mesh (see parse_bmsh)
//!   buses/<id>/t*.png          RGBA textures
//!   map/m*.bmsh, map/t*.png    every unique mesh + texture in the map scene
//!   map/terrain.bmsh           terrain heightmap mesh (when extractable)
//!   map/map section of the    instances with their REAL world transforms,
//!   manifest                    halte/SPBU positions, sky/ambient, spawn
//!   audio/horn.wav, audio/engine.wav
//!   gameplay.json              fare / costs / economy values
//!
//! The engine is content-free (reVC model): without a pack there is no bus,
//! no map and no gameplay. Everything above comes from the player's own
//! XAPK through the pack.
//!
//! Coordinate system: Unity is left-handed, the engine is right-handed.
//! Meshes are exported with X negated (and winding reversed) by the packer,
//! so [`SerTransform::to_transform`] mirrors positions on X and conjugates
//! rotations the matching way — the pack's world and the engine's world stay
//! in exact 1:1 correspondence.

use crate::dlog;
use bevy::prelude::*;
use bevy::render::mesh::{Indices, PrimitiveTopology};
use bevy::render::texture::{CompressedImageFormats, Image, ImageType};
use serde::Deserialize;
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicU32};
use std::sync::Mutex;

/// Files pushed from JS before `main()` runs or during the menu.
pub static PACK_FILES: Mutex<Option<Vec<(String, Vec<u8>)>>> = Mutex::new(None);
/// Set when JS pushes new files and wants them applied (menu-time upload).
pub static RELOAD_REQUESTED: AtomicBool = AtomicBool::new(false);
pub static KMH: AtomicU32 = AtomicU32::new(0);
pub static STATE_ID: AtomicU32 = AtomicU32::new(0);

/// Resource-wrapped loaded pack (Res<T> needs a Resource impl).
#[derive(Resource, Clone, Debug, Default)]
pub struct PackResource(pub Option<LoadedPack>);

#[derive(Deserialize, Clone, Debug)]
pub struct PackManifest {
    pub format: u32,
    pub name: String,
    #[serde(default)]
    pub created: Option<String>,
    #[serde(default)]
    pub packer: Option<String>,
    #[serde(default)]
    pub unity_version: Option<String>,
    #[serde(default)]
    pub buses: Vec<String>,
    #[serde(default)]
    pub map: Option<PackMap>,
    #[serde(default)]
    pub audio: Option<PackAudio>,
    /// path to gameplay.json inside the pack
    #[serde(default)]
    pub gameplay: Option<String>,
}

#[derive(Deserialize, Clone, Debug, Default)]
pub struct PackMap {
    #[serde(default)]
    pub name: Option<String>,
    /// v1 packs: decorative stop-name pool (superseded by `haltes`)
    #[serde(default)]
    pub stop_names: Vec<String>,
    #[serde(default)]
    pub sky_color: Option<[f32; 3]>,
    #[serde(default)]
    pub ambient_color: Option<[f32; 3]>,
    #[serde(default)]
    pub road_texture: Option<String>,
    #[serde(default)]
    pub grass_texture: Option<String>,
    #[serde(default)]
    pub trees: Vec<TreeDef>,
    /// the real scene: every visible GameObject with its world transform
    #[serde(default)]
    pub instances: Vec<SceneInstance>,
    /// real halte (bus stop) positions from the game's map
    #[serde(default)]
    pub haltes: Vec<HalteDef>,
    /// real SPBU (fuel station) positions from the game's map
    #[serde(default)]
    pub spbu: Vec<SpbuDef>,
    /// collision circles from the game's own collider components
    #[serde(default)]
    pub solids: Vec<SolidDef>,
    /// regular ground-height grid sampled from the map's meshes
    #[serde(default)]
    pub heightmap: Option<HeightmapDef>,
    #[serde(default)]
    pub terrain: Option<TerrainDef>,
    /// AI traffic vehicle models from the game
    #[serde(default)]
    pub traffic: Vec<TrafficDef>,
    /// the player bus' placement inside the game map
    #[serde(default)]
    pub spawn: Option<SerTransform>,
}

#[derive(Deserialize, Clone, Debug)]
pub struct TreeDef {
    pub mesh: String,
    #[serde(default)]
    pub texture: Option<String>,
    pub height: f32,
}

#[derive(Deserialize, Clone, Debug)]
pub struct PackAudio {
    #[serde(default)]
    pub horn: Option<String>,
    #[serde(default)]
    pub engine: Option<String>,
}

#[derive(Deserialize, Clone, Debug)]
pub struct BusDef {
    pub name: String,
    pub dims: PackDims,
    #[serde(default)]
    pub wheels: Vec<WheelDef>,
    #[serde(default = "default_max_speed")]
    pub max_speed_kmh: f32,
}

#[derive(Deserialize, Clone, Debug)]
pub struct PackDims {
    pub length: f32,
    pub width: f32,
    pub height: f32,
    pub center: [f32; 3],
}

#[derive(Deserialize, Clone, Debug)]
pub struct WheelDef {
    pub pos: [f32; 3],
    pub radius: f32,
    #[serde(default)]
    pub steered: bool,
    #[serde(default)]
    pub driven: bool,
}

#[derive(Deserialize, Clone, Debug)]
pub struct PartDef {
    pub mesh: String,
    #[serde(default)]
    pub texture: Option<String>,
    #[serde(default)]
    pub color: Option<[f32; 4]>,
    #[serde(default)]
    pub transform: Option<SerTransform>,
}

/// One placed scene object (building, road piece, tree, pole …) with its
/// real world transform from the game's map.
#[derive(Deserialize, Clone, Debug)]
pub struct SceneInstance {
    pub mesh: String,
    #[serde(default)]
    pub texture: Option<String>,
    #[serde(default)]
    pub color: Option<[f32; 4]>,
    #[serde(default)]
    pub name: Option<String>,
    pub transform: SerTransform,
    #[serde(default)]
    pub solid: bool,
    #[serde(default)]
    pub radius: f32,
}

#[derive(Deserialize, Clone, Debug)]
pub struct HalteDef {
    #[serde(default = "default_halte_name")]
    pub name: String,
    pub pos: [f32; 3],
}

#[derive(Deserialize, Clone, Debug)]
pub struct SpbuDef {
    #[serde(default = "default_spbu_name")]
    pub name: String,
    pub pos: [f32; 3],
}

/// One collision circle from the game's own collider components.
#[derive(Deserialize, Clone, Debug)]
pub struct SolidDef {
    pub pos: [f32; 3],
    pub radius: f32,
}

/// Ground-height grid in Unity coords (the engine mirrors X on sampling).
/// Cell (i, j) covers Unity X/Z = x0 + (i+0.5)*cell / z0 + (j+0.5)*cell and
/// its height is y_min + u16_value * y_scale.
#[derive(Deserialize, Clone, Debug)]
pub struct HeightmapDef {
    pub file: String,
    pub w: u32,
    pub h: u32,
    pub x0: f32,
    pub z0: f32,
    pub cell: f32,
    pub y_min: f32,
    pub y_scale: f32,
}

#[derive(Deserialize, Clone, Debug)]
pub struct TerrainDef {
    #[serde(default)]
    pub mesh: Option<String>,
    #[serde(default)]
    pub texture: Option<String>,
    /// Unity terrain size (x, height, z)
    #[serde(default)]
    pub size: Option<[f32; 3]>,
    #[serde(default)]
    pub pos: Option<[f32; 3]>,
}

#[derive(Deserialize, Clone, Debug)]
pub struct TrafficDef {
    pub mesh: String,
    #[serde(default)]
    pub texture: Option<String>,
    #[serde(default)]
    pub color: Option<[f32; 4]>,
}

/// Gameplay/economy values the pack may set (gameplay.json).
#[derive(Deserialize, Clone, Debug)]
pub struct PackGameplay {
    #[serde(default = "default_fare")]
    pub fare: i64,
    #[serde(default = "default_crash_cost")]
    pub crash_cost: i64,
    #[serde(default = "default_start_money")]
    pub start_money: i64,
    #[serde(default = "default_board_batch")]
    pub board_batch: u32,
    #[serde(default)]
    pub spbu_refill_cost: Option<i64>,
}

fn default_fare() -> i64 {
    3_500
}
fn default_crash_cost() -> i64 {
    10_000
}
fn default_start_money() -> i64 {
    50_000
}
fn default_board_batch() -> u32 {
    6
}
fn default_halte_name() -> String {
    "Halte".into()
}
fn default_spbu_name() -> String {
    "SPBU".into()
}
fn default_max_speed() -> f32 {
    90.0
}

/// A Unity (left-handed) TRS. Converted to an engine transform by mirroring
/// on X (see the module doc for why this matches the exported meshes).
#[derive(Deserialize, Clone, Debug)]
pub struct SerTransform {
    #[serde(default)]
    pub pos: [f32; 3],
    /// quaternion, Unity order (x, y, z, w)
    #[serde(default)]
    pub rot: [f32; 4],
    #[serde(default = "one_scale")]
    pub scale: [f32; 3],
}

fn one_scale() -> [f32; 3] {
    [1.0, 1.0, 1.0]
}

impl SerTransform {
    /// Unity LH -> engine RH mirror (matches the packer's mesh export:
    /// vertices with X negated + reversed winding).
    pub fn to_transform(&self) -> Transform {
        Transform {
            translation: Vec3::new(-self.pos[0], self.pos[1], self.pos[2]),
            rotation: Quat::from_xyzw(self.rot[0], -self.rot[1], -self.rot[2], self.rot[3]),
            scale: Vec3::from(self.scale),
        }
    }
}

/// A parsed pack: files + manifest + per-bus defs, ready to build entities.
#[derive(Clone, Debug)]
pub struct LoadedPack {
    pub manifest: PackManifest,
    pub bus: Option<LoadedBus>,
    pub map: PackMap,
    pub gameplay: Option<PackGameplay>,
    /// decoded ground-height grid (map.heightmap + its file bytes)
    pub heightgrid: Option<HeightGrid>,
    pub files: HashMap<String, Vec<u8>>,
}

/// The decoded u16 ground-height grid.
#[derive(Clone, Debug)]
pub struct HeightGrid {
    pub def: HeightmapDef,
    pub data: Vec<u16>,
}

#[derive(Clone, Debug)]
pub struct LoadedBus {
    pub def: BusDef,
    pub parts: Vec<PartDef>,
}

impl LoadedPack {
    pub fn bus_name(&self) -> &str {
        self.bus.as_ref().map(|b| b.def.name.as_str()).unwrap_or("no bus")
    }

    pub fn file(&self, name: &str) -> Option<&Vec<u8>> {
        self.files.get(name)
    }

    /// A map exists when the pack carries scene instances or terrain.
    pub fn has_scene(&self) -> bool {
        !self.map.instances.is_empty() || self.map.terrain.is_some()
    }

    /// The pack can drive: a bus AND a scene.
    pub fn can_drive(&self) -> bool {
        self.bus.is_some() && self.has_scene()
    }

    pub fn halte(&self, index: usize) -> Option<&HalteDef> {
        self.map.haltes.get(index)
    }

    pub fn halte_name(&self, index: usize) -> String {
        self.halte(index)
            .map(|h| h.name.clone())
            .or_else(|| {
                self.map
                    .stop_names
                    .get(index % self.map.stop_names.len().max(1))
                    .cloned()
            })
            .unwrap_or_else(|| format!("Halte {}", index + 1))
    }

    pub fn map_name(&self) -> &str {
        self.map.name.as_deref().unwrap_or("unnamed map")
    }

    /// Ground height at an ENGINE position (X mirrored like all scene
    /// data), bilinear over the grid. None when the pack has no grid.
    pub fn ground_height(&self, x: f32, z: f32) -> Option<f32> {
        let hg = self.heightgrid.as_ref()?;
        let d = &hg.def;
        if d.w == 0 || d.h == 0 || d.cell <= 0.0 || d.y_scale <= 0.0 {
            return None;
        }
        let ux = -x; // engine X mirrors Unity X
        let fx = (ux - d.x0) / d.cell - 0.5; // cell centers sit at (i + 0.5)
        let fz = (z - d.z0) / d.cell - 0.5;
        let cx = fx.floor() as i64;
        let cz = fz.floor() as i64;
        let tx = fx - cx as f32;
        let tz = fz - cz as f32;
        let get = |ix: i64, iz: i64| -> f32 {
            let ix = ix.clamp(0, d.w as i64 - 1) as usize;
            let iz = iz.clamp(0, d.h as i64 - 1) as usize;
            hg.data[iz * d.w as usize + ix] as f32
        };
        let h00 = get(cx, cz);
        let h10 = get(cx + 1, cz);
        let h01 = get(cx, cz + 1);
        let h11 = get(cx + 1, cz + 1);
        let h = h00 * (1.0 - tx) * (1.0 - tz)
            + h10 * tx * (1.0 - tz)
            + h01 * (1.0 - tx) * tz
            + h11 * tx * tz;
        Some(d.y_min + h * d.y_scale)
    }
}

/// Parse the pushed files into a LoadedPack (invalid data → partial pack).
/// Every step is debug-logged so bad packs are easy to trace.
pub fn parse_pack() -> Option<LoadedPack> {
    let t0 = bevy::utils::Instant::now();
    let files = PACK_FILES.lock().ok()?.clone()?;
    dlog!("[pack] parsing {} pushed files", files.len());
    let files_map: HashMap<String, Vec<u8>> = files.into_iter().collect();
    let manifest: PackManifest =
        serde_json::from_slice(files_map.get("manifest.json")?.as_slice()).ok()?;
    dlog!(
        "[pack] manifest ok: '{}' (format {}, packer {:?}, unity {:?}, buses {:?})",
        manifest.name,
        manifest.format,
        manifest.packer,
        manifest.unity_version,
        manifest.buses
    );

    let map = manifest.map.clone().unwrap_or_default();
    let heightgrid = map.heightmap.as_ref().and_then(|hm| {
        let bytes = files_map.get(&hm.file)?;
        let n = hm.w as usize * hm.h as usize;
        if bytes.len() < n * 2 {
            dlog!("[pack] heightmap file truncated — no ground grid");
            return None;
        }
        let mut data = Vec::with_capacity(n);
        for i in 0..n {
            data.push(u16::from_le_bytes([bytes[i * 2], bytes[i * 2 + 1]]));
        }
        dlog!(
            "[pack] height grid {}x{} (cell {} m, y_min {}, y_scale {})",
            hm.w,
            hm.h,
            hm.cell,
            hm.y_min,
            hm.y_scale
        );
        Some(HeightGrid {
            def: hm.clone(),
            data,
        })
    });
    dlog!(
        "[pack] map '{}': {} instances, {} haltes, {} SPBU, {} solids, terrain {}, traffic {}, spawn {}, heightmap {}",
        map.name.as_deref().unwrap_or("-"),
        map.instances.len(),
        map.haltes.len(),
        map.spbu.len(),
        map.solids.len(),
        map.terrain.is_some(),
        map.traffic.len(),
        map.spawn.is_some(),
        map.heightmap.is_some()
    );

    // first bus directory wins (packer 0.5 writes the full "buses/bus0"
    // path, older packs the bare "bus0" id — accept both)
    let bus = manifest.buses.first().and_then(|id| {
        let dir = format!("buses/{}", id.trim_start_matches("buses/"));
        let bus_json = files_map.get(&format!("{dir}/bus.json"))?;
        let parts_json = files_map.get(&format!("{dir}/parts.json"))?;
        let def: BusDef = serde_json::from_slice(bus_json.as_slice()).ok()?;
        let parts: Vec<PartDef> = serde_json::from_slice(parts_json.as_slice()).ok()?;
        dlog!(
            "[pack] bus '{}/{}': {} parts, {} wheels, {}x{}x{} m, {} km/h",
            id,
            def.name,
            parts.len(),
            def.wheels.len(),
            def.dims.length,
            def.dims.width,
            def.dims.height,
            def.max_speed_kmh
        );
        Some(LoadedBus { def, parts })
    });
    if bus.is_none() {
        dlog!("[pack] no bus in pack — this engine ships no buses of its own");
    }

    let gameplay = manifest.gameplay.as_ref().and_then(|path| {
        files_map
            .get(path)
            .and_then(|b| serde_json::from_slice::<PackGameplay>(b.as_slice()).ok())
            .map(|g| {
                dlog!("[pack] gameplay: fare {}, crash {}, start {}", g.fare, g.crash_cost, g.start_money);
                g
            })
    });

    if let Some(a) = &manifest.audio {
        dlog!("[pack] audio: horn {:?}, engine {:?}", a.horn, a.engine);
    }

    let out = Some(LoadedPack {
        manifest,
        bus,
        map,
        gameplay,
        heightgrid,
        files: files_map,
    });
    dlog!("[pack] parsed in {} ms", t0.elapsed().as_millis());
    out
}

/// Binary mesh format ("BMSH" v1), little-endian:
///   magic u32 | version u32 | flags u32 (1=normals, 2=uvs)
///   vertex_count u32 | index_count u32          <- 20-byte header
///   positions f32*3*N [normals f32*3*N] [uvs f32*2*N] indices u32*N
pub fn parse_bmsh(bytes: &[u8]) -> Option<Mesh> {    let rd = |o: usize| -> Option<u32> {
        Some(u32::from_le_bytes(bytes[o..o + 4].try_into().ok()?))
    };
    if bytes.len() < 20 || rd(0)? != 0x48534D42 {
        return None;
    }
    let version = rd(4)?;
    if version != 1 {
        return None;
    }
    let flags = rd(8)?;
    let vertex_count = rd(12)? as usize;
    let index_count = rd(16)? as usize;

    // validate the payload size up front — a truncated file must never panic
    let pos_len = vertex_count.checked_mul(3)?;
    let mut expected = 20usize + pos_len.checked_mul(4)?;
    if flags & 1 != 0 {
        expected += pos_len.checked_mul(4)?;
    }
    if flags & 2 != 0 {
        expected += vertex_count.checked_mul(2)?.checked_mul(4)?;
    }
    expected += index_count.checked_mul(4)?;
    if bytes.len() < expected || vertex_count == 0 || index_count % 3 != 0 {
        return None;
    }

    let mut mesh = Mesh::new(
        PrimitiveTopology::TriangleList,
        bevy::render::render_asset::RenderAssetUsages::default(),
    );
    let mut o = 20usize;
    let take_f32 = |n: usize, off: &mut usize| -> Vec<f32> {
        let end = *off + n * 4;
        let mut v = Vec::with_capacity(n);
        let mut i = *off;
        while i < end {
            v.push(f32::from_le_bytes(bytes[i..i + 4].try_into().unwrap()));
            i += 4;
        }
        *off = end;
        v
    };

    let pos = take_f32(vertex_count * 3, &mut o);
    let mut positions = Vec::with_capacity(vertex_count);
    for c in pos.chunks_exact(3) {
        positions.push([c[0], c[1], c[2]]);
    }
    mesh.insert_attribute(Mesh::ATTRIBUTE_POSITION, positions);

    if flags & 1 != 0 {
        let nrm = take_f32(vertex_count * 3, &mut o);
        let mut normals = Vec::with_capacity(vertex_count);
        for c in nrm.chunks_exact(3) {
            let l = (c[0] * c[0] + c[1] * c[1] + c[2] * c[2]).sqrt();
            if l > 1e-6 {
                normals.push([c[0] / l, c[1] / l, c[2] / l]);
            } else {
                normals.push([0.0, 1.0, 0.0]);
            }
        }
        mesh.insert_attribute(Mesh::ATTRIBUTE_NORMAL, normals);
    } else {
        mesh.duplicate_vertices();
        mesh.compute_flat_normals();
    }

    if flags & 2 != 0 {
        let uv = take_f32(vertex_count * 2, &mut o);
        let mut uvs = Vec::with_capacity(vertex_count);
        for c in uv.chunks_exact(2) {
            uvs.push([c[0], c[1]]);
        }
        mesh.insert_attribute(Mesh::ATTRIBUTE_UV_0, uvs);
    }

    let mut indices = Vec::with_capacity(index_count);
    let mut i = o;
    for _ in 0..index_count {
        indices.push(u32::from_le_bytes(bytes[i..i + 4].try_into().unwrap()));
        i += 4;
    }
    mesh.insert_indices(Indices::U32(indices));
    Some(mesh)
}

/// Bounding-box size (x, y, z) of a BMSH mesh — used to spot collider gizmo
/// parts whose scaled size dwarfs the actual bus.
pub fn bmsh_size(bytes: &[u8]) -> Option<Vec3> {
    if bytes.len() < 20 || u32::from_le_bytes(bytes[0..4].try_into().ok()?) != 0x48534D42 {
        return None;
    }
    let nv = u32::from_le_bytes(bytes[12..16].try_into().ok()?) as usize;
    if nv == 0 || 20 + nv * 12 > bytes.len() {
        return None;
    }
    let mut min = Vec3::splat(f32::MAX);
    let mut max = Vec3::splat(f32::MIN);
    for i in 0..nv {
        let o = 20 + i * 12;
        let v = Vec3::new(
            f32::from_le_bytes(bytes[o..o + 4].try_into().ok()?),
            f32::from_le_bytes(bytes[o + 4..o + 8].try_into().ok()?),
            f32::from_le_bytes(bytes[o + 8..o + 12].try_into().ok()?),
        );
        min = min.min(v);
        max = max.max(v);
    }
    Some(max - min)
}

/// Decode a PNG or JPEG into a bevy Image (the packer writes opaque map
/// textures as JPEG — 3-5x smaller over the wire — and liveries as PNG).
pub fn decode_image(bytes: &[u8]) -> Option<Image> {
    let mime = if bytes.starts_with(&[0x89, b'P', b'N', b'G']) {
        ImageType::MimeType("image/png")
    } else if bytes.starts_with(&[0xFF, 0xD8]) {
        ImageType::MimeType("image/jpeg")
    } else {
        return None;
    };
    Image::from_buffer(
        bytes,
        mime,
        CompressedImageFormats::NONE,
        true,
        bevy::render::texture::ImageSampler::default(),
        bevy::render::render_asset::RenderAssetUsages::default(),
    )
    .ok()
}
