using UnityEngine;

namespace BusSim
{
    public enum CameraMode { Chase, Driver, Front }

    /// <summary>
    /// Chase / driver / bumper camera for the bus. C cycles the three modes; while
    /// in chase mode the right mouse button orbits and the scroll wheel zooms.
    /// Role of the original BUSSIDVehicleCameraController.
    /// </summary>
    public sealed class ChaseCameraController : MonoBehaviour
    {
        private Transform mBus;
        private BusController mBusCtrl;
        private Camera mCam;
        private InputReader mInput;
        private CameraMode mMode = CameraMode.Chase;

        private float mOrbitYaw;
        private float mOrbitPitch = 0.28f;
        private float mDistance = 12.5f;
        private const float BaseFov = 57f;

        public CameraMode Mode { get { return mMode; } }

        public void Init(Transform bus, BusController busCtrl, Camera cam, InputReader input)
        {
            mBus = bus;
            mBusCtrl = busCtrl;
            mCam = cam;
            mInput = input;
            mCam.backgroundColor = new Color(0.55f, 0.71f, 0.95f);
        }

        private void Update()
        {
            if (mInput == null || mBus == null) return;

            if (mInput.ConsumeToggleCamera())
            {
                mMode = (CameraMode)(((int)mMode + 1) % 3);
                mOrbitYaw = 0f;
                mOrbitPitch = 0.28f;
            }

            float yaw, pitch, zoom;
            mInput.TakeCameraDelta(out yaw, out pitch, out zoom);

            if (mMode == CameraMode.Chase)
            {
                mOrbitYaw += yaw;
                mOrbitPitch = Mathf.Clamp(mOrbitPitch + pitch, -0.2f, 1.15f);
                mDistance = Mathf.Clamp(mDistance - zoom, 6.5f, 22f);
                if (!mInput.CameraDrag && mBusCtrl.SpeedKmh > 8f)
                {
                    float k = 1f - Mathf.Exp(-2.5f * Time.deltaTime);
                    mOrbitYaw = Mathf.Lerp(mOrbitYaw, 0f, k);
                    mOrbitPitch = Mathf.Lerp(mOrbitPitch, 0.28f, k);
                }
                ApplyChase();
            }
            else if (mMode == CameraMode.Driver)
            {
                Transform eye = mBusCtrl.DriverEye;
                if (eye != null)
                {
                    mCam.transform.position = eye.position;
                    mCam.transform.rotation = eye.rotation;
                }
                mCam.fieldOfView = BaseFov - 7f;
            }
            else
            {
                mCam.transform.position = mBus.TransformPoint(new Vector3(0f, 1.35f, 6.7f));
                mCam.transform.rotation = Quaternion.LookRotation(mBus.forward - Vector3.up * 0.05f, Vector3.up);
                mCam.fieldOfView = BaseFov + 4f;
            }
        }

        private void ApplyChase()
        {
            float dist = mDistance * Mathf.Cos(mOrbitPitch);
            float height = 3.2f + mDistance * Mathf.Sin(mOrbitPitch);
            Vector3 dir = Quaternion.AngleAxis(mOrbitYaw, Vector3.up) * (-mBus.forward);
            Vector3 desired = mBus.position + dir * dist + Vector3.up * height;

            float k = 1f - Mathf.Exp(-4.5f * Time.deltaTime);
            mCam.transform.position = Vector3.Lerp(mCam.transform.position, desired, k);

            Vector3 look = mBus.position + Vector3.up * 2.1f + mBus.forward * 3.5f;
            Quaternion targetRot = Quaternion.LookRotation(look - mCam.transform.position, Vector3.up);
            mCam.transform.rotation = Quaternion.Slerp(mCam.transform.rotation, targetRot, 1f - Mathf.Exp(-6f * Time.deltaTime));

            mCam.fieldOfView = BaseFov + Mathf.Clamp(mBusCtrl.SpeedKmh * 0.16f, 0f, 9f);
        }
    }
}
