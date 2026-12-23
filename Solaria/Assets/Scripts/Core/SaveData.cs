using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Solaria
{
    [Serializable] public class VehicleState { public int kind; public Vector3 position; public float yaw; }

    [Serializable]
    public class SaveData
    {
        public bool creative;
        public Vector3 position;
        public float yaw, health = 100, hunger = 100, hour = 10;
        public Inventory inventory = new Inventory();
        public List<long> removedPlants = new List<long>();
        public List<int> destroyed = new List<int>();
        public List<int> openedChests = new List<int>();
        public List<VehicleState> vehicles = new List<VehicleState>();

        static string Json => Path.Combine(Application.persistentDataPath, "partie.json");
        public static string EditsPath => Path.Combine(Application.persistentDataPath, "terrain.bin");

        public static bool Exists => File.Exists(Json);

        public static SaveData Load()
        {
            try { return Exists ? JsonUtility.FromJson<SaveData>(File.ReadAllText(Json)) : null; }
            catch (Exception e) { Debug.LogException(e); return null; }
        }

        public void Write()
        {
            File.WriteAllText(Json + ".tmp", JsonUtility.ToJson(this));
            if (File.Exists(Json)) File.Delete(Json);
            File.Move(Json + ".tmp", Json);
        }

        public static void Delete()
        {
            if (File.Exists(Json)) File.Delete(Json);
            if (File.Exists(EditsPath)) File.Delete(EditsPath);
        }
    }
}
