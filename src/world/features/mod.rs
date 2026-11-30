//! World features. `sky` is engine infrastructure (camera + light, colors
//! from the pack); `pack_scene` is the real map from the pack. The engine
//! deliberately contains no procedural scenery of its own.

pub mod pack_scene;
pub mod sky;

pub use pack_scene::*;
pub use sky::*;
