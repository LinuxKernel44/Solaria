using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Solaria.EditorTools
{
    /// <summary>
    /// Tout se fait en ligne de commande :
    ///   -executeMethod Solaria.EditorTools.Build.Setup     (réglages et ressources)
    ///   -executeMethod Solaria.EditorTools.Build.Android   (APK ; -release pour la version signée)
    /// </summary>
    public static class Build
    {
        const string Id = "io.github.linuxkernel44.solaria";

        public static void Setup()
        {
            ProjectSettingsSetup();
            Layers();
            Pipeline();
            Materials();
            Scene();
            AssetDatabase.SaveAssets();
            Debug.Log("[Solaria] configuration terminée");
        }

        static void ProjectSettingsSetup()
        {
            PlayerSettings.companyName = "Solaria";
            PlayerSettings.productName = "Solaria";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, Id);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Low);
            PlayerSettings.stripEngineCode = false;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.optimizedFramePacing = true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.SplashScreen.showUnityLogo = false;

            Icons();

            // nouveau système d'entrées uniquement
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var handler = settings.FindProperty("activeInputHandler");
            if (handler != null) { handler.intValue = 1; settings.ApplyModifiedProperties(); }
        }

        static void Icons()
        {
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icon.png");
            var empty = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/IconFront.png");
            if (icon == null || empty == null) throw new InvalidOperationException("Icône manquante : tools/build_images.py");
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(NamedBuildTarget.Android))
            {
                var slots = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
                foreach (var slot in slots)
                {
                    // icône adaptative : le paysage en fond, des calques vides devant
                    var layers = new Texture2D[Mathf.Max(1, slot.maxLayerCount)];
                    for (int i = 0; i < layers.Length; i++) layers[i] = i == 0 ? icon : empty;
                    slot.SetTextures(layers);
                }
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, slots);
            }
        }

        static void Layers()
        {
            var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tags.FindProperty("layers");
            string[] names = { "Terrain", "Structure", "Vegetation", "Vehicle", "Player", "Debris" };
            for (int i = 0; i < names.Length; i++) layers.GetArrayElementAtIndex(8 + i).stringValue = names[i];
            tags.ApplyModifiedProperties();
            Physics.IgnoreLayerCollision(Solaria.Layers.Debris, Solaria.Layers.Player, true);
            Physics.IgnoreLayerCollision(Solaria.Layers.Debris, Solaria.Layers.Vehicle, true);
        }

        static void Pipeline()
        {
            Directory.CreateDirectory("Assets/Settings");
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/Renderer.asset");
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, "Assets/Settings/Renderer.asset");
                ResourceReloader.ReloadAllNullIn(renderer, UniversalRenderPipelineAsset.packagePath);
                renderer.postProcessData = null;
                EditorUtility.SetDirty(renderer);
            }
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Urp.asset");
            if (urp == null)
            {
                urp = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(urp, "Assets/Settings/Urp.asset");
            }
            var o = new SerializedObject(urp);
            void Set(string name, Action<SerializedProperty> set)
            {
                var p = o.FindProperty(name);
                if (p == null) Debug.LogWarning("[Solaria] réglage URP absent : " + name);
                else set(p);
            }
            Set("m_SupportsHDR", p => p.boolValue = false);
            Set("m_MSAA", p => p.intValue = 2);
            Set("m_RenderScale", p => p.floatValue = .85f);
            Set("m_RequireDepthTexture", p => p.boolValue = false);
            Set("m_RequireOpaqueTexture", p => p.boolValue = false);
            Set("m_MainLightShadowsSupported", p => p.boolValue = true);
            Set("m_MainLightShadowmapResolution", p => p.intValue = 2048);
            Set("m_ShadowDistance", p => p.floatValue = 100f);
            Set("m_ShadowCascadeCount", p => p.intValue = 2);
            Set("m_SoftShadowsSupported", p => p.boolValue = true);
            Set("m_AdditionalLightsRenderingMode", p => p.intValue = 1);
            Set("m_AdditionalLightsPerObjectLimit", p => p.intValue = 4);
            Set("m_UseSRPBatcher", p => p.boolValue = true);
            o.ApplyModifiedProperties();
            GraphicsSettings.defaultRenderPipeline = urp;
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
                QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
            }
        }

        static Texture2DArray Array(string name, string folder, string pattern, bool linear, TextureFormat format, TextureWrapMode wrap)
        {
            var files = Directory.GetFiles(folder, pattern).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (files.Length == 0) throw new InvalidOperationException("Aucune texture dans " + folder);
            Texture2DArray array = null;
            for (int i = 0; i < files.Length; i++)
            {
                var probe = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                probe.LoadImage(File.ReadAllBytes(files[i]));
                var t = new Texture2D(probe.width, probe.height, TextureFormat.RGBA32, true, linear);
                t.SetPixels32(probe.GetPixels32());
                t.Apply(true);
                EditorUtility.CompressTexture(t, format, TextureCompressionQuality.Normal);
                if (array == null)
                    array = new Texture2DArray(t.width, t.height, files.Length, format, t.mipmapCount, linear)
                        { wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                for (int mip = 0; mip < t.mipmapCount; mip++) array.SetPixelData(t.GetPixelData<byte>(mip), mip, i);
                UnityEngine.Object.DestroyImmediate(probe);
                UnityEngine.Object.DestroyImmediate(t);
            }
            array.Apply(false, false);
            Directory.CreateDirectory("Assets/Arrays");
            string path = $"Assets/Arrays/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(array, path);
            return array;
        }

        static void Material(string name, params (string property, Texture texture)[] textures)
        {
            Directory.CreateDirectory("Assets/Resources/Materials");
            var shader = Shader.Find("Solaria/" + name);
            if (shader == null) throw new InvalidOperationException("Shader introuvable : " + name);
            string path = $"Assets/Resources/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            foreach (var (property, texture) in textures) m.SetTexture(property, texture);
            m.enableInstancing = name == "Surface" || name == "Foliage";
            EditorUtility.SetDirty(m);
        }

        static void Materials()
        {
            AssetDatabase.Refresh();
            var terrainC = Array("terrain_c", "Assets/Textures/Terrain", "*_c.jpg", false, TextureFormat.ASTC_6x6, TextureWrapMode.Repeat);
            var terrainN = Array("terrain_n", "Assets/Textures/Terrain", "*_n.jpg", true, TextureFormat.ASTC_6x6, TextureWrapMode.Repeat);
            var surfaceC = Array("surface_c", "Assets/Textures/Surface", "*_c.jpg", false, TextureFormat.ASTC_6x6, TextureWrapMode.Repeat);
            var surfaceN = Array("surface_n", "Assets/Textures/Surface", "*_n.jpg", true, TextureFormat.ASTC_6x6, TextureWrapMode.Repeat);
            var foliage = Array("foliage", "Assets/Textures/Foliage", "*.png", false, TextureFormat.ASTC_5x5, TextureWrapMode.Clamp);
            Material("Terrain", ("_Albedo", terrainC), ("_Normals", terrainN));
            Material("Surface", ("_Albedo", surfaceC), ("_Normals", surfaceN));
            Material("Foliage", ("_Albedo", foliage));
            Material("Water");
            Material("Waterfall");
            Material("Sky");
            Material("Particle");
        }

        static void Scene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Solaria").AddComponent<Game>();
            // brouillard actif dans la scène : ses variantes de shader sont ainsi conservées
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = .0004f;
            Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, "Assets/Scenes/Main.unity");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/Main.unity", true) };
        }

        static string Env(string name, string fallback = null)
        {
            var v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        /// <summary>Version Linux pour les essais sur PC (écran virtuel, rendu logiciel). Jamais distribuée.</summary>
        public static void Desktop()
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneLinux64, new[] { GraphicsDeviceType.OpenGLCore });
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Main.unity" },
                locationPathName = "../build/bureau/Solaria.x86_64",
                target = BuildTarget.StandaloneLinux64,
                extraScriptingDefines = new[] { "SOLARIA_ESSAI" },
            });
            Debug.Log($"[Solaria] construction : {report.summary.result}, {report.summary.totalSize / 1048576} Mo");
            if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        public static void Android()
        {
            var args = Environment.GetCommandLineArgs();
            bool release = args.Contains("-release");
            // « essai » : comme une version finale (sans le mode développement), mais pilotable et non signée
            bool trial = args.Contains("-essai");
            string version = Env("SOLARIA_VERSION", "0.1.0");
            PlayerSettings.bundleVersion = version;
            PlayerSettings.Android.bundleVersionCode = int.Parse(Env("SOLARIA_CODE", "1"));
            AndroidExternalToolsSettings.sdkRootPath = Env("SOLARIA_SDK");
            AndroidExternalToolsSettings.ndkRootPath = Env("SOLARIA_NDK");
            AndroidExternalToolsSettings.jdkRootPath = Env("SOLARIA_JDK");

            var keystore = Env("SOLARIA_KEYSTORE");
            if (release)
            {
                if (keystore == null) throw new InvalidOperationException("SOLARIA_KEYSTORE manquant");
                var password = File.ReadAllText(Env("SOLARIA_PASSWORD_FILE")).Trim();
                PlayerSettings.Android.useCustomKeystore = true;
                PlayerSettings.Android.keystoreName = keystore;
                PlayerSettings.Android.keystorePass = password;
                PlayerSettings.Android.keyaliasName = "solaria";
                PlayerSettings.Android.keyaliasPass = password;
            }
            else PlayerSettings.Android.useCustomKeystore = false;

            Directory.CreateDirectory("../build");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Main.unity" },
                locationPathName = release ? $"../build/Solaria-{version}.apk" : trial ? "../build/Solaria-essai.apk" : "../build/Solaria-dev.apk",
                extraScriptingDefines = trial ? new[] { "SOLARIA_ESSAI" } : new string[0],
                target = BuildTarget.Android,
                options = release ? BuildOptions.CompressWithLz4HC : trial ? BuildOptions.CompressWithLz4 : BuildOptions.Development | BuildOptions.CompressWithLz4,
            });
            // le chemin de la clé ne doit pas rester dans les réglages versionnés
            PlayerSettings.Android.useCustomKeystore = false;
            PlayerSettings.Android.keystoreName = "";
            PlayerSettings.Android.keyaliasName = "";
            AssetDatabase.SaveAssets();
            Debug.Log($"[Solaria] construction : {report.summary.result}, {report.summary.totalSize / 1048576} Mo");
            if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
