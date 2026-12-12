using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class RavineAmbientOcclusion : ScreenSpaceAmbientOcclusion
{
    internal static Camera Target;

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (Target != null && renderingData.cameraData.camera == Target)
            base.AddRenderPasses(renderer, ref renderingData);
    }
}
