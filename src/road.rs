//! The world: two-way Indonesian rural highway, halte stops, scenery,
//! traffic and the sky. Textures, trees and stop names come from the
//! player's .bspk pack when present; everything else is procedural.

use crate::bus::{BusRoot, BusSpec, BusState};
use crate::hud::Toast;
use crate::pack::*;
use bevy::prelude::*;
use std::f32::consts::PI;

pub const ROAD_HALF: f32 = 6.0;   // asphalt half-width (2 lanes each way)
pub const SHOULDER: f32 = 1.6;    // gravel shoulder
pub const TILE: f32 = 100.0;      // world tile length
pub const TILES: i32 = 62;        // 6.2 km of road
pub const STOP_COUNT: usize = 24;
const SPAWN_MARKINGS: bool = false; // bisect switch
const SPAWN_MOUNTAINS: bool = false;
const SPAWN_QUADS: bool = true;
const USE_FOG: bool = false;
pub const STOP_SPACING: f32 = 250.0;
pub const STOP_X: f32 = 7.6;

/// Road centerline X for the given lane (0/1 right side, -1/-2 left side).
pub fn road_lane_center(lane: i32) -> f32 {
    match lane {
        0 => 1.5,
        1 => 4.5,
        -1 => -1.5,
        -2 => -4.5,
        _ => 0.0,
    }
}

/// Marker for everything that despawns on world rebuild / pack reload.
#[derive(Component)]
pub struct WorldMarker;

/// Static collider (tree, shelter post): XZ circle.
#[derive(Component)]
pub struct Solid {
    pub radius: f32,
}

#[derive(Component)]
pub struct Passenger;

#[derive(Component)]
pub struct StopZone {
    pub index: usize,
}

#[derive(Component)]
pub struct TrafficCar {
    pub dir: f32,
    pub speed: f32,
}

#[derive(Resource, Default)]
pub struct WorldAssets {
    pub mesh_handles: Vec<Handle<Mesh>>,
    pub image_handles: Vec<Handle<Image>>,
    pub material_handles: Vec<Handle<StandardMaterial>>,
}

/// Deterministic xorshift RNG so the world is identical every run.
pub struct Rng(pub u32);
impl Rng {
    pub fn next_f32(&mut self) -> f32 {
        self.0 ^= self.0 << 13;
        self.0 ^= self.0 >> 17;
        self.0 ^= self.0 << 5;
        (self.0 >> 8) as f32 / 16777216.0
    }
}

/// Simple cone (base ring on XZ, apex up), with normals + UVs.
fn cone_mesh(meshes: &mut Assets<Mesh>, radius: f32, height: f32, segments: usize) -> Handle<Mesh> {
    let mut m = Mesh::new(
        bevy::render::mesh::PrimitiveTopology::TriangleList,
        bevy::render::render_asset::RenderAssetUsages::default(),
    );
    let mut positions: Vec<[f32; 3]> = Vec::new();
    let mut normals: Vec<[f32; 3]> = Vec::new();
    let mut uvs: Vec<[f32; 2]> = Vec::new();
    let mut indices: Vec<u32> = Vec::new();
    let slope = radius / height;
    let ny = (slope * slope + 1.0).sqrt().recip();
    let nr = ny * slope;
    // apex
    positions.push([0.0, height * 0.5, 0.0]);
    normals.push([0.0, 1.0, 0.0]);
    uvs.push([0.5, 0.0]);
    // base ring
    for i in 0..=segments {
        let a = i as f32 / segments as f32 * std::f32::consts::TAU;
        let (s, c) = a.sin_cos();
        positions.push([c * radius, -height * 0.5, s * radius]);
        let l = (nr * nr + ny * ny).sqrt();
        normals.push([nr * c / l, ny / l, nr * s / l]);
        uvs.push([i as f32 / segments as f32, 1.0]);
    }
    for i in 1..=segments {
        indices.extend_from_slice(&[0u32, i as u32, i as u32 + 1]);
    }
    // base cap
    let base_center = positions.len() as u32;
    positions.push([0.0, -height * 0.5, 0.0]);
    normals.push([0.0, -1.0, 0.0]);
    uvs.push([0.5, 0.5]);
    for i in 1..=segments {
        let a = i as f32 / segments as f32 * std::f32::consts::TAU;
        let (s, c) = a.sin_cos();
        positions.push([c * radius, -height * 0.5, s * radius]);
        normals.push([0.0, -1.0, 0.0]);
        uvs.push([0.5 + 0.5 * c, 0.5 + 0.5 * s]);
    }
    for i in 1..=segments {
        indices.extend_from_slice(&[base_center, base_center + i as u32 + 1, base_center + i as u32]);
    }
    m.insert_attribute(Mesh::ATTRIBUTE_POSITION, positions);
    m.insert_attribute(Mesh::ATTRIBUTE_NORMAL, normals);
    m.insert_attribute(Mesh::ATTRIBUTE_UV_0, uvs);
    m.insert_indices(bevy::render::mesh::Indices::U32(indices));
    meshes.add(m)
}

