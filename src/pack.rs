//! .bspk asset-pack loading: structs, binary mesh format, VFS and JS bridge.
//!
//! Pack layout (zip, created by tools/bussid_pack.py):
//!   manifest.json              format/name/buses/map/audio pointers
//!   buses/<id>/bus.json        name, dims, wheels, max speed
//!   buses/<id>/parts.json      visual parts: mesh + texture/color + transform
//!   buses/<id>/p*.bmsh         binary mesh (see parse_bmsh)
//!   buses/<id>/t*.png          RGBA textures
//!   map/map.json               map name, stop names, sky color, textures, trees
//!   map/road.png, map/grass.png, map/tree*.bmsh/.png
//!   audio/horn.wav, audio/engine.wav      (played by the JS audio layer)
//!
//! No copyrighted data ships with the game: everything visual is either
//! procedurally generated or comes from the player's own uploaded pack.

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
    pub buses: Vec<String>,
    #[serde(default)]
    pub map: Option<PackMap>,
    #[serde(default)]
    pub audio: Option<PackAudio>,
}

#[derive(Deserialize, Clone, Debug)]
pub struct PackMap {
    #[serde(default = "default_map_name")]
    pub name: String,
    #[serde(default)]
    pub stop_names: Vec<String>,
    #[serde(default)]
    pub sky_color: Option<[f32; 3]>,
    #[serde(default)]
    pub road_texture: Option<String>,
    #[serde(default)]
    pub grass_texture: Option<String>,
    #[serde(default)]
    pub trees: Vec<TreeDef>,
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
fn default_map_name() -> String {
    "Indonesian Roads".into()
}
fn default_max_speed() -> f32 {
    90.0
}

impl SerTransform {
    pub fn to_transform(&self) -> Transform {
        Transform {
            translation: self.pos.into(),
            rotation: Quat::from_xyzw(
                self.rot[0],
                self.rot[1],
                self.rot[2],
                self.rot[3],
            ),
            scale: self.scale.into(),
        }
    }
}

/// A parsed pack: files + manifest + per-bus defs, ready to build entities.
#[derive(Clone, Debug)]
pub struct LoadedPack {
    pub manifest: PackManifest,
    pub bus: Option<LoadedBus>,
    pub map: PackMap,
    pub files: HashMap<String, Vec<u8>>,
}

#[derive(Clone, Debug)]
pub struct LoadedBus {
    pub def: BusDef,
    pub parts: Vec<PartDef>,
}

impl LoadedPack {
    pub fn bus_name(&self) -> &str {
        self.bus.as_ref().map(|b| b.def.name.as_str()).unwrap_or("PROVINCIAL BUS")
    }

    pub fn file(&self, name: &str) -> Option<&Vec<u8>> {
        self.files.get(name)
    }

    pub fn stop_name(&self, index: usize) -> String {
        let names = &self.map.stop_names;
        if names.is_empty() {
            format!("Halte {}", index + 1)
        } else {
            names[index % names.len()].clone()
        }
    }
}

/// Parse the pushed files into a LoadedPack (invalid data → None-ish
/// partial). Every step is debug-logged so bad packs are easy to trace.
pub fn parse_pack() -> Option<LoadedPack> {
    let t0 = bevy::utils::Instant::now();
    let files = PACK_FILES.lock().ok()?.clone()?;
    dlog!("[pack] parsing {} pushed files", files.len());
    let files_map: HashMap<String, Vec<u8>> = files.into_iter().collect();
    let manifest: PackManifest = serde_json::from_slice(
        files_map.get("manifest.json")?.as_slice(),
    )
    .ok()?;
    dlog!(
        "[pack] manifest ok: '{}' (format {}, buses {:?}, created {:?})",
        manifest.name,
        manifest.format,
        manifest.buses,
        manifest.created
    );

    let map = manifest.map.clone().unwrap_or(PackMap {
        name: default_map_name(),
        stop_names: Vec::new(),
        sky_color: None,
        road_texture: None,
        grass_texture: None,
        trees: Vec::new(),
    });

    // first bus directory wins
    let bus = manifest.buses.first().and_then(|id| {
        let bus_json = files_map.get(&format!("buses/{id}/bus.json"))?;
        let parts_json = files_map.get(&format!("buses/{id}/parts.json"))?;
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
        dlog!("[pack] no bus in pack — the catalog default will be built");
    }
    dlog!(
        "[pack] map '{}': {} stop names, {} tree defs, road_tex {:?}, grass_tex {:?}, sky {:?}",
        map.name,
        map.stop_names.len(),
        map.trees.len(),
        map.road_texture,
        map.grass_texture,
        map.sky_color
    );
    if let Some(a) = &manifest.audio {
        dlog!(
            "[pack] audio: horn {:?}, engine {:?}",
            a.horn,
            a.engine
        );
    }

    let out = Some(LoadedPack {
        manifest,
        bus,
        map,
        files: files_map,
    });
    dlog!("[pack] parsed in {} ms", t0.elapsed().as_millis());
    out
}

/// Binary mesh format ("BMSH" v1), little-endian:
///   magic u32 | version u32 | flags u32 (1=normals, 2=uvs)
///   vertex_count u32 | index_count u32          <- 20-byte header
///   positions f32*3*N [normals f32*3*N] [uvs f32*2*N] indices u32*N
pub fn parse_bmsh(bytes: &[u8]) -> Option<Mesh> {
    let rd = |o: usize| -> Option<u32> {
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

/// Decode a PNG into a bevy Image.
pub fn png_image(bytes: &[u8]) -> Option<Image> {
    Image::from_buffer(
        bytes,
        ImageType::MimeType("image/png"),
        CompressedImageFormats::NONE,
        true,
        bevy::render::texture::ImageSampler::default(),
        bevy::render::render_asset::RenderAssetUsages::default(),
    )
    .ok()
}
