//! The real map from the pack: terrain/ground, every scene instance with its
//! real world transform, halte zones at their real positions, SPBU zones and
//! AI traffic using the game's own vehicle models.
//!
//! Without a pack (or with a v1 pack that has no scene) this feature builds
//! nothing — the engine deliberately ships no world of its own.

use crate::prelude::*;
use crate::world::{WorldCtx, WorldFeature};
use crate::world::{Passenger, RefuelZone, StopZone, TrafficCar, WorldMarker};
use std::collections::HashMap;

pub struct PackSceneFeature;

impl WorldFeature for PackSceneFeature {
    fn id(&self) -> &'static str {
        "pack-scene"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let Some(pack) = ctx.pack else {
            dlog!("[scene] no pack loaded — no world built (engine ships no content)");
            return;
        };
        let map = pack.map.clone();

        if !pack.has_scene() {
            dlog!(
                "[scene] pack '{}' has no map scene — rebuild it with bussid_pack.py 0.4+ \
                 (this engine builds no procedural world)",
                pack.manifest.name
            );
            return;
        }

        let t0 = bevy::utils::Instant::now();
        let mut n_spawned = 0usize;

        // ---- terrain / ground ------------------------------------------------
        n_spawned += build_terrain(ctx, &map);

        // ---- every scene instance at its real transform -----------------------
        let mut mesh_cache: HashMap<String, Option<Handle<Mesh>>> = HashMap::new();
        let mut mat_cache: HashMap<String, Handle<StandardMaterial>> = HashMap::new();
        let mut n_solid = 0usize;
        let mut n_bad = 0usize;

        for inst in &map.instances {
            let mesh_handle = match mesh_cache
                .entry(inst.mesh.clone())
                .or_insert_with(|| {
                    ctx.pack
                        .and_then(|p| p.file(&inst.mesh))
                        .and_then(|b| crate::pack::parse_bmsh(b))
                        .map(|m| ctx.meshes.add(m))
                }) {
                Some(h) => h.clone(),
                None => {
                    n_bad += 1;
                    continue;
                }
            };

            // material keyed on texture path (or color) so instances share it
            let mat_key = inst
                .texture
                .clone()
                .unwrap_or_else(|| format!("color:{:?}", inst.color));
            let mat_handle = mat_cache
                .entry(mat_key)
                .or_insert_with(|| instance_material(ctx, inst.texture.as_deref(), inst.color))
                .clone();

            let mut cmd = ctx.commands.spawn((
                WorldMarker,
                PbrBundle {
                    mesh: mesh_handle,
                    material: mat_handle,
                    transform: inst.transform.to_transform(),
                    ..default()
                },
            ));
            if inst.solid && inst.radius > 0.0 {
                cmd.insert(crate::world::Solid {
                    radius: inst.radius,
                });
                n_solid += 1;
            }
            n_spawned += 1;
        }

        // ---- the road network from the map's own roadside markers ----------
        // fences, cracks and route signs trace the road the player drives
        // (the same anchors the packer chains haltes along). Traffic steers
        // by it, and the solids loop below tests big colliders against it;
        // the resource is inserted even when empty so a rebuild always
        // resets the previous map's network.
        let mut markers = Vec::new();
        for inst in &map.instances {
            if crate::world::is_road_marker(inst.name.as_deref().unwrap_or("")) {
                let t = inst.transform.to_transform();
                let yaw = 2.0 * t.rotation.y.atan2(t.rotation.w);
                markers.push((t.translation.x, t.translation.z, yaw));
            }
        }
        let net = crate::world::RoadNetwork::from_markers(markers);
        dlog!("[scene] road network: {} markers", net.len());

        // ---- halte stop zones at the game's own positions ----------------------
        // The game places a trigger collider (up to ~15 m) on every halte: the
        // zone the bus may board from. The coinciding entry in `solids` IS
        // that zone (see the solids loop below) — its radius becomes the
        // boarding radius so the bus can serve the stop from its own road
        // lane, exactly like the real game.
        let person = ctx.meshes.add(Mesh::from(Capsule3d::new(0.18, 0.6)));
        ctx.assets.mesh_handles.push(person.clone());
        let person_mat = ctx.add_material(StandardMaterial {
            base_color: Color::srgb(0.75, 0.2, 0.2),
            ..default()
        });
        for (i, h) in map.haltes.iter().enumerate() {
            let pos = Vec3::new(-h.pos[0], h.pos[1], h.pos[2]);
            let radius = map
                .solids
                .iter()
                .filter(|s| {
                    let dx = s.pos[0] - h.pos[0];
                    let dz = s.pos[2] - h.pos[2];
                    dx * dx + dz * dz < 2.5 * 2.5
                })
                .map(|s| s.radius)
                .fold(9.5f32, f32::max);
            ctx.commands
                .spawn((
                    WorldMarker,
                    StopZone { index: i, radius },
                    SpatialBundle::from_transform(Transform::from_translation(pos)),
                ))
                .with_children(|s| {
                    // waiting passengers (visible markers of the game's halte)
                    for k in 0..(2 + (i % 3)) {
                        s.spawn((
                            Passenger,
                            PbrBundle {
                                mesh: person.clone(),
                                material: person_mat.clone(),
                                transform: Transform::from_xyz(
                                    -0.8 + k as f32 * 0.8,
                                    0.75,
                                    0.25,
                                ),
                                ..default()
                            },
                        ));
                    }
                });
            n_spawned += 1;
        }

