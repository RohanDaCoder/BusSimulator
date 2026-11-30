//! Trees: pack BMSH trees with textures when available, otherwise
//! procedural pine silhouettes (trunk + stacked cones).

use crate::world::{WorldCtx, WorldFeature};
use crate::prelude::*;
use crate::world::cone_mesh;

pub struct TreesFeature;

impl WorldFeature for TreesFeature {
    fn id(&self) -> &'static str {
        "trees"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let world_len = ctx.config.world_len();
        let pack_trees = ctx.pack.map(|p| p.map.trees.clone()).unwrap_or_default();

        if !pack_trees.is_empty() {
            let mut species = 0;
            let mut placed = 0;
            for (ti, tree) in pack_trees.iter().enumerate() {
                let Some(mh) = ctx.pack_mesh(&tree.mesh) else {
                    dlog!("[trees] bad mesh '{}' — skipped", tree.mesh);
                    continue;
                };
                species += 1;
                let mat = tree
                    .texture
                    .as_deref()
                    .and_then(|name| ctx.pack_texture(name))
                    .map(|ih| {
                        ctx.add_material(StandardMaterial {
                            base_color_texture: Some(ih),
                            perceptual_roughness: 0.9,
                            ..default()
                        })
                    })
                    .unwrap_or_else(|| {
                        ctx.add_material(StandardMaterial {
                            base_color: Color::srgb(0.2, 0.5, 0.2),
                            ..default()
                        })
                    });
                let scale = (tree.height / 8.0).clamp(0.3, 4.0);
                let mut z = 40.0_f32 + ti as f32 * 11.0;
                while z < world_len {
                    let side = if ((z / 17.0) as i32) % 2 == 0 { 1.0 } else { -1.0 };
                    let x = side * (10.0 + ctx.rng.next_f32() * 26.0);
                    ctx.commands.spawn((
                        WorldMarker,
                        Solid { radius: 0.9 * scale },
                        PbrBundle {
                            mesh: mh.clone(),
                            material: mat.clone(),
                            transform: Transform::from_translation(Vec3::new(x, 0.0, z))
                                .with_scale(Vec3::splat(scale)),
                            ..default()
                        },
                    ));
                    placed += 1;
                    z += 13.0 + ctx.rng.next_f32() * 22.0;
                }
            }
            dlog!("[trees] {} pack species, {} placed", species, placed);
        } else {
            let trunk = ctx
                .meshes
                .add(Mesh::from(Cylinder::new(0.22, 2.6)));
            ctx.assets.mesh_handles.push(trunk.clone());
            let cone = cone_mesh(ctx.meshes, 1.9, 4.2, 7);
            ctx.assets.mesh_handles.push(cone.clone());
            let cone2 = cone_mesh(ctx.meshes, 1.4, 3.2, 7);
            ctx.assets.mesh_handles.push(cone2.clone());
            let trunk_mat = ctx.add_material(StandardMaterial {
                base_color: Color::srgb(0.35, 0.25, 0.15),
                ..default()
            });
            let leaf_mat = ctx.add_material(StandardMaterial {
                base_color: Color::srgb(0.13, 0.38, 0.14),
                ..default()
            });
            let mut placed = 0;
            let mut z = 30.0_f32;
            while z < world_len {
                let side = if ((z / 19.0) as i32) % 2 == 0 { 1.0 } else { -1.0 };
                let x = side * (11.0 + ctx.rng.next_f32() * 24.0);
                let s = 0.75 + ctx.rng.next_f32() * 0.8;
                ctx.commands
                    .spawn((
                        WorldMarker,
                        Solid { radius: 0.8 * s },
                        PbrBundle {
                            mesh: trunk.clone(),
                            material: trunk_mat.clone(),
                            transform: Transform::from_translation(Vec3::new(x, 1.3 * s, z))
                                .with_scale(Vec3::splat(s)),
                            ..default()
                        },
                    ))
                    .with_children(|t| {
                        t.spawn(PbrBundle {
                            mesh: cone.clone(),
                            material: leaf_mat.clone(),
                            transform: Transform::from_xyz(0.0, 3.5 * s, 0.0),
                            ..default()
                        });
                        t.spawn(PbrBundle {
                            mesh: cone2.clone(),
                            material: leaf_mat.clone(),
                            transform: Transform::from_xyz(0.0, 6.0 * s, 0.0),
                            ..default()
                        });
                    });
                placed += 1;
                z += 9.0 + ctx.rng.next_f32() * 20.0;
            }
            dlog!("[trees] {} procedural trees placed", placed);
        }
    }
}
