//! Global keyboard handling: state transitions and one-shot actions.
//! Driving input is handled in bus.rs (`drive_bus`); audio keys (H, M) are
//! handled by the JS audio layer in index.html.

use crate::bus::reset_bus;
use crate::camera::CameraMode;
use bevy::prelude::*;

#[derive(States, Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum GameState {
    #[default]
    Boot,
    Menu,
    Drive,
    Reload,
}

pub fn menu_keys(
    keys: Res<ButtonInput<KeyCode>>,
    mut next: ResMut<NextState<GameState>>,
) {
    if keys.just_pressed(KeyCode::Enter) || keys.just_pressed(KeyCode::NumpadEnter) {
        next.set(GameState::Drive);
    }
}

pub fn drive_keys(
    keys: Res<ButtonInput<KeyCode>>,
    mut next: ResMut<NextState<GameState>>,
    mut mode: ResMut<CameraMode>,
    mut q: Query<&mut Transform, With<crate::bus::BusRoot>>,
    mut state: ResMut<crate::bus::BusState>,
) {
    if keys.just_pressed(KeyCode::Escape) {
        next.set(GameState::Menu);
    }
    if keys.just_pressed(KeyCode::KeyC) {
        mode.0 = (mode.0 + 1) % 3;
    }
    if keys.just_pressed(KeyCode::KeyR) {
        reset_bus(q, state);
    }
}
