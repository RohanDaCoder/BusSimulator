//! Shared asset plumbing: the embedded UI font and the per-build asset
//! handle tracker that makes full scene rebuilds leak-free.

use crate::dlog;
use bevy::prelude::*;

/// Embedded UI font (no external asset files; wasm has no fs).
const FONT_BYTES: &[u8] = include_bytes!("../assets/fonts/LiberationSans-Bold.ttf");

/// Resource holding the font handle all UI text uses.
#[derive(Resource, Clone)]
pub struct UiFont(pub Handle<bevy::text::Font>);

/// Create the UI font resource (called on every scene build).
pub fn load_ui_font(fonts: &mut Assets<bevy::text::Font>) -> UiFont {
    let handle = fonts
        .add(
            bevy::text::Font::try_from_bytes(FONT_BYTES.to_vec())
                .expect("embedded font is valid"),
        )
        .clone();
    UiFont(handle)
}

/// Every mesh/image/material the current scene created, so a rebuild can
/// drop them all. Bus and world builds share one tracker per scene —
/// `SceneAssets` is recreated with the scene and drained on rebuild.
#[derive(Resource, Default)]
pub struct SceneAssets {
    pub mesh_handles: Vec<Handle<Mesh>>,
    pub image_handles: Vec<Handle<Image>>,
    pub material_handles: Vec<Handle<StandardMaterial>>,
    /// True when the current bus was built from a pack.
    pub bus_is_pack: bool,
}

impl SceneAssets {
    /// Drop every tracked asset from its store (called before a rebuild).
    pub fn drop_all(
        &mut self,
        meshes: &mut Assets<Mesh>,
        materials: &mut Assets<StandardMaterial>,
        images: &mut Assets<Image>,
    ) {
        for h in self.mesh_handles.drain(..) {
            meshes.remove(h.id());
        }
        for h in self.image_handles.drain(..) {
            images.remove(h.id());
        }
        for h in self.material_handles.drain(..) {
            materials.remove(h.id());
        }
        self.bus_is_pack = false;
        dlog!("[assets] dropped all tracked scene assets");
    }
}
