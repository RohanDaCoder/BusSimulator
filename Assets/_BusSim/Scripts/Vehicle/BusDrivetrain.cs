using System;
using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Engine + gearbox model used by BusController. This is pure logic without any
    /// MonoBehaviour, so the exact same numbers run in the game and in the EditMode
    /// tests. Gear numbering: -1 = reverse, 0 = neutral, 1..5 = forward.
    /// </summary>
    public sealed class BusDrivetrain
    {
        public const int ReverseGear = -1;
        public const int NeutralGear = 0;

        public static readonly float[] ForwardGearRatios = { 4.63f, 2.43f, 1.42f, 0.95f, 0.72f };
        public const float ReverseRatio = 4.74f;
        public const float FinalDrive = 4.62f;
        public const float Efficiency = 0.92f;

        public const float IdleRpm = 700f;
        public const float MaxRpm = 2600f;
        public const float PeakTorqueRpm = 1450f;
        public const float PeakTorqueNm = 520f;
        public const float EngineBrakingNm = 55f;

        public const float UpshiftRpm = 2050f;
        public const float DownshiftRpm = 1150f;

        public int Gear { get; private set; } = 1;
        public float EngineRpm { get; private set; } = IdleRpm;
        public bool AutoGearbox { get; set; } = true;

        public event Action<int> GearChanged;

        public string GearLabel
        {
            get
            {
                if (Gear == ReverseGear) return "R";
                if (Gear == NeutralGear) return "N";
                return "D" + Gear;
            }
        }

        public void ShiftTo(int gear)
        {
            int clamped = Mathf.Clamp(gear, ReverseGear, ForwardGearRatios.Length);
            if (clamped == Gear) return;
            Gear = clamped;
            Action<int> handler = GearChanged;
            if (handler != null) handler(Gear);
        }

        /// <summary>Manual nudge with [ / ] or LB/RB while the automatic gearbox is off.</summary>
        public void ShiftBy(int delta)
        {
            ShiftTo(Gear + delta);
        }

        /// <summary>Rpm the engine runs at for the given absolute wheel rpm.</summary>
        public float RpmFromWheelRpm(float wheelRpmAbs)
        {
            return wheelRpmAbs * GearRatioAbs() * FinalDrive;
        }

        /// <summary>Torque-curve factor in 0.55..1 for an rpm; 1 at the torque peak.</summary>
        public static float CurveFactor(float rpm)
        {
            if (rpm <= PeakTorqueRpm)
                return Mathf.Lerp(0.65f, 1f, Mathf.InverseLerp(IdleRpm, PeakTorqueRpm, rpm));
            return Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(PeakTorqueRpm, MaxRpm, rpm));
        }

        /// <summary>Net crank torque in Nm; negative = engine braking, 0 at the governor.</summary>
        public float CrankTorqueNm(float throttle01)
        {
            float t = Mathf.Clamp01(throttle01);
            if (t <= 0f) return -EngineBrakingNm * (EngineRpm / MaxRpm);
            if (EngineRpm >= MaxRpm - 10f) return 0f;
            return PeakTorqueNm * t * CurveFactor(EngineRpm);
        }

        /// <summary>
        /// Advance the model one step and return total torque (Nm) for the driven wheels.
        /// Negative torque pushes the bus backwards.
        /// </summary>
        public float Evaluate(float throttle01, float drivenWheelRpmAbs)
        {
            EngineRpm = Mathf.Clamp(RpmFromWheelRpm(drivenWheelRpmAbs), IdleRpm, MaxRpm);
            if (AutoGearbox) AutoShift(throttle01);

            float crank = CrankTorqueNm(throttle01);
            float torque = crank * GearRatioAbs() * FinalDrive * Efficiency;
            if (Gear == ReverseGear) torque = -torque;
            return torque;
        }

        private void AutoShift(float throttle)
        {
            if (Gear <= NeutralGear) return;
            if (EngineRpm > UpshiftRpm && Gear < ForwardGearRatios.Length && throttle > 0.15f) ShiftTo(Gear + 1);
            else if (EngineRpm < DownshiftRpm && Gear > 1) ShiftTo(Gear - 1);
        }

        private float GearRatioAbs()
        {
            if (Gear == ReverseGear) return ReverseRatio;
            if (Gear == NeutralGear) return 0f;
            return ForwardGearRatios[Gear - 1];
        }
    }
}
