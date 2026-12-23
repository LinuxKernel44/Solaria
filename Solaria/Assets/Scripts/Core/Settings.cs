using UnityEngine;

namespace Solaria
{
    public enum Preset { Low, Quality, Smooth, Max }

    /// <summary>Réglages graphiques et de confort, gardés entre deux parties.</summary>
    public static class Settings
    {
        public static Preset Preset = Preset.Quality;
        public static int FpsLimit = 60;                  // 0 = aucune limite (fréquence de l'écran)
        public static float Sensitivity = 1f, Volume = .8f;
        public static bool InvertY;

        public static readonly string[] PresetNames = { "Léger", "Qualité", "Fluide 120", "Maximum" };

        public static void Load()
        {
            if (!PlayerPrefs.HasKey("preset"))
            {
                // puce graphique des 8 Gen 3 / 8 Elite : on démarre en Qualité, sinon en Léger
                var gpu = SystemInfo.graphicsDeviceName;
                Preset = gpu.Contains("Adreno") && (gpu.Contains("75") || gpu.Contains("83") || gpu.Contains("84")) ? Preset.Quality : Preset.Low;
                FpsLimit = 60;
                return;
            }
            Preset = (Preset)PlayerPrefs.GetInt("preset");
            FpsLimit = PlayerPrefs.GetInt("fps", 60);
            Sensitivity = PlayerPrefs.GetFloat("sens", 1f);
            Volume = PlayerPrefs.GetFloat("volume", .8f);
            InvertY = PlayerPrefs.GetInt("invert", 0) == 1;
        }

        public static void Save()
        {
            PlayerPrefs.SetInt("preset", (int)Preset);
            PlayerPrefs.SetInt("fps", FpsLimit);
            PlayerPrefs.SetFloat("sens", Sensitivity);
            PlayerPrefs.SetFloat("volume", Volume);
            PlayerPrefs.SetInt("invert", InvertY ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void ApplyFrameRate()
        {
            int screen = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FpsLimit > 0 ? FpsLimit : Mathf.Max(60, screen);
        }
    }
}
