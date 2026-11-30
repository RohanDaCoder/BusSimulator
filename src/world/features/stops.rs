//! Halte stops: shelters, benches, signs and waiting passengers every
//! `stop_spacing` meters. Stop names come from the pack when present.

use crate::world::{WorldCtx, WorldFeature};
use crate::prelude::*;

pub struct StopsFeature;

impl WorldFeature for StopsFeature {
    fn id(&self) -> &'static str {
        "stops"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let shelter_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.9, 0.9, 0.88),
            ..default()
        });
        let blue_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.1, 0.3, 0.75),
            ..default()
        });
        let person_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.75, 0.2, 0.2),
            ..default()
        });

        for s in 0..ctx.config.stop_count {
            let z = ctx.config.stop_z(s);
            spawn_stop(
                ctx.commands,
                ctx.meshes,
                ctx.assets,
                shelter_mat.clone(),
                blue_mat.clone(),
                person_mat.clone(),
                s,
                z,
                ctx.config.stop_x,
            );
        }
        dlog!("[stops] {} halte built", ctx.config.stop_count);
    }
}

#[allow(clippy::too_many_arguments)]
fn spawn_stop(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    wa: &mut crate::assets::SceneAssets,
    shelter_mat: Handle<StandardMaterial>,
    blue_mat: Handle<StandardMaterial>,
    person_mat: Handle<StandardMaterial>,
    index: usize,
    z: f32,
    stop_x: f32,
) {
    let post = meshes.add(Mesh::from(Cuboid::new(0.12, 2.6, 0.12)));
    wa.mesh_handles.push(post.clone());
    let roof = meshes.add(Mesh::from(Cuboid::new(3.4, 0.12, 1.6)));
    wa.mesh_handles.push(roof.clone());
    let bench = meshes.add(Mesh::from(Cuboid::new(2.4, 0.1, 0.5)));
    wa.mesh_handles.push(bench.clone());
    let sign = meshes.add(Mesh::from(Cuboid::new(0.7, 0.9, 0.06)));
    wa.mesh_handles.push(sign.clone());
    let post_small = meshes.add(Mesh::from(Cuboid::new(0.08, 2.2, 0.08)));
    wa.mesh_handles.push(post_small.clone());
    let person = meshes.add(Mesh::from(Capsule3d::new(0.18, 0.6)));
    wa.mesh_handles.push(person.clone());

    commands
        .spawn((
            WorldMarker,
            StopZone { index },
            SpatialBundle::from_transform(Transform::from_translation(Vec3::new(stop_x, 0.0, z))),
        ))
        .with_children(|s| {
            s.spawn((
                Solid { radius: 1.6 },
                PbrBundle {
                    mesh: post.clone(),
                    material: shelter_mat.clone(),
                    transform: Transform::from_xyz(-1.5, 1.3, 0.0),
                    ..default()
                },
            ));
            s.spawn((
                Solid { radius: 1.6 },
                PbrBundle {
                    mesh: post.clone(),
                    material: shelter_mat.clone(),
                    transform: Transform::from_xyz(1.5, 1.3, 0.0),
                    ..default()
                },
            ));
            s.spawn(PbrBundle {
                mesh: roof.clone(),
                material: shelter_mat.clone(),
                transform: Transform::from_xyz(0.0, 2.65, 0.0),
                ..default()
            });
            s.spawn(PbrBundle {
                mesh: bench.clone(),
                material: shelter_mat.clone(),
                transform: Transform::from_xyz(0.0, 0.55, -0.35),
                ..default()
            });
            s.spawn((
                Solid { radius: 0.5 },
                PbrBundle {
                    mesh: post_small.clone(),
                    material: shelter_mat.clone(),
                    transform: Transform::from_xyz(2.6, 1.1, 0.6),
                    ..default()
                },
            ));
            s.spawn(PbrBundle {
                mesh: sign.clone(),
                material: blue_mat.clone(),
                transform: Transform::from_xyz(2.6, 2.4, 0.6)
                    .with_rotation(Quat::from_rotation_y(-0.35)),
                ..default()
            });
            for k in 0..(2 + (index % 3)) {
                s.spawn((
                    Passenger,
                    PbrBundle {
                        mesh: person.clone(),
                        material: person_mat.clone(),
                        transform: Transform::from_xyz(-0.8 + k as f32 * 0.8, 0.75, 0.25),
                        ..default()
                    },
                ));
            }
        });
}