        // ---- SPBU zones --------------------------------------------------------
        for s in &map.spbu {
            let pos = Vec3::new(-s.pos[0], s.pos[1], s.pos[2]);
            ctx.commands
                .spawn((
                    WorldMarker,
                    RefuelZone,
                    SpatialBundle::from_transform(Transform::from_translation(pos)),
                ));
            n_spawned += 1;
        }

        // ---- the game's own collider solids (invisible blocking circles) ------
        // Two exceptions, both about keeping the player's road drivable:
        // 1. A collider sitting right on a halte or SPBU is that stop's
        //    interaction zone (its radius feeds the boarding radius above) —
        //    the bus must be able to reach the stops it serves.
        // 2. Big colliders (r >= 9) are building footprints and zone
        //    triggers, exported as circles around the box's diagonal. Those
        //    circles overshoot their real footprint and would put invisible
        //    walls across the road — a big circle that reaches the road
        //    corridor (any road marker) never blocks. Off-road buildings
        //    keep blocking; small roadside props (trees, posts, shelter
        //    pieces) always keep blocking.
        let mut n_zone = 0usize;
        let mut n_road = 0usize;
        for s in &map.solids {
            let on_stop = map.haltes.iter().any(|h| {
                let dx = h.pos[0] - s.pos[0];
                let dz = h.pos[2] - s.pos[2];
                dx * dx + dz * dz < 2.5 * 2.5
            }) || map.spbu.iter().any(|b| {
                let dx = b.pos[0] - s.pos[0];
                let dz = b.pos[2] - s.pos[2];
                dx * dx + dz * dz < 2.5 * 2.5
            });
            if on_stop {
                n_zone += 1;
                continue;
            }
            if s.radius >= 9.0 && net.near_marker(-s.pos[0], s.pos[2], s.radius + 6.0) {
                n_road += 1;
                continue;
            }
            ctx.commands.spawn((
                WorldMarker,
                crate::world::Solid { radius: s.radius },
                SpatialBundle::from_transform(Transform::from_translation(Vec3::new(
                    -s.pos[0],
                    s.pos[1],
                    s.pos[2],
                ))),
            ));
        }
        if n_zone > 0 || n_road > 0 {
            dlog!("[scene] {n_zone} stop/fuel zone colliders and {n_road} over-broad building circles board or clear instead of block");
        }

        // ---- AI traffic with the game's own models --------------------------
        // cars spawn at world-space spots on the road network near the bus
        // start and are recycled near the player while driving — never
        // anchored to the camera or the bus (see `update_traffic`).
        let n_traffic = build_traffic(ctx, &map, &net);
        ctx.commands.insert_resource(net);

        dlog!(
            "[scene] map '{}': {} entities spawned ({} instances, {}+{} solids, \
             {} haltes, {} SPBU, {} traffic), {} bad meshes, in {} ms",
            pack.map_name(),
            n_spawned,
            map.instances.len(),
            n_solid,
            map.solids.len(),
            map.haltes.len(),
            map.spbu.len(),
            n_traffic,
            n_bad,
            t0.elapsed().as_millis()
        );
    }
}

fn build_terrain(ctx: &mut WorldCtx, map: &crate::pack::PackMap) -> usize {
    let Some(t) = &map.terrain else { return 0 };
    let Some(pack) = ctx.pack else { return 0 };

    if let (Some(mesh_name), Some(pos)) = (&t.mesh, &t.pos) {
        let mesh_handle = pack
            .file(mesh_name)
            .and_then(|b| crate::pack::parse_bmsh(b))
            .map(|m| ctx.meshes.add(m));
        if let Some(mesh_handle) = mesh_handle {
            ctx.assets.mesh_handles.push(mesh_handle.clone());
            let mat = instance_material(ctx, t.texture.as_deref(), None);
            let translation = Vec3::new(-pos[0], pos[1], pos[2]);
            ctx.commands.spawn((
                WorldMarker,
                PbrBundle {
                    mesh: mesh_handle,
                    material: mat,
                    transform: Transform::from_translation(translation),
                    ..default()
                },
            ));
            dlog!(
                "[scene] terrain mesh '{}' at {:?} (size {:?})",
                mesh_name,
                pos,
                t.size
            );
            return 1;
        }
    }

    // no heightmap mesh: a ground plane at the terrain's size + position
    let size = t.size.unwrap_or([1000.0, 50.0, 1000.0]);
    let pos = t.pos.unwrap_or([0.0, 0.0, 0.0]);
    let plane = crate::world::slab(ctx.meshes, size[0].max(50.0), size[2].max(50.0));
    ctx.assets.mesh_handles.push(plane.clone());
    let mat = instance_material(ctx, t.texture.as_deref().or(map.grass_texture.as_deref()), None);
    ctx.commands.spawn((
        WorldMarker,
        PbrBundle {
            mesh: plane,
            material: mat,
            transform: Transform::from_xyz(-pos[0], -0.05, -pos[2] + size[2] * 0.5),
            ..default()
        },
    ));
    dlog!("[scene] terrain ground plane {:?} at {:?}", size, pos);
    1
}

