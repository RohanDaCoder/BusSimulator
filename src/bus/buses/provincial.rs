//! The default procedural provincial bus: white body, green/orange patas
//! stripes, glass, AC unit and lights. Pure primitives — no assets.

use crate::bus::{spawn_wheel_set, BusCtx, BusEntry};
use crate::prelude::*;
use std::f32::consts::PI;

pub fn entry() -> BusEntry {
    BusEntry {
        id: "provincial",
        label: "Provincial Bus",
        build: build,
    }
}

/// Small helper for stacking box parts onto the bus root.
struct PartBuilder<'a, 'cb> {
    bus: &'a mut ChildBuilder<'cb>,
    meshes: &'a mut Assets<Mesh>,
    materials: &'a mut Assets<StandardMaterial>,
    assets: &'a mut SceneAssets,
}

impl<'a, 'cb> PartBuilder<'a, 'cb> {
    fn box_part(&mut self, w: f32, h: f32, l: f32, color: Color, pos: Vec3) {
        let mesh = self.meshes.add(Mesh::from(Cuboid::new(w, h, l)));
        self.assets.mesh_handles.push(mesh.clone());
        let mat = self.materials.add(StandardMaterial {
            base_color: color,
            ..default()
        });
        self.assets.material_handles.push(mat.clone());
        self.bus.spawn(PbrBundle {
            mesh,
            material: mat,
            transform: Transform::from_translation(pos),
            ..default()
        });
    }

    fn glow_part(&mut self, w: f32, h: f32, l: f32, color: Color, glow: LinearRgba, pos: Vec3) {
        let mesh = self.meshes.add(Mesh::from(Cuboid::new(w, h, l)));
        self.assets.mesh_handles.push(mesh.clone());
        let mat = self.materials.add(StandardMaterial {
            base_color: color,
            emissive: glow,
            ..default()
        });
        self.assets.material_handles.push(mat.clone());
        self.bus.spawn(PbrBundle {
            mesh,
            material: mat,
            transform: Transform::from_translation(pos),
            ..default()
        });
    }
}

pub fn build(ctx: &mut BusCtx) {
    ctx.assets.bus_is_pack = false;

    let mut e = ctx.commands.spawn((
        BusRoot,
        BusSpec {
            max_speed: 80.0 / 3.6,
            reverse_speed: 12.0 / 3.6,
            length: 11.0,
            width: 2.5,
            height: 3.6,
            center_offset: Vec3::ZERO,
        },
        Transform {
            translation: ctx.config.bus_start,
            rotation: Quat::from_rotation_y(PI),
            ..default()
        },
        Visibility::default(),
        InheritedVisibility::default(),
    ));
    e.with_children(|bus| {
        let mut b = PartBuilder {
            bus,
            meshes: ctx.meshes,
            materials: ctx.materials,
            assets: ctx.assets,
        };
        // main body (white) + green/orange "patas" stripes + dark skirt
        b.box_part(2.5, 2.9, 11.0, Color::srgb(0.95, 0.95, 0.93), Vec3::new(0.0, 2.15, 0.0));
        b.box_part(2.54, 0.28, 11.02, Color::srgb(0.05, 0.55, 0.25), Vec3::new(0.0, 1.25, 0.0));
        b.box_part(2.55, 0.12, 11.02, Color::srgb(0.95, 0.45, 0.05), Vec3::new(0.0, 1.05, 0.0));
        b.box_part(2.52, 0.5, 11.01, Color::srgb(0.12, 0.12, 0.14), Vec3::new(0.0, 0.75, 0.0));
        // glass
        b.box_part(2.3, 0.85, 0.1, Color::srgba(0.05, 0.08, 0.1, 0.92), Vec3::new(0.0, 2.5, 5.51));
        b.box_part(2.4, 0.7, 8.6, Color::srgba(0.08, 0.1, 0.12, 0.92), Vec3::new(0.0, 2.55, 0.0));
        // roof + AC unit
        b.box_part(2.3, 0.18, 10.5, Color::srgb(0.85, 0.85, 0.82), Vec3::new(0.0, 3.68, 0.0));
        b.box_part(1.9, 0.3, 3.2, Color::srgb(0.75, 0.77, 0.78), Vec3::new(0.0, 3.9, 0.6));
        // bumpers, mirrors, destination board
        b.box_part(2.56, 0.4, 0.3, Color::srgb(0.16, 0.16, 0.18), Vec3::new(0.0, 0.62, 5.45));
        b.box_part(2.56, 0.4, 0.3, Color::srgb(0.16, 0.16, 0.18), Vec3::new(0.0, 0.62, -5.45));
        b.box_part(0.08, 0.5, 0.1, Color::srgb(0.1, 0.1, 0.1), Vec3::new(-1.36, 2.6, 5.2));
        b.box_part(0.08, 0.5, 0.1, Color::srgb(0.1, 0.1, 0.1), Vec3::new(1.36, 2.6, 5.2));
        b.box_part(1.6, 0.28, 0.06, Color::srgb(0.75, 0.18, 0.1), Vec3::new(0.0, 3.3, 5.52));
        // lights
        b.glow_part(0.34, 0.18, 0.08, Color::srgb(1.0, 0.95, 0.7), LinearRgba::rgb(1.0, 0.93, 0.6) * 8.0, Vec3::new(-0.85, 0.85, 5.5));
        b.glow_part(0.34, 0.18, 0.08, Color::srgb(1.0, 0.95, 0.7), LinearRgba::rgb(1.0, 0.93, 0.6) * 8.0, Vec3::new(0.85, 0.85, 5.5));
        b.glow_part(0.3, 0.16, 0.08, Color::srgb(0.7, 0.05, 0.05), LinearRgba::rgb(0.6, 0.02, 0.02) * 2.5, Vec3::new(-0.9, 0.9, -5.52));
        b.glow_part(0.3, 0.16, 0.08, Color::srgb(0.7, 0.05, 0.05), LinearRgba::rgb(0.6, 0.02, 0.02) * 2.5, Vec3::new(0.9, 0.9, -5.52));
    });
    let wx = 1.15;
    let wz = 3.9;
    spawn_wheel_set(
        &mut e,
        ctx.meshes,
        ctx.materials,
        ctx.assets,
        &[
            (Vec3::new(-wx, 0.55, wz), 0.55, true),
            (Vec3::new(wx, 0.55, wz), 0.55, true),
            (Vec3::new(-wx, 0.55, -wz), 0.55, false),
            (Vec3::new(wx, 0.55, -wz), 0.55, false),
        ],
    );
    dlog!("[bus] procedural provincial bus built");
}
