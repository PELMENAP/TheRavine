using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TheRavine.Base
{
    public static class SceneDepth
    {
        // Asks the pipeline for the depth texture on this camera: the Low quality level does not make one by itself.
        public static bool Require(Camera camera)
        {
            if (camera != null && camera.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                data.requiresDepthTexture = true;
                return true;
            }
            return GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset asset && asset.supportsCameraDepthTexture;
        }
    }
}
