using UnityEngine;

namespace BusSim
{
    /// <summary>Pure fuel-burn math; tested in Tests/EditMode without a running scene.</summary>
    public static class FuelBurn
    {
        /// <summary>Diesel liters per hour for a 0..1 throttle and 0..1 speed norm.</summary>
        public static float LitersPerHour(float throttle01, float speedNorm01)
        {
            float t = Mathf.Clamp01(throttle01);
            float s = Mathf.Clamp01(speedNorm01);
            return 2.5f + 88f * t * (0.5f + 0.5f * s);
        }

        public static float LitersPerSecond(float throttle01, float speedNorm01)
        {
            return LitersPerHour(throttle01, speedNorm01) / 3600f;
        }
    }

    /// <summary>
    /// Fuel tank state: burns while driving, refills at the depot pump, warns when
    /// running low and cuts the engine when empty.
    /// </summary>
    public sealed class FuelSystem
    {
        private GameConfig mCfg;
        private float mLowToastAt = -10f;
        private bool mEmptyToasted;

        public float Liters { get; private set; }
        public float Fraction { get { return Mathf.Clamp01(Liters / mCfg.fuelTankLiters); } }
        public bool HasFuel { get { return Liters > 0.15f; } }
        public bool Full { get { return Liters >= mCfg.fuelTankLiters - 0.5f; } }

        public FuelSystem(GameConfig cfg, float startFraction)
        {
            mCfg = cfg;
            Liters = cfg.fuelTankLiters * Mathf.Clamp01(startFraction);
        }

        public void Tick(float dt, float throttle01, float speedNorm01)
        {
            Liters = Mathf.Max(0f, Liters - FuelBurn.LitersPerSecond(throttle01, speedNorm01) * dt);
            GameManager mgr = GameManager.Instance;
            if (mgr == null) return;
            if (HasFuel)
            {
                if (Fraction < 0.18f && Time.time - mLowToastAt > 30f)
                {
                    mLowToastAt = Time.time;
                    mgr.Toast(Loc.Get("toast.fuelLow"));
                }
            }
            else if (!mEmptyToasted)
            {
                mEmptyToasted = true;
                mgr.Toast(Loc.Get("toast.fuelEmpty"));
            }
        }

        /// <summary>Pump at the depot; returns the liters actually taken this tick.</summary>
        public float Pump(float dt, long moneyRp)
        {
            float room = mCfg.fuelTankLiters - Liters;
            float want = mCfg.fuelPumpLitersPerSecond * dt;
            float affordable = (float)moneyRp / mCfg.fuelPricePerLiterRp;
            float take = Mathf.Min(room, want, affordable);
            Liters += Mathf.Max(0f, take);
            return Mathf.Max(0f, take);
        }

        public void SetLiters(float liters)
        {
            Liters = Mathf.Clamp(liters, 0f, mCfg.fuelTankLiters);
            mEmptyToasted = Liters > 0.5f;
        }
    }
}
