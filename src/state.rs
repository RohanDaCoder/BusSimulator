//! Game states + the mirror that JS can poll (`bussid_state()`).

use bevy::ecs::schedule::SystemSet;
use bevy::prelude::*;

/// Top-level game state machine.
#[derive(States, Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum GameState {
    #[default]
    Boot,
    Menu,
    Drive,
    /// Pack files were pushed — rebuild the world and bus.
    Reload,
}

/// Ordered simulation phases (drive state). Domain plugins register their
/// per-frame systems into these sets; the flow plugin chains them:
/// physics → traffic → collisions → stops → camera → hud → input.
#[derive(SystemSet, Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum SimSet {
    Drive,
    Traffic,
    Collisions,
    Stops,
    Camera,
    Hud,
    Input,
}

/// Stable numeric id for `GameState::Boot/Menu/Drive/Reload` (JS bridge).
pub fn state_id(s: &GameState) -> u8 {
    match s {
        GameState::Boot => 0,
        GameState::Menu => 1,
        GameState::Drive => 2,
        GameState::Reload => 3,
    }
}

/// Human-readable names for the debug overlay.
pub const STATE_NAMES: [&str; 4] = ["boot", "menu", "drive", "reload"];
