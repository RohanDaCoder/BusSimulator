using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Central tuning table for the port. A JSON copy can be placed next to the save
    /// file (Application.persistentDataPath/game-config.json) to override any default
    /// without touching code; the file is written the first time you run the game.
    /// </summary>
    [System.Serializable]
    public sealed class GameConfig
    {
        // ---- Vehicle ----
        public float busMassKg = 11500f;
        public float maxSteerAngle = 38f;
        public float steerSpeedDegPerSec = 110f;
        public float maxBrakeTorqueNm = 26000f;
        public float handbrakeTorqueNm = 15000f;
        public float maxSpeedKmh = 92f;
        public float wheelRadius = 0.52f;

        // ---- Economy ----
        public int startMoneyRp = 500000;
        public int fareBaseRp = 2500;
        public int farePerKmRp = 260;
        public int fareMaxRp = 8000;
        public int busCapacity = 40;

        // ---- Fuel ----
        public float fuelTankLiters = 160f;
        public float fuelStartFraction = 0.65f;
        public float fuelPricePerLiterRp = 6650f;
        public float fuelPumpLitersPerSecond = 22f;

        // ---- Route / world ----
        public int stationCount = 8;
        public float trackHalfLengthX = 240f;
        public float trackHalfWidthZ = 150f;
        public float trackCornerRadius = 60f;
        public float roadHalfWidth = 4f;

        // ---- Time / presentation ----
        public float dayStartHour = 6.5f;
        public float dayLengthRealMinutes = 24f;
        public string language = "en";   // "en" or "id"
        public bool invertPedalsAxis = false;

        public static GameConfig Active { get; private set; } = new GameConfig();

        private static string ConfigPath
        {
            get { return System.IO.Path.Combine(Application.persistentDataPath, "game-config.json"); }
        }

        public static GameConfig LoadOrDefault()
        {
            GameConfig cfg = new GameConfig();
            try
            {
                if (System.IO.File.Exists(ConfigPath))
                {
                    GameConfig loaded = JsonUtility.FromJson<GameConfig>(System.IO.File.ReadAllText(ConfigPath));
                    if (loaded != null) cfg = loaded;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BusSim] Could not read game-config.json, using defaults: " + e.Message);
            }
            Active = cfg;
            return cfg;
        }

        public void Save()
        {
            try
            {
                System.IO.File.WriteAllText(ConfigPath, JsonUtility.ToJson(this, true));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BusSim] Could not save game-config.json: " + e.Message);
            }
        }
    }
}
