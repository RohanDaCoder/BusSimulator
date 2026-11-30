//! Gameplay/economy tunables. The engine defaults are only fallbacks — a
//! pack's `gameplay.json` (built from the game with the player's own values)
//! overrides them at scene build time, so the economy matches the player's
//! game.

use bevy::prelude::*;
use crate::dlog;

/// All gameplay tunables in one resource.
#[derive(Resource, Clone, Debug)]
pub struct GameConfig {
    // ---- economy / simulation ----
    /// Fare per boarding passenger (rupiah).
    pub fare: i64,
    /// Repair cost on crash.
    pub crash_cost: i64,
    /// Max passengers boarding at one halte.
    pub board_batch: u32,
    /// Starting money.
    pub start_money: i64,
    /// Cost of a full tank at a real SPBU position.
    pub spbu_refill_cost: i64,

    // ---- AI traffic ----
    /// How many traffic cars to place from the pack's models.
    pub traffic_count: usize,
    /// Cruise speed of AI traffic.
    pub traffic_speed_kmh: f32,

    // ---- spawn fallback (a pack with a scene provides the real spawn) ----
    /// Where the player bus spawns when the pack has no spawn point.
    pub bus_start: Vec3,
}

impl Default for GameConfig {
    fn default() -> Self {
        Self {
            fare: 3_500,
            crash_cost: 10_000,
            board_batch: 6,
            start_money: 50_000,
            spbu_refill_cost: 2_000,

            traffic_count: 12,
            traffic_speed_kmh: 40.0,

            bus_start: Vec3::new(2.25, 0.0, 30.0),
        }
    }
}

impl GameConfig {
    /// Apply the pack's gameplay.json values (call right after pack parse).
    pub fn apply_pack(&mut self, g: &crate::pack::PackGameplay) {
        self.fare = g.fare;
        self.crash_cost = g.crash_cost;
        self.start_money = g.start_money;
        self.board_batch = g.board_batch;
        if let Some(c) = g.spbu_refill_cost {
            self.spbu_refill_cost = c;
        }
        dlog!(
            "[config] gameplay from pack: fare {}, crash {}, start {}, batch {}, spbu {}",
            self.fare,
            self.crash_cost,
            self.start_money,
            self.board_batch,
            self.spbu_refill_cost
        );
    }
}
