using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// All bus sounds, synthesized at startup (engine loop, horn, blinker tick,
    /// door hiss/thunk, fare ding) so the build needs no audio files.
    /// Replaces the role of the original BUSSIDVehicleAudio.
    /// </summary>
    public sealed class BusAudio
    {
        private const int Rate = 22050;

        private AudioSource mEngine;
        private AudioSource mHorn;
        private AudioSource mOneShot;
        private AudioClip mTick, mHiss, mDing, mThunk;

        public static BusAudio Build(GameObject busRoot)
        {
            BusAudio a = new BusAudio();
            a.mEngine = Source(busRoot, "EngineAudio", true, 0.35f, 0.7f);
            a.mHorn = Source(busRoot, "HornAudio", true, 0.75f, 1f);
            a.mOneShot = Source(busRoot, "OneShotAudio", false, 0.9f, 0.5f);

            a.mEngine.clip = MakeEngineLoop();
            a.mEngine.Play();
            a.mHorn.clip = MakeHornLoop();
            a.mTick = MakeTick();
            a.mHiss = MakeHiss();
            a.mDing = MakeDing();
            a.mThunk = MakeThunk();
            return a;
        }

        public void UpdateEngine(float rpmNorm01, float throttle01)
        {
            mEngine.pitch = 0.55f + 1.75f * Mathf.Clamp01(rpmNorm01);
            mEngine.volume = 0.3f + 0.35f * Mathf.Clamp01(throttle01);
        }

        public void SetHorn(bool on)
        {
            if (on) { if (!mHorn.isPlaying) mHorn.Play(); }
            else if (mHorn.isPlaying) mHorn.Stop();
        }

        public void BlinkerTick() { mOneShot.PlayOneShot(mTick, 0.7f); }
        public void DoorHiss() { mOneShot.PlayOneShot(mHiss, 0.8f); }
        public void DoorThunk() { mOneShot.PlayOneShot(mThunk, 0.9f); }
        public void FareDing() { mOneShot.PlayOneShot(mDing, 0.8f); }

        private static AudioSource Source(GameObject root, string name, bool loop, float volume, float spatial)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.loop = loop;
            src.volume = volume;
            src.playOnAwake = false;
            src.spatialBlend = spatial;
            return src;
        }

        // ---- synthesis helpers -------------------------------------------------

        /// <summary>Create a mono clip and fill it with generator(timeSeconds).</summary>
        private static AudioClip Clip(string name, float seconds, System.Func<double, float> gen)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            float[] data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(gen((double)i / Rate), -1f, 1f);
            AudioClip clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static float Sin(double t, double freq)
        {
            return (float)System.Math.Sin(2.0 * System.Math.PI * freq * t);
        }

        /// <summary>Snap a frequency so it completes whole cycles over the loop length.</summary>
        private static double Locked(double freq, double seconds)
        {
            return System.Math.Round(freq * seconds) / seconds;
        }

        private static float PseudoNoise(double t)
        {
            return (float)(System.Math.Sin(t * 12345.678) * System.Math.Sin(t * 456.789));
        }

        private static AudioClip MakeEngineLoop()
        {
            const double len = 1.4;
            double f1 = Locked(46.0, len);
            double f2 = f1 * 2.0;
            double f4 = f1 * 4.0;
            return Clip("EngineLoop", (float)len, t =>
            {
                float s = 0.5f * Sin(t, f1)
                        + 0.25f * Sin(t, f2 + 0.4)
                        + 0.12f * Sin(t, f4)
                        + 0.06f * PseudoNoise(t);
                return s;
            });
        }

        private static AudioClip MakeHornLoop()
        {
            const double len = 0.6;
            double fLow = Locked(349.2, len);
            double fHigh = Locked(440.0, len);
            return Clip("HornLoop", (float)len, t =>
            {
                float s = 0.45f * Sin(t, fLow) + 0.3f * Sin(t, fLow * 2.0)
                        + 0.4f * Sin(t, fHigh) + 0.15f * Sin(t, fHigh * 2.0);
                return s * 0.9f;
            });
        }

        private static AudioClip MakeTick()
        {
            return Clip("BlinkerTick", 0.05f, t =>
            {
                float env = (float)System.Math.Exp(-t * 90.0);
                return (Sin(t, 2200.0) * 0.9f + PseudoNoise(t) * 0.4f) * env;
            });
        }

        private static AudioClip MakeHiss()
        {
            return Clip("DoorHiss", 0.85f, t =>
            {
                double attack = System.Math.Min(1.0, t / 0.05);
                double decay = System.Math.Exp(-(t - 0.05) * 2.4);
                return (float)(PseudoNoise(t) * 0.5 * attack * decay);
            });
        }

        private static AudioClip MakeDing()
        {
            return Clip("FareDing", 0.4f, t =>
            {
                float a = Sin(t, 1318.0) * (float)System.Math.Exp(-t * 7.0) * 0.6f;
                float b = Sin(t, 1976.0) * (float)System.Math.Exp(-t * 10.0) * 0.25f;
                return a + b;
            });
        }

        private static AudioClip MakeThunk()
        {
            return Clip("DoorThunk", 0.22f, t =>
            {
                float a = Sin(t, 68.0) * (float)System.Math.Exp(-t * 22.0) * 0.9f;
                float b = Sin(t, 900.0) * (float)System.Math.Exp(-t * 60.0) * 0.2f;
                return a + b;
            });
        }
    }
}
