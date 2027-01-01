using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
using UnityEngine.Rendering.UnifiedRayTracing;
using FeatureBase = UnityEngine.Rendering.Universal.SurfaceCacheGIRendererFeature;
#else
using FeatureBase = UnityEngine.Rendering.Universal.ScriptableRendererFeature;
#endif

// URP's disabled volume alone still enqueues a black irradiance pass, so the whole pass is skipped.
public sealed class SurfaceCacheBinding : FeatureBase
{
    private static Selection current;

    // The installed feature only dispatches. Camera state and the URP cache belong to the client.
    internal sealed class Selection
    {
        internal Camera Target;
        internal SurfaceCacheBinding Source, Runtime;
        internal bool Rejected;

        internal void Select(SurfaceCacheBinding source, Camera camera)
        {
            if (camera != null && Source == source && Target == camera && Runtime != null) return;
            if (current == this) current = null;
            if (Runtime != null)
            {
                Runtime.Dispose();
                if (Application.isPlaying) Destroy(Runtime);
                else DestroyImmediate(Runtime);
            }
            Runtime = Source = null;
            Target = null;
            Rejected = false;
            if (source == null || camera == null) return;
            Source = source;
            Target = camera;
            Runtime = Instantiate(source);
            Runtime.hideFlags = HideFlags.HideAndDontSave;
            current = this;
            Runtime.Create();
        }
    }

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

    public override void Create()
    {
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
        if (current?.Runtime == this) base.Create();
#endif
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
        var selection = current;
        if (selection == null || selection.Source != this || selection.Target == null ||
            renderingData.cameraData.camera != selection.Target || selection.Target != Camera.main) return;
        var state = VolumeManager.instance.stack.GetComponent<SurfaceCacheGIVolumeOverride>();
        selection.Rejected = state == null || !state.enabled.value;
        if (!selection.Rejected) selection.Runtime.Enqueue(renderer, ref renderingData);
#endif
    }

#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR
    private void Enqueue(ScriptableRenderer renderer, ref RenderingData data) => base.AddRenderPasses(renderer, ref data);
#endif
}
