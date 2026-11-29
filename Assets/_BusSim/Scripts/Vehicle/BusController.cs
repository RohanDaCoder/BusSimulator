using UnityEngine;

namespace BusSim
{
    /// <summary>Shared geometry of the procedural bus; physics and visuals use the same table.</summary>
    public static class BusLayout
    {
        public const float WheelRadius = 0.52f;

        // order: front-left, front-right, mid-left, mid-right, rear-left, rear-right
        public static readonly Vector3[] Wheels =
        {
            new Vector3(-1.05f, 0.52f,  3.85f),
            new Vector3( 1.05f, 0.52f,  3.85f),
            new Vector3(-1.05f, 0.52f, -2.55f),
            new Vector3( 1.05f, 0.52f, -2.55f),
            new Vector3(-1.05f, 0.52f, -3.75f),
            new Vector3( 1.05f, 0.52f, -3.75f),
        };
        public const int DrivenWheelFirst = 2; // wheels 2..5 are driven
    }

    /// <summary>
    /// The player bus: rigidbody + six wheel colliders with arcade bus physics, an
    /// automatic gearbox (with manual override), sliding doors with a driving
    /// interlock, lights and blinkers. Mirrors the role of the original game's
    /// BUSSIDEVPCarController / BUSSIDVehicleAudio / BUSSIDVehicleStandardInput
    /// in one native component.
    /// </summary>
    public sealed class BusController : MonoBehaviour
    {
        public float SpeedKmh { get; private set; }
        public float SpeedMs { get; private set; }
        public float CurrentThrottle { get; private set; }
        public float EngineRpm { get { return mDrive.EngineRpm; } }
        public float EngineRpmNorm
        {
            get { return Mathf.Clamp01((mDrive.EngineRpm - BusDrivetrain.IdleRpm) / (BusDrivetrain.MaxRpm - BusDrivetrain.IdleRpm)); }
        }
        public string GearLabel { get { return mDrive.GearLabel; } }
        public bool DoorsOpen { get { return mDoorT > 0.02f; } }
        public bool BlinkerLeft { get; private set; }
        public bool BlinkerRight { get; private set; }
        public Transform DriverEye { get { return mVisual.DriverEye; } }

        private GameConfig mCfg;
        private InputReader mInput;
        private FuelSystem mFuel;
        private Rigidbody mRb;
        private WheelCollider[] mWheels = new WheelCollider[6];
        private BusDrivetrain mDrive = new BusDrivetrain();
        private BusVisual mVisual;
        private BusAudio mAudio;

        private float mSteer;
        private float mDoorT;               // 0 closed .. 1 open
        private float mDoorTarget;
        private bool mHeadlights;
        private float mBlinkLast = -10f;
        private float mInterlockToastAt = -10f;

        public void Init(GameConfig cfg, InputReader input, FuelSystem fuel)
        {
            mCfg = cfg;
            mInput = input;
            mFuel = fuel;

            mRb = gameObject.AddComponent<Rigidbody>();
            mRb.mass = mCfg.busMassKg;
            mRb.drag = 0.04f;
            mRb.angularDrag = 0.6f;
            mRb.interpolation = RigidbodyInterpolation.Interpolate;
            mRb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            mRb.centerOfMass = new Vector3(0f, -0.35f, 0.4f);

            BoxCollider body = gameObject.AddComponent<BoxCollider>();
            body.center = new Vector3(0f, 2.05f, 0.25f);
            body.size = new Vector3(2.42f, 2.1f, 11.3f);

            for (int i = 0; i < mWheels.Length; i++) mWheels[i] = CreateWheel(i);

            mVisual = BusVisual.Build(gameObject);
            mAudio = BusAudio.Build(gameObject);
        }

