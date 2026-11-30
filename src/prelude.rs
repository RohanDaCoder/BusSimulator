//! One import for plugins: `use crate::prelude::*;` pulls in the common
//! game types plus the whole bevy prelude. Keep this list small — anything
//! exported here is part of the "plugin API" between modules.

pub use crate::assets::{load_ui_font, SceneAssets, UiFont};
pub use crate::bus::{BusRoot, BusSpec, BusState, Wheel};
pub use crate::config::{FeatureToggles, GameConfig};
pub use crate::dlog;
pub use crate::hud::Toast;
pub use crate::pack::{LoadedPack, PackResource};
pub use crate::state::{state_id, GameState};
pub use crate::world::{Passenger, Solid, StopZone, TrafficCar, WorldMarker};

pub use bevy::prelude::*;