fn instance_material(
    ctx: &mut WorldCtx,
    texture: Option<&str>,
    color: Option<[f32; 4]>,
) -> Handle<StandardMaterial> {
    let base = match texture.and_then(|tex| ctx.pack.and_then(|p| p.file(tex))) {
        Some(bytes) => match crate::pack::decode_image(bytes) {
            Some(img) => {
                let ih = ctx.images.add(img);
                ctx.assets.image_handles.push(ih.clone());
                StandardMaterial {
                    base_color_texture: Some(ih),
                    base_color: Color::WHITE,
                    perceptual_roughness: 0.72,
                    ..default()
                }
            }
            None => plain_color(color),
        },
        None => plain_color(color),
    };
    ctx.add_material(base)
}

fn plain_color(color: Option<[f32; 4]>) -> StandardMaterial {
    let base = match color {
        Some([r, g, b, _a]) => Color::srgb(r, g, b),
        None => Color::srgb(0.8, 0.8, 0.8),
    };
    StandardMaterial {
        base_color: base,
        perceptual_roughness: 0.72,
        ..default()
    }
}

/// AI traffic: the game's own vehicle models placed as WORLD-space cars on
/// the map's road network ([`crate::world::RoadNetwork`]) around the bus
/// start. While driving, `update_traffic` steers them along real roads and
/// recycles them near the player — they are never attached to the bus or
/// the camera. Maps with (almost) no road markers get no AI traffic.
fn build_traffic(
    ctx: &mut WorldCtx,
    map: &crate::pack::PackMap,
    net: &crate::world::RoadNetwork,
) -> usize {
    let Some(pack) = ctx.pack else { return 0 };
    if map.traffic.is_empty() {
        return 0;
    }
    if net.len() < 8 {
        dlog!(
            "[scene] only {} road markers — no AI traffic (nothing to steer by)",
            net.len()
        );
        return 0;
    }
    // the pack's own placement of the player bus: traffic spawns on the road
    // around it, facing along the same road
    let spawn = map.spawn.as_ref();
    let base = spawn
        .map(|s| Vec2::new(-s.pos[0], s.pos[2]))
        .unwrap_or_default();
    let base_yaw = spawn
        .map(|s| 2.0 * (-s.rot[1]).atan2(s.rot[3]))
        .unwrap_or(std::f32::consts::PI);

    let count = ctx.config.traffic_count.max(1);
    let per = (count / map.traffic.len()).max(1);
    let mut n_spawned = 0;
    for (i, def) in map.traffic.iter().enumerate() {
        let Some(mesh_handle) = pack
            .file(&def.mesh)
            .and_then(|b| crate::pack::parse_bmsh(b))
            .map(|m| ctx.meshes.add(m))
        else {
            continue;
        };
        ctx.assets.mesh_handles.push(mesh_handle.clone());
        let mat = instance_material(ctx, def.texture.as_deref(), def.color);

        for k in 0..per {
            let Some(((x, z), heading)) = net.respawn(base, base_yaw) else {
                break; // no road spot left to place this car on
            };
            let y = pack
                .ground_height(x, z)
                .unwrap_or(pack.ground_height(base.x, base.y).unwrap_or(0.0))
                + 0.05;
            let speed = ctx.config.traffic_speed_kmh / 3.6
                * (0.8 + ((i * 7 + k * 3) % 5) as f32 * 0.1);
            let lane = 2.4 + ((i + k) % 3) as f32 * 0.45;
            ctx.commands.spawn((
                WorldMarker,
                TrafficCar {
                    speed,
                    lane,
                    heading,
                    lost: 0.0,
                },
                PbrBundle {
                    mesh: mesh_handle.clone(),
                    material: mat.clone(),
                    transform: Transform {
                        translation: Vec3::new(x, y, z),
                        rotation: Quat::from_rotation_y(heading),
                        ..default()
                    },
                    ..default()
                },
            ));
            n_spawned += 1;
        }
    }
    dlog!(
        "[scene] {} traffic cars placed on the road network",
        n_spawned
    );
    n_spawned
}
