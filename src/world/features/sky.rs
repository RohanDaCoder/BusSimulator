//! Sky: the game camera, ambient light and sun. The clear color doubles as
//! the horizon; a pack's `sky_color` overrides the default.

use crate::world::{WorldCtx, WorldFeature};
use crate::camera::GameCamera;
use crate::prelude::*;

pub struct SkyFeature;

impl WorldFeature for SkyFeature {
    fn id(&self) -> &'static str {
        "sky"
    }

    fn build(&self, ctx: &mut WorldCtx) {
        let sky = ctx
            .pack
            .and_then(|p| p.map.sky_color)
            .unwrap_or([0.55, 0.72, 0.94]);
        let sky_color = Color::srgb(sky[0], sky[1], sky[2]);
        if ctx.pack.and_then(|p| p.map.sky_color).is_some() {
            dlog!("[sky] pack sky color {:?}", sky);
        }

        ctx.commands
            .spawn((
                GameCamera,
                Camera3dBundle {
                    camera: Camera {
                        clear_color: ClearColorConfig::Custom(sky_color),
                        ..default()
                    },
                    // TonyMcMapface needs the `tonemapping_luts` feature (extra
                    // embedded ktx2 assets); without it every PBR fragment
                    // samples the magenta fallback texture. Plain output is
                    // fine here.
                    tonemapping: bevy::core_pipeline::tonemapping::Tonemapping::None,
                    transform: Transform::from_xyz(10.0, 40.0, -60.0)
                        .looking_at(Vec3::new(0.0, 0.0, 80.0), Vec3::Y),
                    ..default()
                },
            ))
            .insert(WorldMarker);

        ctx.commands.insert_resource(AmbientLight {
            color: Color::srgb(1.0, 0.98, 0.92),
            brightness: 130.0,
        });
        ctx.commands.spawn((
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
    }
}
