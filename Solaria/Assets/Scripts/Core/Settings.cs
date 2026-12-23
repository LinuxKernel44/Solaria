using UnityEngine;

namespace Solaria
{
    public enum Preset { Low, Quality, Smooth, Max }

    /// <summary>Graphics and comfort settings, kept between sessions.</summary>
    public static class Settings
    {
        public static Preset Preset = Preset.Quality;
        public static int FpsLimit = 60;                  // 0 = no limit (screen refresh rate)
        public static float Sensitivity = 1f, Volume = .8f;
        public static bool InvertY;
        public static bool Shaders;                       // the advanced shader pack
        public static bool AutoUpdate = true;             // look for a new version at launch

        public static readonly string[] PresetNames = { "Low", "Quality", "Smooth 120", "Maximum" };

        public static void Load()
        {
            Shaders = PlayerPrefs.GetInt("shaders", 0) == 1;
            AutoUpdate = PlayerPrefs.GetInt("autoupdate", 1) == 1;
            if (!PlayerPrefs.HasKey("preset"))
            {
                // 8 Gen 3 / 8 Elite graphics chip: start on Quality, otherwise on Low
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
            PlayerPrefs.SetInt("shaders", Shaders ? 1 : 0);
            PlayerPrefs.SetInt("autoupdate", AutoUpdate ? 1 : 0);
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
