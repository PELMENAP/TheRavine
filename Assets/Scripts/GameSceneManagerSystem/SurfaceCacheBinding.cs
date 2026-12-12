using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
using UnityEngine.Rendering.UnifiedRayTracing;
using FeatureBase = UnityEngine.Rendering.Universal.SurfaceCacheGIRendererFeature;
#else
using FeatureBase = UnityEngine.Rendering.Universal.ScriptableRendererFeature;
#endif

// Only the D2 renderer carries this feature. Skipping the whole pass preserves the normal
// lightmap/SH path. URP's disabled volume alone still enqueues a black irradiance pass.
public sealed class SurfaceCacheBinding : FeatureBase
{
    private Camera target;
    internal bool Rejected { get; private set; }

    internal static string Backend
    {
        get
        {
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
            if ((RayTracingContext.GetCapabilities(RayTracingBackend.Hardware) & CapabilityMask.InlineRayTracing) != 0)
                return "Hardware";
            if ((RayTracingContext.GetCapabilities(RayTracingBackend.Compute) & CapabilityMask.InlineRayTracing) != 0)
                return "Compute";
#endif
            return null;
        }
    }

    internal void Select(Camera camera)
    {
        if (ReferenceEquals(target, camera)) return;
        ReleaseCache();
        target = camera;
        Rejected = false;
    }

    // Renderer initialization can happen before the user opts in. URP calls Create again
    // from AddRenderPasses when the first eligible camera needs resources.
    public override void Create()
    {
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
        if (target != null) base.Create();
#endif
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
        if (target == null || renderingData.cameraData.camera != target || target != Camera.main) return;
        var state = VolumeManager.instance.stack.GetComponent<SurfaceCacheGIVolumeOverride>();
        Rejected = state == null || !state.enabled.value;
        if (Rejected) return;
        base.AddRenderPasses(renderer, ref renderingData);
#endif
    }

    private void ReleaseCache()
    {
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
        if (!ReferenceEquals(target, null)) base.Dispose(true);
#endif
    }

    protected override void Dispose(bool disposing)
    {
        target = null;
        Rejected = false;
        base.Dispose(disposing);
    }
}
