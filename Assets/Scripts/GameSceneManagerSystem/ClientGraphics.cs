using System;
using System.Collections.Generic;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

public sealed class ClientGraphics : IClientGraphics
{
    private GraphicsOptions options;
    private bool applied;
    private UniversalRenderPipelineAsset runtime;
    private RenderPipelineAsset original;
    private Volume volume;
    private VolumeProfile profile;
    private UniversalAdditionalCameraData cameraData;
    private bool originalPost;
    private LayerMask originalMask;
    private bool resetHistory;
    private bool selectUpscaler;
    private Vector3 lastPosition;

    // Experimental lighting. Requested mode is never stored: a restart returns to the existing lighting.
    private LightingMode requestedLighting;
    private LightingStatus lighting;
    private readonly LightingFallbackGate fallbackGate = new();
    private SurfaceCacheBinding surfaceCache;
    private bool featureInRenderer;
    private VolumeComponent surfaceCacheComponent;
    private RuntimeProbeLayer probes;
    private string lightingDetail = string.Empty;
    private float nextLightingCheck;
    private readonly LightingTrace trace = new();

    public LightingStatus Lighting => lighting;
    public string LightingDetail => probes != null ? probes.Summary : lightingDetail;

    public bool SetLighting(LightingMode mode)
    {
        if (!Enum.IsDefined(typeof(LightingMode), mode)) return false;
        requestedLighting = mode;
        fallbackGate.Reset();
        if (!applied)
        {
            lighting = LightingResolver.Resolve(mode, Capabilities());
            return true;
        }
        if (RefreshLighting()) ApplyLightingChange();
        return true;
    }

    // Starts or stops the stage D CSV trace. Returns the file path, or null when stopped.
    public string SetTrace(bool on)
    {
        if (!on)
        {
            trace.Stop();
            return null;
        }
        return trace.Start();
    }

    public void Apply(GlobalSettings settings)
    {
        var next = new GraphicsOptions(settings);
        if (applied && options.SameAs(next)) return;
        if (!applied)
        {
            RenderPipelineManager.beginContextRendering += BeforeFrame;
            RenderPipelineManager.beginCameraRendering += BeforeCamera;
        }
        bool pipelineChanged = !applied || options.Preset != next.Preset ||
            options.Scale != next.Scale || options.Shadows != next.Shadows;
        applied = true;
        options = next;
        RestoreCamera();
        if (pipelineChanged) ConfigurePipeline();
        resetHistory = true;
        RefreshLighting();
        ConfigureVolume();
    }

    private LightingCapabilities Capabilities()
    {
        var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        bool urp = asset != null;
        bool feature = urp && SurfaceCacheBinding.FeaturePresent(asset), overrideFound = false;
        featureInRenderer = feature;
        if (feature || requestedLighting == LightingMode.SurfaceCache)
        {
            surfaceCache ??= new SurfaceCacheBinding();
            surfaceCache.Resolve();
            overrideFound = surfaceCache.OverrideUsable;
        }
        bool world = requestedLighting == LightingMode.Probes && ServiceLocator.Services.TryGet(out MapGenerator _);
        bool probeApi = requestedLighting == LightingMode.Probes && RuntimeProbeLayer.ApiAvailable;
        return new LightingCapabilities(Application.isBatchMode, SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null,
            urp, SystemInfo.supportsComputeShaders, feature, overrideFound, Camera.main != null, world, probeApi);
    }

    // Recomputes the effective mode. Returns true when it changed and the volume or probe layer must follow.
    private bool RefreshLighting()
    {
        var next = LightingResolver.Resolve(requestedLighting, Capabilities());
        bool changed = next.Effective != lighting.Effective;
        bool statusChanged = !next.Equals(lighting);
        lighting = next;
        if (statusChanged && surfaceCache != null && requestedLighting == LightingMode.SurfaceCache)
            lightingDetail = surfaceCache.Describe();
        if (fallbackGate.ShouldReport(next))
            Debug.LogWarning($"Experimental lighting unavailable ({next.Fallback}). Using the existing lighting. {lightingDetail}");
        if (changed && next.Effective != LightingMode.Probes) DisposeProbes();
        if (next.Effective == LightingMode.Probes)
        {
            probes ??= new RuntimeProbeLayer();
            if (ServiceLocator.Services.TryGet(out MapGenerator map)) probes.Bind(map);
        }
        return changed;
    }

