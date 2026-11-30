//! Distant mountains ringing the horizon.

use crate::world::{WorldCtx, WorldFeature};
use crate::prelude::*;
use crate::world::cone_mesh;

pub struct MountainsFeature;

impl WorldFeature for MountainsFeature {
    fn id(&self) -> &'static str {
        "mountains"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let mountain_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.33, 0.43, 0.37),
            perceptual_roughness: 1.0,
            ..default()
        });
        let mut mountain_meshes = Vec::new();
        for (r, h) in [(120.0, 90.0), (80.0, 55.0), (55.0, 34.0)] {
            let m = cone_mesh(ctx.meshes, r, h, 6);
            ctx.assets.mesh_handles.push(m.clone());
            mountain_meshes.push((m, h));
        }
        for i in 0..12 {
            let (m, h) = mountain_meshes[i % 3].clone();
            let x = (i as f32 - 5.0) * 420.0 + 300.0;
            let dist = 1100.0 + (i as f32 % 3.0) * 240.0;
            ctx.commands.spawn((
                WorldMarker,
                PbrBundle {
                    mesh: m,
                    material: mountain_mat.clone(),
                    transform: Transform::from_xyz(x, h / 2.0 - 6.0, dist),
                    ..default()
                },
            ));
        }
    }
}
