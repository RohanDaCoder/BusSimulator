//! Building the player bus from a loaded `.bspk` pack: mesh parts with
//! livery textures, pack-defined wheels (or estimated from body dims).

use super::{colored, spawn_wheel_set, BusCtx};
use crate::pack::{parse_bmsh, png_image, LoadedPack};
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
        Transform {
            translation: ctx.config.bus_start,
            rotation: Quat::from_rotation_y(PI),
            ..default()
        },
        Visibility::default(),
        InheritedVisibility::default(),
    ));
    let mut built_parts = 0usize;
    let mut skipped_parts = 0usize;
    root.with_children(|r| {
        for part in &bus.parts {
            let Some(mesh_handle) = loaded
                .file(&part.mesh)
                .and_then(|b| parse_bmsh(b))
                .map(|m| ctx.meshes.add(m))
            else {
                skipped_parts += 1;
                dlog!("[bus] skip part — bad mesh '{}'", part.mesh);
                continue;
            };
            ctx.assets.mesh_handles.push(mesh_handle.clone());

            let material = match &part.texture {
                Some(tex_name) => match loaded.file(tex_name).and_then(|b| png_image(b)) {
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

    // wheels: pack definition, or estimated from the body dims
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
            .map(|w| (Vec3::from(w.pos), w.radius, w.steered))
            .collect();
        spawn_wheel_set(&mut root, ctx.meshes, ctx.materials, ctx.assets, &wheels);
    }
    dlog!(
        "[bus] pack bus built: {} parts ok, {} skipped, in {} ms",
        built_parts,
        skipped_parts,
        t0.elapsed().as_millis()
    );
}
