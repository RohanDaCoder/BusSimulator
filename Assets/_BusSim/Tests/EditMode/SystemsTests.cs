using NUnit.Framework;
using UnityEngine;

namespace BusSim.Tests
{
    public class FareCalculatorTests
    {
        private GameConfig cfg;

        [SetUp]
        public void Setup()
        {
            cfg = new GameConfig();
        }

        [Test]
        public void MinimumFareIsTheBaseFare()
        {
            Assert.AreEqual(cfg.fareBaseRp, FareCalculator.FareFor(cfg, 0f));
        }

        [Test]
        public void FareGrowsWithDistance()
        {
            int shortTrip = FareCalculator.FareFor(cfg, 0.5f);
            int longTrip = FareCalculator.FareFor(cfg, 4f);
            Assert.Greater(longTrip, shortTrip);
        }

        [Test]
        public void FareIsCappedAtMaximum()
        {
            Assert.LessOrEqual(FareCalculator.FareFor(cfg, 50f), cfg.fareMaxRp);
            Assert.AreEqual(cfg.fareMaxRp, FareCalculator.FareFor(cfg, 100f));
        }

        [Test]
        public void NegativeDistancePaysBaseFare()
        {
            Assert.AreEqual(cfg.fareBaseRp, FareCalculator.FareFor(cfg, -3f));
        }
    }

    public class DrivetrainTests
    {
        [Test]
        public void NeutralGivesNoTorque()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(BusDrivetrain.NeutralGear);
            Assert.AreEqual(0f, d.Evaluate(1f, 500f), 1f);
        }

        [Test]
        public void ReverseGearPushesBackwards()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(BusDrivetrain.ReverseGear);
            Assert.Less(d.Evaluate(1f, 0f), 0f);
        }

        [Test]
        public void ForwardGearPushesForward()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(1);
            Assert.Greater(d.Evaluate(1f, 0f), 0f);
        }

        [Test]
        public void EngineBrakingWhenCoasting()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(1);
            d.Evaluate(0f, 200f);
            Assert.Less(d.CrankTorqueNm(0f), 0f);
        }

        [Test]
        public void RpmStaysInsideLimits()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(1);
            d.Evaluate(1f, 100000f);
            Assert.LessOrEqual(d.EngineRpm, BusDrivetrain.MaxRpm);
            Assert.GreaterOrEqual(d.EngineRpm, BusDrivetrain.IdleRpm);
        }

        [Test]
        public void AutoGearboxUpshiftsAtSpeed()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(1);
            float wheelRpm = BusDrivetrain.UpshiftRpm / (4.63f * BusDrivetrain.FinalDrive) + 5f;
            d.Evaluate(1f, wheelRpm);
            Assert.Greater(d.Gear, 1);
        }

        [Test]
        public void GovernorCutsTorqueAtRedline()
        {
            BusDrivetrain d = new BusDrivetrain();
            d.ShiftTo(1);
            d.Evaluate(1f, 100000f); // pins rpm at MaxRpm
            Assert.AreEqual(0f, d.CrankTorqueNm(1f), 0.001f);
        }

        [Test]
        public void CurveFactorPeaksAtTorqueRpm()
        {
            Assert.AreEqual(1f, BusDrivetrain.CurveFactor(BusDrivetrain.PeakTorqueRpm), 0.001f);
            Assert.Less(BusDrivetrain.CurveFactor(BusDrivetrain.IdleRpm), 1f);
            Assert.Less(BusDrivetrain.CurveFactor(BusDrivetrain.MaxRpm), 1f);
        }
    }

    public class FuelBurnTests
    {
        [Test]
        public void IdlesAtTwoAndAHalfLitersPerHour()
        {
            Assert.AreEqual(2.5f, FuelBurn.LitersPerHour(0f, 0f), 0.001f);
        }

        [Test]
        public void BurnsMoreWithMoreThrottle()
        {
            Assert.Greater(FuelBurn.LitersPerHour(1f, 0.5f), FuelBurn.LitersPerHour(0.3f, 0.5f));
        }

        [Test]
        public void StaysBelowHundredLitersPerHour()
        {
            Assert.Less(FuelBurn.LitersPerHour(1f, 1f), 100f);
        }
    }

    public class FormatTests
    {
        [Test]
        public void RupiahGroupsWithDots()
        {
            Assert.AreEqual("Rp 0", Fmt.Rupiah(0));
            Assert.AreEqual("Rp 500.000", Fmt.Rupiah(500000));
            Assert.AreEqual("Rp 1.234.567", Fmt.Rupiah(1234567));
            Assert.AreEqual("-Rp 2.500", Fmt.Rupiah(-2500));
        }

        [Test]
        public void ClockFormatsHours()
        {
            Assert.AreEqual("06:30", Fmt.Clock(6.5f));
            Assert.AreEqual("13:45", Fmt.Clock(13.75f));
            Assert.AreEqual("00:00", Fmt.Clock(24f));
            Assert.AreEqual("00:30", Fmt.Clock(24.5f));
        }

        [Test]
        public void MetersSwitchToKilometers()
        {
            Assert.AreEqual("480 m", Fmt.Meters(480f));
            Assert.AreEqual("1.4 km", Fmt.Meters(1400f));
        }
    }

    public class SaveRoundtripTests
    {
        [Test]
        public void SaveSurvivesJsonRoundtrip()
        {
            GameSave save = new GameSave
            {
                moneyRp = 987654,
                day = 3,
                fuelLiters = 42.5f,
                onboard = 12,
                stationIndex = 4,
                timeOfDay = 9.25f,
            };
            string json = JsonUtility.ToJson(save);
            GameSave loaded = JsonUtility.FromJson<GameSave>(json);
            Assert.AreEqual(987654, loaded.moneyRp);
            Assert.AreEqual(3, loaded.day);
            Assert.AreEqual(42.5f, loaded.fuelLiters, 0.001f);
            Assert.AreEqual(12, loaded.onboard);
            Assert.AreEqual(4, loaded.stationIndex);
            Assert.AreEqual(9.25f, loaded.timeOfDay, 0.001f);
        }
    }
}
