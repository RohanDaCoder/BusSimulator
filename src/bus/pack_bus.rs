//! Building the player bus from a loaded `.bspk` pack: mesh parts with
//! livery textures, pack-defined wheels (or estimated from body dims).

use super::{colored, spawn_wheel_set, BusCtx};
use crate::pack::{decode_image, parse_bmsh, LoadedPack};
use crate::prelude::*;
use std::f32::consts::PI;

pub fn build(ctx: &mut BusCtx, loaded: &LoadedPack) {
    let t0 = bevy::utils::Instant::now();
    ctx.assets.bus_is_pack = true;
    let bus = loaded.bus.as_ref().expect("checked by caller");
    let def = &bus.def;
    dlog!(
        "[bus] pack bus '{}' — {} parts, dims {:?}, {} wheels",
        def.name,
        bus.parts.len(),
        (def.dims.length, def.dims.width, def.dims.height),
        def.wheels.len()
    );

    // spawn: the pack's own placement of a bus inside the map (mirrored like
    // every other scene transform), else the config fallback
    let (spawn_pos, spawn_rot) = match loaded.map.spawn.as_ref() {
        Some(s) => (
            Vec3::new(-s.pos[0], s.pos[1], s.pos[2]),
            Quat::from_xyzw(s.rot[0], -s.rot[1], -s.rot[2], s.rot[3]),
        ),
        None => (ctx.config.bus_start, Quat::from_rotation_y(PI)),
    };

    // SpatialBundle (not a bare Transform): Bevy 0.14 propagates world
    // transforms only through entities that carry BOTH Transform and
    // GlobalTransform — a root without GlobalTransform is never propagated
    // and every mesh under it renders at GlobalTransform::IDENTITY (the
    // world origin), i.e. the whole bus renders kilometers away.
    let mut root = ctx.commands.spawn((
        BusRoot,
        BusSpec {
            max_speed: def.max_speed_kmh.max(20.0) / 3.6,
            reverse_speed: 12.0 / 3.6,
            length: def.dims.length,
            width: def.dims.width,
            height: def.dims.height,
            center_offset: def.dims.center.into(),
        },
        SpatialBundle {
            transform: Transform {
                translation: spawn_pos,
                rotation: spawn_rot,
                ..default()
            },
            ..default()
        },
    ));
    let mut built_parts = 0usize;
    let mut skipped_parts = 0usize;
    let mut skipped_colliders = 0usize;
    root.with_children(|r| {
        for part in &bus.parts {
            let Some(bytes) = loaded.file(&part.mesh) else {
                skipped_parts += 1;
                dlog!("[bus] skip part — file missing '{}'", part.mesh);
                continue;
            };
            // collider gizmos ride along in parts.json as flat slabs scaled
            // to the collider size (e.g. 8 x 16.6 m on a 2.9 x 14.4 m bus) —
            // a part bigger than the bus itself is not bodywork
            if let Some(t) = part.transform.as_ref() {
                if let Some(sz) = crate::pack::bmsh_size(bytes) {
                    let sx = sz.x * t.scale[0].abs();
                    let sy = sz.y * t.scale[1].abs();
                    let sz = sz.z * t.scale[2].abs();
                    if sx > def.dims.width * 1.35
                        || sz > def.dims.length * 1.35
                        || sy > def.dims.height * 2.5
                    {
                        skipped_colliders += 1;
                        dlog!(
                            "[bus] skip collider part '{}' ({:.1} x {:.1} x {:.1} m)",
                            part.mesh,
                            sx,
                            sy,
                            sz
                        );
                        continue;
                    }
                }
            }
            let Some(mesh_handle) = parse_bmsh(bytes).map(|m| ctx.meshes.add(m)) else {
                skipped_parts += 1;
                dlog!("[bus] skip part — bad mesh '{}'", part.mesh);
                continue;
            };
            ctx.assets.mesh_handles.push(mesh_handle.clone());

            let material = match &part.texture {
                Some(tex_name) => match loaded.file(tex_name).and_then(|b| decode_image(b)) {
                    Some(image) => {
                        let ih = ctx.images.add(image);
                        ctx.assets.image_handles.push(ih.clone());
                        StandardMaterial {
                            base_color_texture: Some(ih),
                            base_color: Color::WHITE,
                            perceptual_roughness: 0.62,
                            ..default()
                        }
                    }
                    None => colored(part.color),
                },
                None => colored(part.color),
            };
            let mat_handle = ctx.materials.add(material);
            ctx.assets.material_handles.push(mat_handle.clone());

            r.spawn(PbrBundle {
                mesh: mesh_handle,
                material: mat_handle,
                transform: part
                    .transform
                    .as_ref()
                    .map(|t| t.to_transform())
                    .unwrap_or_default(),
                ..default()
            });
            built_parts += 1;
        }
    });

    // wheels: pack definition (positions mirrored like all scene data),
    // or estimated from the body dims
    if def.wheels.is_empty() {
        let wz = def.dims.length * 0.31;
        let wx = (def.dims.width * 0.5 - 0.15).max(0.8);
        let radius = (def.dims.height * 0.14).clamp(0.4, 0.62);
        spawn_wheel_set(
            &mut root,
            ctx.meshes,
            ctx.materials,
            ctx.assets,
            &[
                (Vec3::new(-wx, radius, wz), radius, true),
                (Vec3::new(wx, radius, wz), radius, true),
                (Vec3::new(-wx, radius, -wz), radius, false),
                (Vec3::new(wx, radius, -wz), radius, false),
            ],
        );
        dlog!("[bus] wheels estimated from body dims");
    } else {
        let wheels: Vec<(Vec3, f32, bool)> = def
            .wheels
            .iter()
            .map(|w| {
                (
                    // Unity->engine mirror: negate X
                    Vec3::new(-w.pos[0], w.pos[1], w.pos[2]),
                    w.radius,
                    w.steered,
                )
            })
            .collect();
        spawn_wheel_set(&mut root, ctx.meshes, ctx.materials, ctx.assets, &wheels);
    }
    dlog!(
        "[bus] pack bus built: {} parts ok, {} skipped, {} colliders, in {} ms",
        built_parts,
        skipped_parts,
        skipped_colliders,
        t0.elapsed().as_millis()
    );
}