    private void ApplyLightingChange()
    {
        resetHistory = true;
        ConfigureVolume();
    }

    private void DisposeProbes()
    {
        probes?.Dispose();
        probes = null;
    }

    private void ConfigurePipeline()
    {
        ReleasePipeline();

        int index = Array.IndexOf(QualitySettings.names, options.Preset == GraphicsPreset.Low ? "Low" : "Default");
        if (index >= 0 && index != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(index);
        QualitySettings.shadows = options.Shadows ? ShadowQuality.All : ShadowQuality.Disable;
        original = QualitySettings.renderPipeline;
        var source = (original != null ? original : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
        selectUpscaler = false;
        if (source == null) return;

        // Quality levels share their URP assets with the editor. Only modify a runtime instance.
        if (options.Scale != ScaleChoice.Preset || !options.Shadows)
        {
            runtime = Object.Instantiate(source);
            runtime.hideFlags = HideFlags.DontSave;
            runtime.renderScale = options.RenderScale(source.renderScale, true);
            if (!options.Shadows) runtime.shadowDistance = 0f;
            QualitySettings.renderPipeline = runtime;
        }
        selectUpscaler = options.Scale != ScaleChoice.Preset && options.Scale != ScaleChoice.Native;
    }

    private void ConfigureVolume()
    {
        bool tone = options.Tone != ToneChoice.Project;
        bool ao = options.Ambient != AmbientChoice.Off && options.Preset != GraphicsPreset.Low;
        bool gi = lighting.Effective == LightingMode.SurfaceCache;
        // A renderer that carries the feature runs it with the default State (Enabled) unless an override says otherwise.
        bool holdOff = !gi && featureInRenderer && surfaceCache != null && surfaceCache.OverrideUsable;
        if ((!tone && !ao && !gi && !holdOff) || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset))
        {
            ReleaseSurfaceCache(false);
            if (volume != null) volume.enabled = false;
            return;
        }

        if (volume == null)
        {
            var root = new GameObject("Local graphics settings") { hideFlags = HideFlags.DontSave };
            Object.DontDestroyOnLoad(root);
            volume = root.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000f;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            volume.sharedProfile = profile;
            profile.Add<Tonemapping>();
            profile.Add<ExposureVolume>();
            profile.Add<ScreenSpaceAmbientOcclusionVolumeOverride>(true);
        }

        profile.TryGet(out Tonemapping tonemapping);
        profile.TryGet(out ExposureVolume exposure);
        profile.TryGet(out ScreenSpaceAmbientOcclusionVolumeOverride occlusion);
        tonemapping.active = exposure.active = tone;
        tonemapping.mode.Override(options.Tone switch
        {
            ToneChoice.ACES => TonemappingMode.ACES,
            ToneChoice.Neutral => TonemappingMode.Neutral,
            _ => TonemappingMode.AgX
        });
        exposure.mode.Override(ExposureVolume.Mode.Fixed);
        exposure.fixedExposure.Override(0f);
        occlusion.mode = options.Ambient == AmbientChoice.SSAO
            ? ScreenSpaceAmbientOcclusionMode.SSAO : ScreenSpaceAmbientOcclusionMode.GTAO;
        occlusion.quality = options.Ambient switch
        {
            AmbientChoice.Low => ScreenSpaceAmbientOcclusionQuality.Low,
            AmbientChoice.High => ScreenSpaceAmbientOcclusionQuality.High,
            _ => ScreenSpaceAmbientOcclusionQuality.Medium
        };
        occlusion.useComputeShader = false;
        occlusion.temporalFilter = false;
        occlusion.intensity = ao ? 0.4f : 0f;
        if (gi || holdOff)
        {
            surfaceCacheComponent ??= surfaceCache.Add(profile);
            surfaceCache.SetEnabled(surfaceCacheComponent, gi);
        }
        else ReleaseSurfaceCache(false);
        profile.Reset();
        volume.enabled = true;
    }

    private void BeforeCamera(ScriptableRenderContext context, Camera camera)
    {
        if (volume != null && volume.enabled)
            volume.weight = cameraData != null && camera.gameObject == cameraData.gameObject ? 1f : 0f;
    }

    // State goes to Disabled first, which stops the cache and drops its data. The override then leaves the profile
    // unless the renderer still carries the feature: then it stays disabled, because absent means the default Enabled.
    private void ReleaseSurfaceCache(bool keepDisabled)
    {
        if (surfaceCache == null) return;
        surfaceCache.SetEnabled(surfaceCacheComponent, false);
        if (keepDisabled) return;
        surfaceCache.Remove(profile);
        surfaceCacheComponent = null;
    }

    private void BeforeFrame(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (trace.Running)
            trace.Sample(ServiceLocator.Services.TryGet(out MapGenerator traced) ? traced : null, Camera.main, lighting);
        if (requestedLighting != LightingMode.Existing)
        {
            // Prerequisites are re-checked once a second so a late world or camera is picked up without per-frame reflection.
            if (Time.unscaledTime >= nextLightingCheck)
            {
                nextLightingCheck = Time.unscaledTime + 1f;
                if (RefreshLighting()) ApplyLightingChange();
            }
            if (lighting.Effective == LightingMode.Probes) probes?.Tick(Camera.main);
        }
        if (!resetHistory && (volume == null || !volume.enabled)) return;
        var camera = Camera.main;
        if (camera == null || !cameras.Contains(camera)) return;
        if (selectUpscaler && runtime != null && RenderPipelineManager.currentPipeline is UniversalRenderPipeline urp)
        {
            selectUpscaler = false;
            if (!urp.SetUpscaler("unity.auto"))
            {
                runtime.renderScale = 1f;
                Debug.LogWarning("URP spatial upscaler unavailable. Using native resolution.");
            }
        }
        if (cameraData == null || cameraData.gameObject != camera.gameObject)
        {
            RestoreCamera();
            if (volume == null || !volume.enabled)
            {
                if (resetHistory && camera.TryGetComponent(out UniversalAdditionalCameraData existing))
                    existing.resetHistory = true;
                resetHistory = false;
                return;
            }
            cameraData = camera.GetUniversalAdditionalCameraData();
            originalPost = cameraData.renderPostProcessing;
            originalMask = cameraData.volumeLayerMask;
            resetHistory = true;
            cameraData.volumeLayerMask = originalMask.value | (1 << volume.gameObject.layer);
            if (options.Tone != ToneChoice.Project) cameraData.renderPostProcessing = true;
            if (options.Ambient != AmbientChoice.Off && options.Preset != GraphicsPreset.Low)
                RavineAmbientOcclusion.Target = camera;
            volume.weight = 1f;
            if (!cameraData.requiresVolumeFrameworkUpdate) camera.UpdateVolumeStack();
        }
        var position = camera.transform.position;
        if (resetHistory || (position - lastPosition).sqrMagnitude > 32f * 32f)
        {
            cameraData.resetHistory = true;
            resetHistory = false;
        }
        lastPosition = position;
    }

    private void RestoreCamera()
    {
        RavineAmbientOcclusion.Target = null;
        if (volume != null) volume.weight = 0f;
        if (cameraData == null) return;
        cameraData.renderPostProcessing = originalPost;
        cameraData.volumeLayerMask = originalMask;
        if (UniversalRenderPipeline.asset != null && !cameraData.requiresVolumeFrameworkUpdate &&
            cameraData.TryGetComponent(out Camera camera)) camera.UpdateVolumeStack();
        cameraData = null;
    }

    private void ReleasePipeline()
    {
        if (runtime == null) return;
        if (QualitySettings.renderPipeline == runtime) QualitySettings.renderPipeline = original;
        Object.Destroy(runtime);
        runtime = null;
    }

    public void Dispose()
    {
        if (!applied) return;
        applied = false;
        RenderPipelineManager.beginContextRendering -= BeforeFrame;
        RenderPipelineManager.beginCameraRendering -= BeforeCamera;
        RestoreCamera();
        ReleasePipeline();
        trace.Stop();
        DisposeProbes();
        ReleaseSurfaceCache(false);
        requestedLighting = LightingMode.Existing;
        lighting = default;
        if (volume != null)
        {
            volume.enabled = false;
            Object.Destroy(volume.gameObject);
        }
        if (profile == null) return;
        foreach (var component in profile.components) Object.Destroy(component);
        Object.Destroy(profile);
    }
}
