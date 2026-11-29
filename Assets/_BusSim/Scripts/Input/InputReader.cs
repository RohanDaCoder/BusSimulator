using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Keyboard/mouse + gamepad input for the bus. GameManager calls <see cref="Sample"/>
    /// once per frame before anything else; components then read the cached values.
    /// Edge-triggered buttons are consumed through the Consume* methods so presses are
    /// never applied twice.
    /// </summary>
    public sealed class InputReader
    {
        public float Steering { get; private set; }   // -1..1, positive = right
        public float Throttle { get; private set; }   // 0..1
        public float Brake { get; private set; }      // 0..1
        public bool Handbrake { get; private set; }
        public bool Horn { get; private set; }
        public bool CameraDrag { get; private set; }

        private bool mDoors, mCamera, mPause, mHints, mHeadlights, mReset;
        private bool mGearUp, mGearDown, mBlinkerLeft, mBlinkerRight;
        private float mCamYaw, mCamPitch, mCamZoom;

        public void Sample()
        {
            float keySteer = (Key(KeyCode.D) || Key(KeyCode.RightArrow) ? 1f : 0f)
                           - (Key(KeyCode.A) || Key(KeyCode.LeftArrow) ? 1f : 0f);
            Steering = Mathf.Clamp(Input.GetAxis("SteeringJoy") + keySteer, -1f, 1f);

            float joy = Input.GetAxis("PedalsJoy") * (GameConfig.Active.invertPedalsAxis ? -1f : 1f);
            float keyThrottle = Key(KeyCode.W) || Key(KeyCode.UpArrow) ? 1f : 0f;
            float keyBrake = Key(KeyCode.S) || Key(KeyCode.DownArrow) ? 1f : 0f;
            Throttle = Mathf.Clamp01(Mathf.Max(keyThrottle, Mathf.Max(0f, joy)));
            Brake = Mathf.Clamp01(Mathf.Max(keyBrake, Mathf.Max(0f, -joy)));

            Handbrake = Key(KeyCode.Space) || Key(KeyCode.JoystickButton0);
            Horn = Key(KeyCode.H) || Key(KeyCode.JoystickButton1);

            Latch(ref mDoors, Key(KeyCode.E) || Key(KeyCode.JoystickButton2));
            Latch(ref mCamera, Key(KeyCode.C) || Key(KeyCode.JoystickButton3));
            Latch(ref mPause, Key(KeyCode.Escape) || Key(KeyCode.JoystickButton7));
            Latch(ref mHints, Key(KeyCode.F1) || Key(KeyCode.JoystickButton6));
            Latch(ref mHeadlights, Key(KeyCode.F));
            Latch(ref mReset, Key(KeyCode.R));
            Latch(ref mGearUp, Key(KeyCode.RightBracket) || Key(KeyCode.JoystickButton5));
            Latch(ref mGearDown, Key(KeyCode.LeftBracket) || Key(KeyCode.JoystickButton4));
            Latch(ref mBlinkerLeft, Key(KeyCode.Comma));
            Latch(ref mBlinkerRight, Key(KeyCode.Period));

            CameraDrag = Input.GetMouseButton(1);
            if (CameraDrag)
            {
                mCamYaw += Input.GetAxis("Mouse X") * 4.5f;
                mCamPitch += Input.GetAxis("Mouse Y") * 2.5f;
            }
            mCamPitch = Mathf.Clamp(mCamPitch, -0.35f, 1.25f);
            mCamZoom += Input.mouseScrollDelta.y * 1.6f;
            mCamZoom = Mathf.Clamp(mCamZoom, -7f, 10f);
        }

        public bool ConsumeToggleDoors() { return Consume(ref mDoors); }
        public bool ConsumeToggleCamera() { return Consume(ref mCamera); }
        public bool ConsumePauseMenu() { return Consume(ref mPause); }
        public bool ConsumeToggleHints() { return Consume(ref mHints); }
        public bool ConsumeToggleHeadlights() { return Consume(ref mHeadlights); }
        public bool ConsumeResetBus() { return Consume(ref mReset); }
        public bool ConsumeGearUp() { return Consume(ref mGearUp); }
        public bool ConsumeGearDown() { return Consume(ref mGearDown); }
        public bool ConsumeBlinkerLeft() { return Consume(ref mBlinkerLeft); }
        public bool ConsumeBlinkerRight() { return Consume(ref mBlinkerRight); }

        /// <summary>Hand the accumulated camera mouse/scroll delta to the camera rig.</summary>
        public void TakeCameraDelta(out float yaw, out float pitch, out float zoom)
        {
            yaw = mCamYaw;
            pitch = mCamPitch;
            zoom = mCamZoom;
            mCamYaw = 0f;
            mCamPitch = 0f;
            mCamZoom = 0f;
        }

        private static bool Key(KeyCode code) { return Input.GetKey(code); }

        private static void Latch(ref bool state, bool heldNow)
        {
            if (heldNow) state = true;
        }

        private static bool Consume(ref bool state)
        {
            bool value = state;
            state = false;
            return value;
        }
    }
}
