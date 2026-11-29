using System;
using UnityEngine;

namespace BusSim
{
    /// <summary>Pure fare math; tested in Tests/EditMode.</summary>
    public static class FareCalculator
    {
        /// <summary>Fare for a trip segment in rupiah: base + per-km, clamped to the max.</summary>
        public static int FareFor(GameConfig cfg, float km)
        {
            float raw = cfg.fareBaseRp + cfg.farePerKmRp * Mathf.Max(0f, km);
            return Mathf.Clamp(Mathf.RoundToInt(raw), cfg.fareBaseRp, cfg.fareMaxRp);
        }
    }

    /// <summary>
    /// Money, onboard passengers and per-halt waiting counts. Mirrors the role of
    /// the original's fare/trip counters (BUSSIDPSInfo, BUSSIDPSCompletedTrip,
    /// BUSSID_lastFarePayment_ and friends).
    /// </summary>
    public sealed class PassengerEconomy
    {
        private GameConfig mCfg;

        public long MoneyRp { get; private set; }
        public int Onboard { get; private set; }
        public int[] Waiting;                    // per station index
        public long DayIncomeRp { get; private set; }
        public long DayFuelCostRp { get; private set; }

        /// <summary>Raised for each boarding passenger: (onboard now, fare in Rp).</summary>
        public event Action<int, int> PassengerBoarded;

        public PassengerEconomy(GameConfig cfg, System.Random rng, int stationCount)
        {
            mCfg = cfg;
            MoneyRp = cfg.startMoneyRp;
            Waiting = new int[stationCount];
            for (int i = 0; i < stationCount; i++) Waiting[i] = 3 + rng.Next(12);
        }

        /// <summary>How many passengers get off at this halt (up to about a third).</summary>
        public int TakeAlighting(System.Random rng)
        {
            if (Onboard <= 0) return 0;
            int max = Onboard / 3 + 1;
            return Mathf.Min(Onboard, rng.Next(max + 1));
        }

        public int Alight(int count)
        {
            count = Mathf.Min(count, Onboard);
            Onboard -= count;
            return count;
        }

        public bool TryBoard(float km, out int fareRp)
        {
            if (Onboard >= mCfg.busCapacity)
            {
                fareRp = 0;
                return false;
            }
            Onboard++;
            fareRp = FareCalculator.FareFor(mCfg, km);
            MoneyRp += fareRp;
            DayIncomeRp += fareRp;
            Action<int, int> handler = PassengerBoarded;
            if (handler != null) handler(Onboard, fareRp);
            return true;
        }

        public void ChargeFuel(long rp)
        {
            MoneyRp -= rp;
            if (MoneyRp < 0) MoneyRp = 0;
            DayFuelCostRp += rp;
        }

        public void RollDay()
        {
            DayIncomeRp = 0;
            DayFuelCostRp = 0;
        }

        public void SetState(long moneyRp, int onboard)
        {
            MoneyRp = moneyRp;
            Onboard = Mathf.Clamp(onboard, 0, mCfg.busCapacity);
        }
    }
}
