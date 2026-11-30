//! Global keyboard handling as a plugin: state transitions and one-shot
//! actions. Driving input is handled in `bus::drive_bus`; audio keys (H, M)
//! are handled by the JS audio layer in index.html.

use crate::prelude::*;

pub fn menu_keys(keys: Res<ButtonInput<KeyCode>>, mut next: ResMut<NextState<GameState>>) {
    if keys.just_pressed(KeyCode::Enter) || keys.just_pressed(KeyCode::NumpadEnter) {
        dlog!("[input] Enter — entering drive");
        next.set(GameState::Drive);
    }
}

pub fn drive_keys(
    keys: Res<ButtonInput<KeyCode>>,
    mut next: ResMut<NextState<GameState>>,
    mut mode: ResMut<crate::camera::CameraMode>,
    q: Query<&mut Transform, With<BusRoot>>,
    state: ResMut<BusState>,
    config: Res<GameConfig>,
) {
    if keys.just_pressed(KeyCode::Escape) {
        dlog!("[input] Escape — back to menu");
        next.set(GameState::Menu);
    }
    if keys.just_pressed(KeyCode::KeyC) {
        mode.0 = (mode.0 + 1) % 3;
        dlog!("[input] camera -> {}", crate::camera::MODES[mode.0 as usize]);
    }
    if keys.just_pressed(KeyCode::KeyR) {
        dlog!("[input] R — resetting bus to the road");
        crate::bus::reset_bus(config, q, state);
    }
}

pub struct InputPlugin;

impl Plugin for InputPlugin {
    fn build(&self, app: &mut App) {
        app.add_systems(
            Update,
            menu_keys.run_if(in_state(GameState::Menu)),
        )
        .add_systems(
            Update,
            drive_keys
                .run_if(in_state(GameState::Drive))
                .in_set(crate::state::SimSet::Input),
        );
    }
}
