//! Traffic: AI cars driving in both directions, recycled around the
//! player. Car count/colors are tunable here.

use crate::world::{WorldCtx, WorldFeature};
use crate::prelude::*;
use std::f32::consts::PI;

pub struct TrafficFeature;

/// How many AI cars to spawn.
const CARS: usize = 7;

impl WorldFeature for TrafficFeature {
    fn id(&self) -> &'static str {
        "traffic"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let car_body = ctx.meshes.add(Mesh::from(Cuboid::new(1.8, 1.1, 4.3)));
        ctx.assets.mesh_handles.push(car_body.clone());
        let car_glass = ctx.meshes.add(Mesh::from(Cuboid::new(1.7, 0.45, 2.0)));
        ctx.assets.mesh_handles.push(car_glass.clone());
        let glass_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.1, 0.12, 0.16),
            ..default()
        });
        let car_colors = [
            Color::srgb(0.75, 0.12, 0.1),
            Color::srgb(0.9, 0.75, 0.2),
            Color::srgb(0.2, 0.35, 0.8),
            Color::srgb(0.85, 0.85, 0.85),
            Color::srgb(0.15, 0.15, 0.16),
            Color::srgb(0.1, 0.5, 0.3),
        ];
        for i in 0..CARS {
            let dir = if i % 2 == 0 { 1.0 } else { -1.0 };
            let lane = if dir > 0.0 { [0, 1][i % 2] } else { [-1, -2][i % 2] };
            let color = ctx.add_material(StandardMaterial {
                base_color: car_colors[i % car_colors.len()],
                ..default()
            });
            let speed = 13.0 + (i as f32 * 3.7) % 8.0;
            let z = 60.0 + i as f32 * 260.0;
            ctx.commands
                .spawn((
                    WorldMarker,
                    TrafficCar { dir, speed },
                    Solid { radius: 1.6 },
                    PbrBundle {
                        mesh: car_body.clone(),
                        material: color.clone(),
                        transform: Transform::from_translation(Vec3::new(
                            ctx.config.lane_center(lane),
                            0.65,
                            z,
                        ))
                        .with_rotation(Quat::from_rotation_y(if dir > 0.0 { PI } else { 0.0 })),
                        ..default()
                    },
                ))
                .with_children(|c| {
                    c.spawn(PbrBundle {
                        mesh: car_glass.clone(),
                        material: glass_mat.clone(),
                        transform: Transform::from_xyz(0.0, 0.45, -0.2),
                        ..default()
                    });
                });
        }
        dlog!("[traffic] {} AI cars spawned", CARS);
    }
}
