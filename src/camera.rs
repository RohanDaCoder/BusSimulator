//! Camera rig as a plugin: chase / driver / cinematic modes, cycle with C.
//! The camera entity itself is spawned by the `sky` world feature.

use crate::prelude::*;

#[derive(Resource, Default, Clone, Copy)]
pub struct CameraMode(pub u8);

pub const MODES: [&str; 3] = ["chase", "driver", "cinematic"];

#[derive(Component)]
pub struct GameCamera;

pub fn update_camera(
    time: Res<Time>,
    mode: Res<CameraMode>,
    bus_q: Query<(&Transform, &BusSpec), With<BusRoot>>,
    mut cam_q: Query<(&mut Transform, &mut Projection), (With<GameCamera>, Without<BusRoot>)>,
) {
    let Ok((bus_t, spec)) = bus_q.get_single() else { return };
    let Ok((mut cam_t, mut proj)) = cam_q.get_single_mut() else { return };
    let dt = time.delta_seconds();
    let p = bus_t.translation;

    match mode.0 {
        // chase: behind and above the bus, smoothed. Local +Z is the bus
        // model's nose (see drive_bus), so "behind the bus" is -Z of it.
        0 => {
            let fwd = bus_t.rotation * Vec3::Z;
            let want = p - fwd * (spec.length * 1.15 + 6.0) + Vec3::Y * (spec.height * 1.35 + 2.6);
            let look = p + fwd * 12.0 + Vec3::Y * 1.8;
            if cam_t.translation == Vec3::ZERO {
                cam_t.translation = want;
            } else {
                let k = 1.0 - (-dt * 3.2).exp();
                cam_t.translation = cam_t.translation.lerp(want, k);
            }
            cam_t.look_at(look, Vec3::Y);
        }
        // driver: in the cab just behind the windshield — front half of the
        // bus (+Z), right-hand seat (Indonesian right-hand drive)
        1 => {
            let local = Vec3::new(-0.45, spec.height * 0.52, spec.length * 0.29);
            let world = bus_t.rotation * local + p;
            let fwd = bus_t.rotation * Vec3::Z;
            cam_t.translation = world;
            cam_t.look_at(world + fwd * 30.0 + Vec3::Y * (-1.2), Vec3::Y);
        }
        // cinematic: fixed tripods every ~400 m
        _ => {
            let tripod = (p.z / 400.0).floor() * 400.0 + 200.0;
            let want = Vec3::new(-14.0, 6.5, tripod);
            let look = p + Vec3::Y * 2.0;
            if (cam_t.translation - want).length() > 60.0 {
                cam_t.translation = want;
            }
            cam_t.look_at(look, Vec3::Y);
        }
    }

    if let Projection::Perspective(ref mut persp) = *proj {
        persp.fov = 60.0_f32.to_radians();
    }
}

pub struct CameraPlugin;

impl Plugin for CameraPlugin {
    fn build(&self, app: &mut App) {
        app.init_resource::<CameraMode>().add_systems(
            Update,
            update_camera
                .run_if(in_state(GameState::Drive))
                .in_set(crate::state::SimSet::Camera),
        );
    }
}
