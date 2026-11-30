//! World features — one self-contained file per scenery piece. Each
//! implements `WorldFeature` (see `super`); register in
//! `default_features()`.

pub mod ground;
pub mod mountains;
pub mod road;
pub mod sky;
pub mod stops;
pub mod traffic;
pub mod trees;

pub use ground::*;
pub use mountains::*;
pub use road::*;
pub use sky::*;
pub use stops::*;
pub use traffic::*;
pub use trees::*;
