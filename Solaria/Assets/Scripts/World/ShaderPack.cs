using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Solaria
{
    /// <summary>
    /// The "Shaders" switch of the graphics settings. On: advanced water, sky and lighting in the world shaders
    /// (SOLARIA_FX), the atmosphere pass (ambient occlusion, haze, light shafts), HDR with bloom and color grading.
    /// Off: the plain, faster rendering.
    /// </summary>
    public static class ShaderPack
    {
        const string Keyword = "SOLARIA_FX";
        static Volume volume;

        public static void Apply(Camera cam, bool on)
        {
            if (on) Shader.EnableKeyword(Keyword);
            else Shader.DisableKeyword(Keyword);

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.supportsHDR = on;
                urp.supportsCameraDepthTexture = on;
                urp.supportsCameraOpaqueTexture = on;
                foreach (var feature in urp.rendererDataList[0].rendererFeatures)
                    if (feature != null) feature.SetActive(on);
            }

            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = on;
            data.requiresDepthTexture = on;         // asked by the camera itself: copied before the water is drawn
            data.requiresColorTexture = on;
            data.dithering = on;                    // no banding in the sky gradient
            data.antialiasing = on ? AntialiasingMode.FastApproximateAntialiasing : AntialiasingMode.None;
            if (volume == null)
            {
                var go = new GameObject("post-processing");
                volume = go.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.sharedProfile = Resources.Load<VolumeProfile>("ShaderProfile");
            }
            volume.enabled = on;
        }
    }
}
