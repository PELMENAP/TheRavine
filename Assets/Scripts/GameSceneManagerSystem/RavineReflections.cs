using UnityEngine;
using UnityEngine.Rendering.Universal;

// The URP default is OpaquesOnly. Do not enqueue it on any camera without explicit opt-in.
public sealed class RavineReflections : ScreenSpaceReflectionRendererFeature
{
    internal static Camera Target;

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var cameraData = renderingData.cameraData;
        if (Target != null && cameraData.camera == Target && !Target.orthographic &&
            cameraData.cameraType == CameraType.Game && cameraData.renderType == CameraRenderType.Base)
            base.AddRenderPasses(renderer, ref renderingData);
    }
}
