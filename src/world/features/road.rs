//! Road: the asphalt strip down the whole world length, double yellow
//! center line and dashed lane markings. Pack road texture optional.

use crate::world::{WorldCtx, WorldFeature};
use crate::prelude::*;
use crate::world::slab;

pub struct RoadFeature {
    /// Spawn painted lane markings (yellow center + white dashes).
    pub markings: bool,
}

impl WorldFeature for RoadFeature {
    fn id(&self) -> &'static str {
        "road"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let tex = ctx
            .pack
            .and_then(|p| p.map.road_texture.clone())
            .and_then(|name| ctx.pack_texture(&name));
        let road_mat = match tex {
            Some(h) => ctx.add_material(StandardMaterial {
                base_color_texture: Some(h),
                base_color: Color::WHITE,
                perceptual_roughness: 0.92,
                ..default()
            }),
            None => ctx.add_material(StandardMaterial {
                base_color: Color::srgb(0.17, 0.17, 0.19),
                perceptual_roughness: 0.92,
                ..default()
            }),
        };
        let line_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.85, 0.85, 0.8),
            ..default()
        });
        let yellow_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.85, 0.65, 0.1),
            ..default()
        });

        // asphalt slab per 10 m segment (proven thin Cuboid primitive)
        let seg = 10.0_f32;
        let width = (ctx.config.road_half + ctx.config.shoulder) * 2.0;
        let mut segments = 0;
        let mut z = 0.0;
        while z < ctx.config.world_len() {
            let road_mesh = slab(ctx.meshes, width, seg);
            ctx.assets.mesh_handles.push(road_mesh.clone());
            ctx.commands.spawn((
                WorldMarker,
                PbrBundle {
                    mesh: road_mesh,
                    material: road_mat.clone(),
                    transform: Transform::from_xyz(0.0, 0.0, z + seg / 2.0),
                    ..default()
                },
            ));
            segments += 1;
            z += seg;
        }

        // double yellow center line + white lane dashes
        if self.markings {
            let tile = ctx.config.tile_len;
            let mut i = 0;
            let mut z0 = 0.0;
            while z0 < ctx.config.world_len() {
                // yellow center line per tile
                for cx in [-0.17, 0.17] {
                    let c = ctx
                        .meshes
                        .add(Mesh::from(Cuboid::new(0.14, 0.02, tile)));
                    ctx.assets.mesh_handles.push(c.clone());
                    ctx.commands.spawn((
                        WorldMarker,
                        PbrBundle {
                            mesh: c,
                            material: yellow_mat.clone(),
                            transform: Transform::from_xyz(cx, 0.015, z0 + tile / 2.0),
                            ..default()
                        },
                    ));
                }
                // white lane dashes
                for lane_x in [3.0, -3.0] {
                    for d in 0..4 {
                        let dash = ctx
                            .meshes
                            .add(Mesh::from(Cuboid::new(0.12, 0.02, 3.0)));
                        ctx.assets.mesh_handles.push(dash.clone());
                        ctx.commands.spawn((
                            WorldMarker,
                            PbrBundle {
                                mesh: dash,
                                material: line_mat.clone(),
                                transform: Transform::from_xyz(
                                    lane_x,
                                    0.015,
                                    z0 + 6.0 + d as f32 * 28.0,
                                ),
                                ..default()
                            },
                        ));
                    }
                }
                i += 1;
                z0 += tile;
            }
            dlog!("[road] markings painted over {} tiles", i);
        }
        dlog!("[road] {} asphalt segments ({:.1} m wide)", segments, width);
    }
}
