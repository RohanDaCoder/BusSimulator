//! Global keyboard handling as a plugin: state transitions and one-shot
//! actions. Driving input is handled in `bus::drive_bus`; audio keys (H, M)
//! are handled by the JS audio layer in index.html.
//!
//! The engine is content-free: ENTER only starts a drive when the loaded
//! pack actually carries a bus AND a map (reVC model).

use crate::prelude::*;

/// Can the player drive right now? (pack with a bus + a scene)
fn pack_ready(pack: &PackResource) -> bool {
    pack.0.as_ref().map(|p| p.can_drive()).unwrap_or(false)
}

pub fn menu_keys(
    keys: Res<ButtonInput<KeyCode>>,
    pack: Res<PackResource>,
    mut next: ResMut<NextState<GameState>>,
    mut toasts: EventWriter<Toast>,
) {
    if keys.just_pressed(KeyCode::Enter) || keys.just_pressed(KeyCode::NumpadEnter) {
        if pack_ready(&pack) {
            dlog!("[input] Enter — entering drive");
            next.set(GameState::Drive);
        } else {
            // visible feedback, not a dead key (the menu shows this line)
            toasts.send(Toast(match pack.0.as_ref() {
                None => "No asset pack loaded — the engine ships no content. Build your \
                         .bspk from YOUR OWN XAPK with tools/bussid_pack.py and load it \
                         above."
                    .into(),
                Some(p) if !p.bus.is_some() => {
                    "The pack has no bus — rebuild it with tools/bussid_pack.py.".into()
                }
                Some(_) => "The pack has no map scene — rebuild it with \
                            tools/bussid_pack.py 0.5+."
                    .into(),
            }));
            match pack.0.as_ref() {
                None => dlog!("[input] Enter ignored — no pack loaded (the engine ships no content)"),
                Some(p) if !p.bus.is_some() => {
                    dlog!("[input] Enter ignored — pack has no bus")
                }
                Some(_) => dlog!(
                    "[input] Enter ignored — pack has no map scene \
                     (rebuild the pack with tools/bussid_pack.py 0.4+)"
                ),
            }
        }
    }
}

#[allow(clippy::too_many_arguments)]
pub fn drive_keys(
    keys: Res<ButtonInput<KeyCode>>,
    mut next: ResMut<NextState<GameState>>,
    mut mode: ResMut<crate::camera::CameraMode>,
    q: Query<&mut Transform, With<BusRoot>>,
    state: ResMut<BusState>,
    spawn: Res<crate::bus::SpawnPoint>,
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
        dlog!("[input] R — resetting bus to its spawn point");
        crate::bus::reset_bus(spawn, q, state);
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