        private WheelCollider CreateWheel(int index)
        {
            GameObject go = new GameObject("Wheel" + index);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = BusLayout.Wheels[index];

            WheelCollider wc = go.AddComponent<WheelCollider>();
            wc.mass = 55f;
            wc.radius = BusLayout.WheelRadius;
            wc.suspensionDistance = 0.22f;
            wc.forceAppPointDistance = 0.05f;

            JointSpring spring = wc.suspensionSpring;
            spring.spring = 150000f;
            spring.damper = 9000f;
            spring.targetPosition = 0.5f;
            wc.suspensionSpring = spring;

            WheelFrictionCurve forward = wc.forwardFriction;
            forward.extremumSlip = 0.3f;
            forward.extremumValue = 1f;
            forward.asymptoteSlip = 1.2f;
            forward.asymptoteValue = 0.8f;
            forward.stiffness = 1.9f;
            wc.forwardFriction = forward;

            WheelFrictionCurve sideways = wc.sidewaysFriction;
            sideways.extremumSlip = 0.25f;
            sideways.extremumValue = 1f;
            sideways.asymptoteSlip = 1.1f;
            sideways.asymptoteValue = 0.75f;
            sideways.stiffness = 1.25f;
            wc.sidewaysFriction = sideways;
            return wc;
        }

        private void FixedUpdate()
        {
            if (mInput == null || mFuel == null) return;
            SpeedMs = mRb.velocity.magnitude;
            SpeedKmh = SpeedMs * 3.6f;
            CurrentThrottle = mInput.Throttle;

            // Automatic gearbox also handles stopping -> reverse, like the touch game.
            if (SpeedKmh < 1.5f && mDrive.AutoGearbox)
            {
                if (mInput.Brake > 0.4f && mDrive.Gear != BusDrivetrain.ReverseGear)
                    mDrive.ShiftTo(BusDrivetrain.ReverseGear);
                else if (mInput.Throttle > 0.1f && mDrive.Gear == BusDrivetrain.ReverseGear)
                    mDrive.ShiftTo(1);
            }
            // Manual mode still nudges out of reverse when accelerating from standstill.
            if (!mDrive.AutoGearbox && mDrive.Gear == BusDrivetrain.ReverseGear
                && mInput.Throttle > 0.5f && SpeedKmh < 1f)
                mDrive.ShiftTo(1);

            float driveIn = mInput.Throttle;
            float brakeIn = mInput.Brake;
            if (mDrive.Gear == BusDrivetrain.ReverseGear)
            {
                driveIn = mInput.Brake;    // in reverse, the brake pedal drives backwards
                brakeIn = mInput.Throttle;
            }

            // Doors interlock: no driving with open doors (classic BUSSID rule).
            if (mDoorT > 0.02f)
            {
                driveIn = 0f;
                brakeIn = Mathf.Max(brakeIn, 0.45f);
                if (mInput.Throttle > 0.2f && Time.time - mInterlockToastAt > 3f)
                {
                    mInterlockToastAt = Time.time;
                    Toast(Loc.Get("toast.doorsInterlock"));
                }
            }

            if (!mFuel.HasFuel)
            {
                driveIn = 0f;
                brakeIn = Mathf.Max(brakeIn, 0.3f);
            }

            if (SpeedKmh > mCfg.maxSpeedKmh && driveIn > 0f) driveIn = 0f;

            // Engine + brakes
            float drivenRpm = 0f;
            for (int i = BusLayout.DrivenWheelFirst; i < mWheels.Length; i++)
                drivenRpm += Mathf.Abs(mWheels[i].rpm);
            drivenRpm /= (mWheels.Length - BusLayout.DrivenWheelFirst);

            float wheelTorque = mDrive.Evaluate(driveIn, drivenRpm);
            float perDriven = wheelTorque / (mWheels.Length - BusLayout.DrivenWheelFirst);

            float speedFactor = 1f / (1f + (SpeedKmh / 24f) * (SpeedKmh / 24f));
            float steerTarget = mInput.Steering * mCfg.maxSteerAngle * speedFactor;
            mSteer = Mathf.MoveTowards(mSteer, steerTarget, mCfg.steerSpeedDegPerSec * Time.fixedDeltaTime);
            mWheels[0].steerAngle = mSteer;
            mWheels[1].steerAngle = mSteer;

            float brakeTotal = brakeIn * mCfg.maxBrakeTorqueNm;
            float handbrake = mInput.Handbrake ? mCfg.handbrakeTorqueNm / 4f : 0f;
            for (int i = 0; i < mWheels.Length; i++)
            {
                mWheels[i].motorTorque = 0f;
                mWheels[i].brakeTorque = (i < 2) ? brakeTotal * 0.6f / 2f
                                                  : brakeTotal * 0.4f / 4f + handbrake;
            }
            for (int i = BusLayout.DrivenWheelFirst; i < mWheels.Length; i++)
                mWheels[i].motorTorque = perDriven;
        }

