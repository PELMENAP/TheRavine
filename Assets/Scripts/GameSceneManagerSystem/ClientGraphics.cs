using System;
using System.Collections.Generic;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;
using Reflections = UnityEngine.Rendering.Universal.ScreenSpaceReflectionVolumeSettings;
using ShadowQuality = UnityEngine.ShadowQuality;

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

    private LightingMode requestedLighting;
    private LightingStatus lighting;
    private readonly LightingFallbackGate fallbackGate = new();
    private SurfaceCacheBinding surfaceCache;
    private Camera lightingCamera;
    private bool overrideRejected;
    private RuntimeProbeLayer probes;
    private string lightingDetail = string.Empty;
    private float nextLightingCheck;
    private readonly LightingTrace trace = new();

    public LightingStatus Lighting => lighting.Effective == LightingMode.Probes && (probes == null || !probes.Ready)
        ? new LightingStatus(requestedLighting, probes == null || probes.Live == 0 ? LightingMode.Existing : LightingMode.Probes, LightingFallback.NoProbes) : lighting;
    public string LightingDetail => probes != null ? probes.Summary : lightingDetail;

    private readonly ReflectionSelection reflection = new();
    private float nextReflectionCheck;
    private static readonly ShaderTagId lightModeTag = new("LightMode");
    private static readonly int surfaceNormalsOffId = Shader.PropertyToID("_SurfaceNormalsOff");
    private static readonly int waterReflectionId = Shader.PropertyToID("_WaterReflection");
    private Material waterMaterial;
    private Shader waterShader;
    private bool waterDepthNormals, waterDepthNormalsOnly;

    public string ReflectionStatus => reflection.Describe();
    public string VisibilityStatus => VisibilityRuntime.Describe();

    public bool SetVisibilityOverride(string key, string value)
    {
        VisibilityConfig cfg = VisibilityRuntime.Config;
        if (!VisibilityResolver.TryParseOverride(ref cfg, key, value)) return false;
        if (cfg.FreezeDebugCamera && !VisibilityRuntime.HasFrozenCamera && Camera.main != null)
        {
            var snap = new CameraFrustumState();
            snap.Update(Camera.main, Current);
            if (snap.Valid) VisibilityRuntime.CaptureFrozenCamera(in snap);
        }
        VisibilityRuntime.SetConfig(in cfg, true);
        return true;
    }

    public bool SetVisibilityMode(string mode)
    {
        VisibilityConfig cfg = VisibilityRuntime.Config;
        GraphicsPreset preset = applied ? options.Preset : GraphicsOptions.Initial;
        if (!VisibilityResolver.TryApplyMode(ref cfg, mode, preset)) return false;
        VisibilityRuntime.SetConfig(in cfg, !string.Equals(mode, "preset", StringComparison.OrdinalIgnoreCase));
        return true;
    }

    public void ResetVisibility()
    {
        GraphicsPreset preset = applied ? options.Preset : GraphicsOptions.Initial;
        VisibilityRuntime.ClearOverride(preset);
    }

    public void SetReflections(ReflectionChoice choice)
    {
        if (!Enum.IsDefined(typeof(ReflectionChoice), choice)) return;
        ApplyReflections(choice, reflection.Surfaces);
    }

    public bool SetReflectionSurfaces(ReflectionSurfaces surfaces)
    {
        if (!Enum.IsDefined(typeof(ReflectionSurfaces), surfaces)) return false;
        ApplyReflections(reflection.Choice, surfaces);
        return true;
    }

    private void ApplyReflections(ReflectionChoice choice, ReflectionSurfaces surfaces)
    {
        bool changed = reflection.Set(choice, surfaces, ReflectionCaps(surfaces));
        nextReflectionCheck = Time.unscaledTime + 1f;
        if (changed && applied) ApplyLightingChange();
    }

    // Eligibility must mirror RavineReflections.AddRenderPasses: the main perspective game camera at the base of its stack.
    private ReflectionCapabilities ReflectionCaps(ReflectionSurfaces surfaces)
    {
        var camera = Camera.main;
        bool game = camera != null && camera.cameraType == CameraType.Game &&
            (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType == CameraRenderType.Base);
        var feature = FindFeature<RavineReflections>(GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset, camera, out var rendererData);
        bool renderer = feature != null;
        var water = renderer && surfaces == ReflectionSurfaces.Transparent
            ? WaterEligibility.Evaluate(WaterFacts(rendererData)) : WaterSource.NoMap;
        return new ReflectionCapabilities(camera != null, game, camera != null && !camera.orthographic, renderer, water);
    }

    private WaterPassFacts WaterFacts(ScriptableRendererData rendererData)
    {
        if (!ServiceLocator.Services.TryGet(out MapGenerator map) || map == null) return default;
        if (map.waterTransform == null || !map.waterTransform.TryGetComponent(out MeshRenderer water)) return new WaterPassFacts(true, false, false, false, 0, false);
        Material material = water.sharedMaterial;
        if (material == null || material.shader == null) return new WaterPassFacts(true, false, false, false, 0, false);
        if (material != waterMaterial || material.shader != waterShader)
        {
            waterMaterial = material;
            waterShader = material.shader;
            waterDepthNormals = waterDepthNormalsOnly = false;
            Shader shader = waterShader;
            for (int i = 0; i < shader.passCount; i++)
            {
                switch (WaterEligibility.Classify(shader.FindPassTagValue(i, lightModeTag).name))
                {
                    case WaterEligibility.Tag.DepthNormals: waterDepthNormals = true; break;
                    case WaterEligibility.Tag.DepthNormalsOnly: waterDepthNormalsOnly = true; break;
                }
            }
        }
        bool enabled = (waterDepthNormals && material.GetShaderPassEnabled(WaterEligibility.DepthNormals)) ||
            (waterDepthNormalsOnly && material.GetShaderPassEnabled(WaterEligibility.DepthNormalsOnly));
        bool layer = rendererData is UniversalRendererData universal &&
            (universal.transparentLayerMask.value & (1 << water.gameObject.layer)) != 0;
        return new WaterPassFacts(true, true, waterDepthNormals || waterDepthNormalsOnly, enabled, material.renderQueue, layer);
    }

    public bool SetLighting(LightingMode mode)
    {
        if (!Enum.IsDefined(typeof(LightingMode), mode)) return false;
        requestedLighting = mode;
        overrideRejected = false;
        fallbackGate.Reset();
        if (!applied)
        {
            lighting = LightingResolver.Resolve(mode, Capabilities());
            return true;
        }
        if (RefreshLighting()) ApplyLightingChange();
        return true;
    }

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
        VisibilityRuntime.ApplyPreset(next.Preset);
        RestoreCamera();
        if (pipelineChanged) ConfigurePipeline();
        resetHistory = true;
        RefreshLighting();
        ConfigureVolume();
    }

    private static T FindFeature<T>(UniversalRenderPipelineAsset asset, Camera camera) where T : ScriptableRendererFeature =>
        FindFeature<T>(asset, camera, out _);

    private static T FindFeature<T>(UniversalRenderPipelineAsset asset, Camera camera, out ScriptableRendererData data) where T : ScriptableRendererFeature
    {
        data = null;
        if (asset == null || camera == null || camera.cameraType != CameraType.Game || camera.cullingMask == 0)
            return null;

        var renderer = camera.TryGetComponent(out UniversalAdditionalCameraData additional)
            ? additional.scriptableRenderer : asset.GetRenderer(-1);
        var renderers = asset.renderers;
        var entries = asset.rendererDataList;
        for (int i = 0; i < renderers.Length && i < entries.Length; i++)
        {
            if (renderer == null || renderers[i] != renderer || entries[i] == null) continue;
            foreach (var feature in entries[i].rendererFeatures)
                if (feature is T binding && binding.isActive)
                {
                    data = entries[i];
                    return binding;
                }
        }
        return null;
    }

    private LightingCapabilities Capabilities()
    {
        var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        bool urp = asset != null;
        var camera = Camera.main;
        var binding = requestedLighting == LightingMode.SurfaceCache && urp
            ? FindFeature<SurfaceCacheBinding>(asset, camera) : null;
        if (surfaceCache != binding || lightingCamera != camera)
        {
            if (surfaceCache != null) surfaceCache.Select(null);
            surfaceCache = binding;
            lightingCamera = camera;
            overrideRejected = false;
        }
        bool feature = binding != null;
        bool backend = feature && SurfaceCacheBinding.Backend != null;
        bool world = requestedLighting == LightingMode.Probes && ServiceLocator.Services.TryGet(out MapGenerator _);
        bool probeApi = requestedLighting == LightingMode.Probes && RuntimeProbeLayer.ApiAvailable;
        return new LightingCapabilities(Application.isBatchMode, SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null,
            urp, SystemInfo.supportsComputeShaders, feature, !overrideRejected, camera != null, world, probeApi, backend);
    }

    private bool RefreshLighting()
    {
        var next = LightingResolver.Resolve(requestedLighting, Capabilities());
        bool changed = next.Effective != lighting.Effective;
        bool statusChanged = !next.Equals(lighting);
        lighting = next;
        if (surfaceCache != null)
            surfaceCache.Select(next.Effective == LightingMode.SurfaceCache ? lightingCamera : null);
        if (statusChanged)
            lightingDetail = next.Effective == LightingMode.SurfaceCache
                ? $"Inline ray tracing: {SurfaceCacheBinding.Backend}, device {SystemInfo.graphicsDeviceType}" : string.Empty;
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
        RestoreCamera();
        resetHistory = true;
        ConfigureVolume();
    }

    private void DisposeProbes()
    {
        probes?.Dispose();
        probes = null;
    }

    // Diagnostic render-scale override: only the runtime pipeline instance is changed, never the shared asset.
    private bool scaleOverridden;
    private bool ownsRuntime;
    private float savedScale = 1f;

    public float Current => runtime != null ? runtime.renderScale
        : UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.renderScale : 1f;

    public bool TryOverride(float scale)
    {
        if (!applied || !(scale > 0f && scale <= 1f) || Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice) return false;
        if (runtime == null)
        {
            var current = QualitySettings.renderPipeline;
            var source = (current != null ? current : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (source == null) return false;
            original = current;
            runtime = Object.Instantiate(source);
            runtime.hideFlags = HideFlags.DontSave;
            QualitySettings.renderPipeline = runtime;
            ownsRuntime = true;
        }
        if (!scaleOverridden) savedScale = runtime.renderScale;
        runtime.renderScale = scale;
        scaleOverridden = true;
        return true;
    }

    public void Clear()
    {
        if (!scaleOverridden) return;
        bool owned = ownsRuntime;
        scaleOverridden = false;
        ownsRuntime = false;
        if (runtime == null) return;
        if (owned) ReleasePipeline();
        else runtime.renderScale = savedScale;
    }

    private void ConfigurePipeline()
    {
        ReleasePipeline();

        int index = Array.IndexOf(QualitySettings.names, options.Preset == GraphicsPreset.Low ? "Low" : "Default");
        if (index >= 0 && index != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(index);
        Shader.SetGlobalFloat(surfaceNormalsOffId, options.Preset == GraphicsPreset.Low ? 1f : 0f);
        QualitySettings.shadows = options.Shadows ? ShadowQuality.All : ShadowQuality.Disable;
        original = QualitySettings.renderPipeline;
        var source = (original != null ? original : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
        selectUpscaler = false;
        if (source == null) return;

        // Quality levels share their URP assets with the editor; modify only a runtime instance.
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
        reflection.Refresh(ReflectionCaps(reflection.Surfaces));
        var plan = reflection.Plan;
        bool ssr = plan.Active;
        if ((!tone && !ao && !gi && !ssr) || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset))
        {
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
        if (gi || profile.Has<SurfaceCacheGIVolumeOverride>())
        {
            if (!profile.TryGet(out SurfaceCacheGIVolumeOverride state))
                state = profile.Add<SurfaceCacheGIVolumeOverride>();
            state.active = true;
            state.enabled.Override(gi);
        }
        if (ssr || profile.Has<Reflections>())
        {
            if (!profile.TryGet(out Reflections settings)) settings = profile.Add<Reflections>();
            settings.mode.Override(!ssr ? Reflections.ReflectionMode.Disabled
                : plan.Transparent ? Reflections.ReflectionMode.OpaquesAndTransparents : Reflections.ReflectionMode.OpaquesOnly);
            settings.resolution.Override(plan.Resolution == ReflectionChoice.Full ? Reflections.Resolution.Full : Reflections.Resolution.Half);
            settings.marchingMethod.Override(Reflections.MarchingMethod.Hierarchical);
        }
        profile.Reset();
        volume.enabled = true;
    }

    private void BeforeCamera(ScriptableRenderContext context, Camera camera)
    {
        if (volume != null && volume.enabled)
            volume.weight = cameraData != null && camera.gameObject == cameraData.gameObject ? 1f : 0f;
        Shader.SetGlobalVector(waterReflectionId, new Vector4(WaterSteps(camera), SkyCover.Value, 0f, 0f));
    }

    // Runs before URP reads the camera data, so the textures asked for here exist in the same frame.
    private int WaterSteps(Camera camera)
    {
        if (camera.cameraType != CameraType.Game || camera != Camera.main ||
            !camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType != CameraRenderType.Base) return 0;
        int steps = options.WaterSteps;
        data.requiresColorTexture = steps > 0;
        if (steps > 0) data.requiresDepthTexture = true;
        return steps;
    }

    private void BeforeFrame(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (requestedLighting == LightingMode.Existing && reflection.Choice == ReflectionChoice.Off &&
            !trace.Running && !resetHistory && (volume == null || !volume.enabled)) return;
        bool changedCamera = lightingCamera != Camera.main;
        bool reflecting = reflection.Choice != ReflectionChoice.Off;
        bool rebuild = false;
        if (reflecting && (changedCamera || Time.unscaledTime >= nextReflectionCheck))
        {
            nextReflectionCheck = Time.unscaledTime + 1f;
            rebuild = reflection.Refresh(ReflectionCaps(reflection.Surfaces));
        }
        if (reflecting && changedCamera && requestedLighting == LightingMode.Existing)
        {
            lightingCamera = Camera.main;
            rebuild = true;
        }
        if (rebuild) ApplyLightingChange();
        if (requestedLighting != LightingMode.Existing)
        {
            if (surfaceCache != null && surfaceCache.Rejected) overrideRejected = true;
            if (Time.unscaledTime >= nextLightingCheck || changedCamera ||
                (overrideRejected && lighting.Effective == LightingMode.SurfaceCache))
            {
                nextLightingCheck = Time.unscaledTime + 1f;
                if (RefreshLighting() || (changedCamera && reflecting)) ApplyLightingChange();
            }
            if (lighting.Effective == LightingMode.Probes) probes?.Tick(Camera.main);
        }
        if (trace.Running)
            trace.Sample(ServiceLocator.Services.TryGet(out MapGenerator traced) ? traced : null, Camera.main, Lighting);
        if (!resetHistory && (volume == null || !volume.enabled)) return;
        var camera = Camera.main;
        if (camera == null)
        {
            RestoreCamera();
            return;
        }
        if (!cameras.Contains(camera) || MenuEnvironmentController.IsBakedView(camera)) return;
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
            if (reflection.Plan.Active && profile.Has<Reflections>()) RavineReflections.Target = camera;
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
        RavineReflections.Target = null;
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
        scaleOverridden = false;
        ownsRuntime = false;
        if (runtime == null) return;
        if (QualitySettings.renderPipeline == runtime) QualitySettings.renderPipeline = original;
        Object.Destroy(runtime);
        runtime = null;
    }

    public void ReleaseWorld()
    {
        RestoreCamera();
        cameraData = null;
        DisposeProbes();
        if (surfaceCache != null) surfaceCache.Select(null);
        surfaceCache = null;
        lightingCamera = null;
        waterMaterial = null;
        waterShader = null;
        waterDepthNormals = waterDepthNormalsOnly = false;
        nextReflectionCheck = nextLightingCheck = 0f;
    }

    public void Dispose()
    {
        if (!applied) return;
        applied = false;
        RenderPipelineManager.beginContextRendering -= BeforeFrame;
        RenderPipelineManager.beginCameraRendering -= BeforeCamera;
        RestoreCamera();
        ReleasePipeline();
        Shader.SetGlobalFloat(surfaceNormalsOffId, 0f);
        Shader.SetGlobalVector(waterReflectionId, Vector4.zero);
        trace.Stop();
        ReleaseWorld();
        reflection.Reset();
        VisibilityRuntime.Reset();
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
