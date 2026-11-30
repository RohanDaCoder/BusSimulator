//! Central tunables — the single source of truth for game balance and
//! world layout. Systems read these at build/run time via `Res<GameConfig>`,
//! so rebalancing or resizing the world never touches system code.

use bevy::prelude::*;

/// Which world features get built (each maps to a `WorldFeature` impl).
#[derive(Clone, Debug)]
pub struct FeatureToggles {
    pub ground: bool,
    pub road: bool,
    pub markings: bool,
    pub stops: bool,
    pub trees: bool,
    pub mountains: bool,
    pub traffic: bool,
}

impl Default for FeatureToggles {
    fn default() -> Self {
        Self {
            ground: true,
            road: true,
            markings: true,
            stops: true,
            trees: true,
            mountains: true,
            traffic: true,
        }
    }
}

/// All gameplay/world tunables in one resource.
#[derive(Resource, Clone, Debug)]
pub struct GameConfig {
    // ---- world layout ----
    /// Road half-width in meters (asphalt only).
    pub road_half: f32,
    /// Gravel shoulder width added outside the asphalt.
    pub shoulder: f32,
    /// World length = `tiles * tile_len` meters of road.
    pub tiles: i32,
    pub tile_len: f32,
    /// First stop position + spacing between halte stops.
    pub first_stop_z: f32,
    pub stop_spacing: f32,
    pub stop_count: usize,
    /// Lateral offset of the halte shelters from the road center.
    pub stop_x: f32,

    // ---- economy / simulation ----
    /// Fare per boarding passenger (rupiah).
    pub fare: i64,
    /// Repair cost on crash.
    pub crash_cost: i64,
    /// Max passengers boarding at one stop.
    pub board_batch: u32,
    /// Starting money.
    pub start_money: i64,

    // ---- physics ----
    /// Speed cap on grass (km/h).
    pub grass_limit_kmh: f32,

    // ---- spawn ----
    /// Where the player bus spawns / resets to.
    pub bus_start: Vec3,
    /// Which world features are built.
    pub features: FeatureToggles,
}

impl Default for GameConfig {
    fn default() -> Self {
        Self {
            road_half: 6.0,
            shoulder: 1.6,
            tiles: 62, // 6.2 km of road
            tile_len: 100.0,
            first_stop_z: 125.0,
            stop_spacing: 250.0,
            stop_count: 24,
            stop_x: 7.6,

            fare: 3_500,
            crash_cost: 10_000,
            board_batch: 6,
            start_money: 50_000,

            grass_limit_kmh: 42.0,

            bus_start: Vec3::new(2.25, 0.0, 30.0),
            features: FeatureToggles::default(),
        }
    }
}

impl GameConfig {
    pub fn world_len(&self) -> f32 {
        self.tiles as f32 * self.tile_len
    }

    /// Ids of the enabled world features (for the debug overlay).
    pub fn features_on(&self) -> Vec<&'static str> {
        let f = &self.features;
        let mut v = Vec::new();
        if f.ground {
            v.push("ground");
        }
        if f.road {
            v.push("road");
        }
        if f.markings {
            v.push("markings");
        }
        if f.stops {
            v.push("stops");
        }
        if f.trees {
            v.push("trees");
        }
        if f.mountains {
            v.push("mountains");
        }
        if f.traffic {
            v.push("traffic");
        }
        v
    }

    /// World-space Z of halte stop `i`.
    pub fn stop_z(&self, i: usize) -> f32 {
        self.first_stop_z + i as f32 * self.stop_spacing
    }

    /// Road centerline X for a traffic lane (0/1 right side, -1/-2 left side).
    pub fn lane_center(&self, lane: i32) -> f32 {
        match lane {
            0 => 1.5,
            1 => 4.5,
            -1 => -1.5,
            -2 => -4.5,
            _ => 0.0,
        }
    }
}
