//! Ground: the grass plain under and around the road. Uses the pack's
//! grass texture when available, otherwise a flat procedural green.

use crate::world::{WorldCtx, WorldFeature};
use crate::prelude::*;
use crate::world::slab;

pub struct GroundFeature;

impl WorldFeature for GroundFeature {
    fn id(&self) -> &'static str {
        "ground"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let tex = ctx
            .pack
            .and_then(|p| p.map.grass_texture.clone())
            .and_then(|name| {
                let h = ctx.pack_texture(&name)?;
                Some(h)
            });
        let ground_mat = match tex {
            Some(h) => ctx.add_material(StandardMaterial {
                base_color_texture: Some(h),
                base_color: Color::WHITE,
                perceptual_roughness: 0.95,
                ..default()
            }),
            None => ctx.add_material(StandardMaterial {
                base_color: Color::srgb(0.3, 0.45, 0.22),
                perceptual_roughness: 0.95,
                ..default()
            }),
        };

        let ground_mesh = slab(ctx.meshes, 3200.0, 3200.0);
        ctx.assets.mesh_handles.push(ground_mesh.clone());
        ctx.commands.spawn((
            WorldMarker,
            PbrBundle {
                mesh: ground_mesh,
                material: ground_mat,
                transform: Transform::from_xyz(0.0, -0.08, ctx.config.world_len() / 2.0),
                ..default()
            },
        ));
    }
}
