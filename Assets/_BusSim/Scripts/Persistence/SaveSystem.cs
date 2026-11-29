using UnityEngine;

namespace BusSim
{
    /// <summary>Serializable player progress.</summary>
    [System.Serializable]
    public sealed class GameSave
    {
        public long moneyRp;
        public int day;
        public float fuelLiters;
        public int onboard;
        public int stationIndex;
        public float timeOfDay;
    }

    /// <summary>
    /// Saves/loads progress as JSON next to the game config in
    /// Application.persistentDataPath.
    /// </summary>
    public static class SaveSystem
    {
        private static string SavePath
        {
            get { return System.IO.Path.Combine(Application.persistentDataPath, "save.json"); }
        }

        public static GameSave Load()
        {
            try
            {
                if (!System.IO.File.Exists(SavePath)) return null;
                GameSave save = JsonUtility.FromJson<GameSave>(System.IO.File.ReadAllText(SavePath));
                return save;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BusSim] Could not read save.json: " + e.Message);
                return null;
            }
        }

        public static void Save(GameSave save)
        {
            try
            {
                System.IO.File.WriteAllText(SavePath, JsonUtility.ToJson(save, true));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BusSim] Could not write save.json: " + e.Message);
            }
        }
    }
}