        private void Update()
        {
            if (mInput == null || mVisual == null) return;
            for (int i = 0; i < mWheels.Length; i++)
            {
                Vector3 pos;
                Quaternion rot;
                mWheels[i].GetWorldPose(out pos, out rot);
                mVisual.SyncWheel(i, pos, rot);
            }

            if (mInput.ConsumeToggleDoors()) ToggleDoors();
            UpdateDoors();

            if (mInput.ConsumeGearUp())
            {
                mDrive.AutoGearbox = false;
                mDrive.ShiftBy(1);
                Toast(Loc.Get("toast.manualGear", mDrive.GearLabel));
            }
            if (mInput.ConsumeGearDown())
            {
                mDrive.AutoGearbox = false;
                mDrive.ShiftBy(-1);
                Toast(Loc.Get("toast.manualGear", mDrive.GearLabel));
            }

            if (mInput.ConsumeBlinkerLeft())
            {
                BlinkerLeft = !BlinkerLeft;
                if (BlinkerLeft) BlinkerRight = false;
            }
            if (mInput.ConsumeBlinkerRight())
            {
                BlinkerRight = !BlinkerRight;
                if (BlinkerRight) BlinkerLeft = false;
            }
            bool blinkOn = (Time.time % 0.9f) < 0.45f;
            if ((BlinkerLeft || BlinkerRight) && Time.time - mBlinkLast > 0.9f)
            {
                mBlinkLast = Time.time;
                mAudio.BlinkerTick();
            }
            mVisual.SetBlinkers(BlinkerLeft, BlinkerRight, blinkOn);

            mAudio.SetHorn(mInput.Horn);
            mAudio.UpdateEngine(EngineRpmNorm, mInput.Throttle);

            if (mInput.ConsumeToggleHeadlights()) SetHeadlights(!mHeadlights);
        }

        private void UpdateDoors()
        {
            float before = mDoorT;
            mDoorT = Mathf.MoveTowards(mDoorT, mDoorTarget, Time.deltaTime / 1.4f);
            if (before > 0f && mDoorT <= 0f) mAudio.DoorThunk();
            mVisual.UpdateDoors(mDoorT);
        }

        public void ToggleDoors()
        {
            mDoorTarget = (mDoorTarget > 0.5f) ? 0f : 1f;
            mAudio.DoorHiss();
        }

        public void CloseDoors()
        {
            if (mDoorTarget > 0.5f) ToggleDoors();
        }

        public void SetHeadlights(bool on)
        {
            mHeadlights = on;
            mVisual.SetHeadlights(on);
        }

        public void ResetBus(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            mRb.velocity = Vector3.zero;
            mRb.angularVelocity = Vector3.zero;
            mDoorTarget = 0f;
            mSteer = 0f;
        }

        public void FareDing()
        {
            mAudio.FareDing();
        }

        private static void Toast(string message)
        {
            GameManager mgr = GameManager.Instance;
            if (mgr != null) mgr.Toast(message);
        }
    }
}