/// Flat slab in the XZ plane (thin Cuboid — the custom quad mesh tripped a
/// magenta fallback on some renderers, so use a proven primitive).
fn quad(meshes: &mut Assets<Mesh>, w: f32, l: f32, _su: f32, _sv: f32) -> Handle<Mesh> {
    meshes.add(Mesh::from(Cuboid::new(w, 0.1, l)))
}

pub fn build_world(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    materials: &mut Assets<StandardMaterial>,
    images: &mut Assets<Image>,
    pack: &Option<LoadedPack>,
    wa: &mut WorldAssets,
) {
    let loaded = pack.as_ref();
    let map = loaded.map(|p| &p.map);

    // ---- sky, sun, fog ----
    let sky = map.and_then(|m| m.sky_color).unwrap_or([0.55, 0.72, 0.94]);
    let sky_color = Color::srgb(sky[0], sky[1], sky[2]);
    let world_len = TILES as f32 * TILE;

    commands
        .spawn((
            crate::camera::GameCamera,
            Camera3dBundle {
                camera: Camera {
                    clear_color: ClearColorConfig::Custom(sky_color),
                    ..default()
                },
                transform: Transform::from_xyz(10.0, 40.0, -60.0)
                    .looking_at(Vec3::new(0.0, 0.0, 80.0), Vec3::Y),
                ..default()
            },
        ))
        .insert(if USE_FOG {
            FogSettings {
                color: sky_color,
                falloff: FogFalloff::Linear { start: 250.0, end: 1000.0 },
                ..default()
            }
        } else {
            FogSettings {
                color: Color::NONE,
                falloff: FogFalloff::Linear { start: 1e9, end: 1e9 },
                ..default()
            }
        })
        .insert(WorldMarker);

    commands.insert_resource(AmbientLight {
        color: Color::srgb(1.0, 0.98, 0.92),
        brightness: 130.0,
    });
    commands.spawn((
        WorldMarker,
        DirectionalLightBundle {
            directional_light: DirectionalLight {
                color: Color::srgb(1.0, 0.96, 0.88),
                illuminance: 14_000.0,
                shadows_enabled: false,
                ..default()
            },
            transform: Transform::from_translation(Vec3::new(-30.0, 60.0, -40.0)).looking_at(
                Vec3::new(60.0, 0.0, 160.0),
                Vec3::Y,
            ),
            ..default()
        },
    ));

    // ---- materials ----
    let ground_img = map
        .and_then(|m| m.grass_texture.as_deref())
        .and_then(|p| loaded.and_then(|lp| lp.file(p)))
        .and_then(|b| png_image(b));
    let road_img = map
        .and_then(|m| m.road_texture.as_deref())
        .and_then(|p| loaded.and_then(|lp| lp.file(p)))
        .and_then(|b| png_image(b));

    let ground_mat = match ground_img {
        Some(img) => {
            let h = images.add(img);
            wa.image_handles.push(h.clone());
            materials.add(StandardMaterial {
                base_color_texture: Some(h),
                base_color: Color::WHITE,
                perceptual_roughness: 0.95,
                ..default()
            })
        }
        None => materials.add(StandardMaterial {
            base_color: Color::srgb(0.3, 0.45, 0.22),
            perceptual_roughness: 0.95,
            ..default()
        }),
    };
    wa.material_handles.push(ground_mat.clone());

    let road_mat = match road_img {
        Some(img) => {
            let h = images.add(img);
            wa.image_handles.push(h.clone());
            materials.add(StandardMaterial {
                base_color_texture: Some(h),
                base_color: Color::WHITE,
                perceptual_roughness: 0.92,
                ..default()
            })
        }
        None => materials.add(StandardMaterial {
            base_color: Color::srgb(0.17, 0.17, 0.19),
            perceptual_roughness: 0.92,
            ..default()
        }),
    };
    wa.material_handles.push(road_mat.clone());

    let line_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.85, 0.85, 0.8),
        ..default()
    });
    wa.material_handles.push(line_mat.clone());
    let yellow_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.85, 0.65, 0.1),
        ..default()
    });
    wa.material_handles.push(yellow_mat.clone());
    let shelter_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.9, 0.9, 0.88),
        ..default()
    });
    wa.material_handles.push(shelter_mat.clone());
    let blue_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.1, 0.3, 0.75),
        ..default()
    });
    wa.material_handles.push(blue_mat.clone());
    let trunk_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.35, 0.25, 0.15),
        ..default()
    });
    wa.material_handles.push(trunk_mat.clone());
    let leaf_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.13, 0.38, 0.14),
        ..default()
    });
    wa.material_handles.push(leaf_mat.clone());
    let mountain_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.33, 0.43, 0.37),
        perceptual_roughness: 1.0,
        ..default()
    });
    wa.material_handles.push(mountain_mat.clone());
    let person_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.75, 0.2, 0.2),
        ..default()
    });
    wa.material_handles.push(person_mat.clone());

    // ---- ground ----
    let ground_mesh = quad(meshes, if SPAWN_QUADS { 3200.0 } else { 0.001 }, 3200.0, 16.0, 16.0);
    let _ = &ground_mesh;
    wa.mesh_handles.push(ground_mesh.clone());
    commands.spawn((
        WorldMarker,
        PbrBundle {
            mesh: ground_mesh,
            material: ground_mat.clone(),
            transform: Transform::from_xyz(0.0, -0.08, world_len / 2.0),
            ..default()
        },
    ));

    // ---- road tiles (asphalt strip + markings) ----
    for i in 0..TILES {
        let z0 = i as f32 * TILE;
        for k in 0..(if SPAWN_QUADS { 10 } else { 0 }) {
            let road_mesh = quad(meshes, (ROAD_HALF + SHOULDER) * 2.0, 10.0, 13.2, 9.0);
            wa.mesh_handles.push(road_mesh.clone());
            commands.spawn((
                WorldMarker,
                PbrBundle {
                    mesh: road_mesh,
                    material: road_mat.clone(),
                    transform: Transform::from_xyz(0.0, 0.0, z0 + 5.0 + k as f32 * 10.0),
                    ..default()
                },
            ));
        }

        // double yellow center line
        if SPAWN_MARKINGS {
            for cx in [-0.17, 0.17] {
            let c = meshes.add(Mesh::from(Cuboid::new(0.14, 0.02, TILE)));
            wa.mesh_handles.push(c.clone());
            commands.spawn((
                WorldMarker,
                PbrBundle {
                    mesh: c,
                    material: yellow_mat.clone(),
                    transform: Transform::from_xyz(cx, 0.015, z0 + TILE / 2.0),
                    ..default()
                },
            ));
        }
        }
        // white lane dashes
        if SPAWN_MARKINGS {
            for lane_x in [3.0, -3.0] {
            for d in 0..4 {
                let dash = meshes.add(Mesh::from(Cuboid::new(0.12, 0.02, 3.0)));
                wa.mesh_handles.push(dash.clone());
                commands.spawn((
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
        }
    }

    // ---- halte stops ----
    for s in 0..STOP_COUNT {
        let z = 125.0 + s as f32 * STOP_SPACING;
        spawn_stop(
            commands,
            meshes,
            wa,
            shelter_mat.clone(),
            blue_mat.clone(),
            person_mat.clone(),
            s,
            z,
        );
    }

    // ---- trees ----
    let pack_trees = map.map(|m| m.trees.clone()).unwrap_or_default();
    let mut rng = Rng(0x1234_5678);
    if !pack_trees.is_empty() {
        for (ti, tree) in pack_trees.iter().enumerate() {
            let Some(mh) = loaded
                .and_then(|lp| lp.file(&tree.mesh))
                .and_then(|b| parse_bmsh(b))
                .map(|m| meshes.add(m))
            else {
                continue;
            };
            wa.mesh_handles.push(mh.clone());
            let mat = tree
                .texture
                .as_deref()
                .and_then(|p| loaded.and_then(|lp| lp.file(p)))
                .and_then(|b| png_image(b))
                .map(|img| {
                    let ih = images.add(img);
                    wa.image_handles.push(ih.clone());
                    materials.add(StandardMaterial {
                        base_color_texture: Some(ih),
                        perceptual_roughness: 0.9,
                        ..default()
                    })
                })
                .unwrap_or_else(|| materials.add(StandardMaterial {
                    base_color: Color::srgb(0.2, 0.5, 0.2),
                    ..default()
                }));
            wa.material_handles.push(mat.clone());
            let scale = (tree.height / 8.0).clamp(0.3, 4.0);
            let mut z = 40.0_f32 + ti as f32 * 11.0;
            while z < world_len {
                let side = if ((z / 17.0) as i32) % 2 == 0 { 1.0 } else { -1.0 };
                let x = side * (10.0 + rng.next_f32() * 26.0);
                commands.spawn((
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
                z += 13.0 + rng.next_f32() * 22.0;
            }
        }
    } else {
        let trunk = meshes.add(Mesh::from(Cylinder::new(0.22, 2.6)));
        wa.mesh_handles.push(trunk.clone());
        let cone = cone_mesh(meshes, 1.9, 4.2, 7);
        wa.mesh_handles.push(cone.clone());
        let cone2 = cone_mesh(meshes, 1.4, 3.2, 7);
        wa.mesh_handles.push(cone2.clone());
        let mut z = 30.0_f32;
        while z < world_len {
            let side = if ((z / 19.0) as i32) % 2 == 0 { 1.0 } else { -1.0 };
            let x = side * (11.0 + rng.next_f32() * 24.0);
            let s = 0.75 + rng.next_f32() * 0.8;
            commands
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
            z += 9.0 + rng.next_f32() * 20.0;
        }
    }

    // ---- distant mountains ----
    let mut mountain_meshes = Vec::new();
    for (r, h) in [(120.0, 90.0), (80.0, 55.0), (55.0, 34.0)] {
        let m = cone_mesh(meshes, r, h, 6);
        wa.mesh_handles.push(m.clone());
        mountain_meshes.push((m, h));
    }
    for i in 0..if SPAWN_MOUNTAINS { 12 } else { 0 } {
        let (m, h) = mountain_meshes[i % 3].clone();
        let x = (i as f32 - 5.0) * 420.0 + 300.0;
        let dist = 1100.0 + (i as f32 % 3.0) * 240.0;
        commands.spawn((
            WorldMarker,
            PbrBundle {
                mesh: m,
                material: mountain_mat.clone(),
                transform: Transform::from_xyz(x, h / 2.0 - 6.0, dist),
                ..default()
            },
        ));
    }

    // ---- traffic ----
    let car_body = meshes.add(Mesh::from(Cuboid::new(1.8, 1.1, 4.3)));
    wa.mesh_handles.push(car_body.clone());
    let car_glass = meshes.add(Mesh::from(Cuboid::new(1.7, 0.45, 2.0)));
    wa.mesh_handles.push(car_glass.clone());
    let glass_mat = materials.add(StandardMaterial {
        base_color: Color::srgb(0.1, 0.12, 0.16),
        ..default()
    });
    wa.material_handles.push(glass_mat.clone());
    let car_colors = [
        Color::srgb(0.75, 0.12, 0.1),
        Color::srgb(0.9, 0.75, 0.2),
        Color::srgb(0.2, 0.35, 0.8),
        Color::srgb(0.85, 0.85, 0.85),
        Color::srgb(0.15, 0.15, 0.16),
        Color::srgb(0.1, 0.5, 0.3),
    ];
    for i in 0..7 {
        let dir = if i % 2 == 0 { 1.0 } else { -1.0 };
        let lane = if dir > 0.0 { [0, 1][i % 2] } else { [-1, -2][i % 2] };
        let color = materials.add(StandardMaterial {
            base_color: car_colors[i % car_colors.len()],
            ..default()
        });
        wa.material_handles.push(color.clone());
        let speed = 13.0 + (i as f32 * 3.7) % 8.0;
        let z = 60.0 + i as f32 * 260.0;
        commands
            .spawn((
                WorldMarker,
                TrafficCar { dir, speed },
                Solid { radius: 1.6 },
                PbrBundle {
                    mesh: car_body.clone(),
                    material: color.clone(),
                    transform: Transform::from_translation(Vec3::new(
                        road_lane_center(lane as i32),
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
}

fn spawn_stop(
    commands: &mut Commands,
    meshes: &mut Assets<Mesh>,
    wa: &mut WorldAssets,
    shelter_mat: Handle<StandardMaterial>,
    blue_mat: Handle<StandardMaterial>,
    person_mat: Handle<StandardMaterial>,
    index: usize,
    z: f32,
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
            SpatialBundle::from_transform(Transform::from_translation(Vec3::new(STOP_X, 0.0, z))),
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

// --- per-frame systems ---------------------------------------------------------

pub fn update_traffic(
    time: Res<Time>,
    bus_q: Query<&Transform, With<BusRoot>>,
    mut cars: Query<(&mut Transform, &TrafficCar), Without<BusRoot>>,
) {
    let Ok(bus) = bus_q.get_single() else { return };
    let bz = bus.translation.z;
    let dt = time.delta_seconds();
    for (mut t, car) in &mut cars {
        t.translation.z += car.dir * car.speed * dt;
        if t.translation.z > bz + 240.0 {
            t.translation.z -= 480.0;
        }
        if t.translation.z < bz - 240.0 {
            t.translation.z += 480.0;
        }
    }
}

pub fn check_collisions(
    bus_q: Query<(&Transform, &BusSpec), With<BusRoot>>,
    solids: Query<(&GlobalTransform, &Solid), Without<BusRoot>>,
    mut state: ResMut<BusState>,
    mut toasts: EventWriter<Toast>,
) {
    let Ok((bus_t, spec)) = bus_q.get_single() else { return };
    if state.speed.abs() < 0.5 {
        return;
    }
    let p = bus_t.translation + bus_t.forward() * (spec.length * 0.45);
    for (g, solid) in &solids {
        if solid.radius <= 0.0 {
            continue;
        }
        let q = g.translation();
        let dx = q.x - p.x;
        let dz = q.z - p.z;
        let r = solid.radius + 2.2;
        if dx * dx + dz * dz < r * r {
            state.crashes += 1;
            state.speed = -(state.speed.abs().min(2.0) + 1.0);
            state.money = (state.money - 10_000).max(0);
            toasts.send(Toast("CRASH! Biaya perbaikan Rp 10.000".into()));
            return;
        }
    }
}

pub fn serve_stops(
    time: Res<Time>,
    pack: Res<PackResource>,
    bus_q: Query<&Transform, With<BusRoot>>,
    stops: Query<(&StopZone, &GlobalTransform, &Children)>,
    mut passengers: Query<&mut Visibility, With<Passenger>>,
    mut state: ResMut<BusState>,
    mut toasts: EventWriter<Toast>,
) {
    let Ok(bus) = bus_q.get_single() else { return };
    let dt = time.delta_seconds();
    let stop_name = |i: usize| {
        pack.0
            .as_ref()
            .map(|lp| lp.stop_name(i))
            .unwrap_or_else(|| format!("Halte {}", i + 1))
    };

    for (zone, gt, children) in &stops {
        if zone.index != state.next_stop {
            continue;
        }
        let dz = (gt.translation().z - bus.translation.z).abs();
        let dx = (gt.translation().x - bus.translation.x).abs();
        let stopped = dz < 9.0 && dx < 4.5 && state.speed.abs() < 0.6;

        if stopped && state.dwell <= 0.0 {
            state.dwell = 1.1;
            let waiting = children
                .iter()
                .filter(|c| passengers.get(**c).is_ok())
                .count()
                .max(1) as u32;
            state.pending_board = waiting;
        }
        if state.dwell > 0.0 {
            state.dwell -= dt;
            if state.dwell <= 0.0 {
                let n = state.pending_board.min(6);
                state.passengers += n;
                state.money += 3_500 * n as i64;
                state.fuel = 100.0;
                state.dry_notified = false;
                toasts.send(Toast(format!(
                    "+Rp {} ({} penumpang) — {}",
                    (3_500 * n as i64),
                    n,
                    stop_name(zone.index)
                )));
                // boarded passengers disappear
                for c in children.iter() {
                    if let Ok(mut v) = passengers.get_mut(*c) {
                        *v = Visibility::Hidden;
                    }
                }
                state.next_stop += 1;
                if state.next_stop >= STOP_COUNT {
                    state.next_stop = 0;
                    toasts.send(Toast("Semua halte terlayani! Rute dimulai ulang.".into()));
                }
            }
        }
    }
}
