using UnityEngine;
using UnityEngine.Rendering;

namespace BusSim
{
    /// <summary>
    /// 24-hour day/night cycle: sun angle and color, ambient light, sky tint and
    /// automatic headlights. One full day lasts GameConfig.dayLengthRealMinutes.
    /// </summary>
    public sealed class DayNightCycle : MonoBehaviour
    {
        private Light mSun;
        private BusController mBus;
        private GameConfig mCfg;
        private Camera mCam;
        private bool mAutoLights;

        public float Hour { get; private set; }

        public void SetHour(float hour)
        {
            Hour = ((hour % 24f) + 24f) % 24f;
        }

        public void Init(GameConfig cfg, BusController bus, Light sun, Camera cam)
        {
            mCfg = cfg;
            mBus = bus;
            mSun = sun;
            mCam = cam;
            Hour = cfg.dayStartHour;
        }

        private void Update()
        {
            if (mCfg == null || mBus == null) return;
            Hour = (Hour + Time.deltaTime * 24f / (mCfg.dayLengthRealMinutes * 60f)) % 24f;

            float dayProgress = Mathf.Clamp01((Hour - 6f) / 12f);  // 0 at 06:00, 1 at 18:00
            float alt = Mathf.Sin(dayProgress * Mathf.PI) * 62f;   // sun elevation in degrees
            float dayness = Mathf.Clamp01(alt / 28f);

            mSun.transform.rotation = Quaternion.Euler(alt, 205f, 0f);
            mSun.intensity = 0.06f + 1.15f * dayness;
            mSun.color = Color.Lerp(new Color(1f, 0.55f, 0.32f), new Color(1f, 0.97f, 0.9f), dayness);
            mSun.enabled = alt > -6f;

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.Lerp(new Color(0.13f, 0.14f, 0.19f), new Color(0.62f, 0.6f, 0.56f), dayness);

            Color night = new Color(0.015f, 0.02f, 0.055f);
            Color dusk = new Color(0.85f, 0.45f, 0.25f);
            Color day = new Color(0.55f, 0.71f, 0.95f);
            Color sky = Color.Lerp(night, day, dayness);
            float duskMix = Mathf.Clamp01(1f - Mathf.Abs(alt) / 14f) * 0.55f;
            mCam.backgroundColor = Color.Lerp(sky, dusk, duskMix);

            bool dark = alt < 8f;
            if (dark != mAutoLights)
            {
                mAutoLights = dark;
                mBus.SetHeadlights(dark);
            }
        }
    }
}
