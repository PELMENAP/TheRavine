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
    private readonly Pipeline pipeline = new();
    private GraphicsOptions.Effects effects;
    private bool disposed;
    private bool released = true;
    private UnityEngine.SceneManagement.Scene releasedScene;
    private UniversalRenderPipelineAsset boundAsset;
    private MapGenerator world;
    private ScriptableRenderer renderer;
    private ScriptableRendererData rendererData;
    private RavineAmbientOcclusion aoFeature;
    private RavineReflections reflectionFeature;
    private SurfaceCacheBinding cacheFeature;
    private bool eligible;
    private float oldNormals, writtenNormals;
    private Vector4 oldWater, writtenWater;
    private bool wroteWater;
    private VisibilityConfig oldVisibility;
    private bool oldOverride;
    private int visibilityRevision;
    private CameraOverrideOption oldColor, oldDepth;
    private bool wroteTextures;
    private bool wroteAo, wroteReflections;
    private Camera previousAo, previousReflections;
    private LayerMask writtenMask;
    private Volume volume;
    private VolumeProfile profile;
    private UniversalAdditionalCameraData cameraData;
    private bool originalPost;
    private LayerMask originalMask;
    private bool resetHistory;

    private Vector3 lastPosition;

    private LightingMode requestedLighting;
    private LightingStatus lighting;
    private readonly LightingFallbackGate fallbackGate = new();
    private readonly SurfaceCacheBinding.Selection surfaceCache = new();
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
        if (disposed) return false;
        VisibilityConfig cfg = VisibilityRuntime.Config;
        if (!VisibilityResolver.TryParseOverride(ref cfg, key, value)) return false;
        if (cfg.FreezeDebugCamera && !VisibilityRuntime.HasFrozenCamera && Camera.main != null)
        {
            var snap = new CameraFrustumState();
            snap.Update(Camera.main, Current);
            if (snap.Valid) VisibilityRuntime.CaptureFrozenCamera(in snap);
        }
        VisibilityRuntime.SetConfig(in cfg, true);
        visibilityRevision = VisibilityRuntime.Revision;
        return true;
    }

    public bool SetVisibilityMode(string mode)
    {
        if (disposed) return false;
        VisibilityConfig cfg = VisibilityRuntime.Config;
        GraphicsPreset preset = applied ? options.Preset : GraphicsOptions.Initial;
        if (!VisibilityResolver.TryApplyMode(ref cfg, mode, preset)) return false;
        VisibilityRuntime.SetConfig(in cfg, !string.Equals(mode, "preset", StringComparison.OrdinalIgnoreCase));
        visibilityRevision = VisibilityRuntime.Revision;
        return true;
    }

    public void ResetVisibility()
    {
        if (disposed) return;
        GraphicsPreset preset = applied ? options.Preset : GraphicsOptions.Initial;
        VisibilityRuntime.ClearOverride(preset);
        visibilityRevision = VisibilityRuntime.Revision;
    }

    public void SetReflections(ReflectionChoice choice)
    {
        if (disposed || !Enum.IsDefined(typeof(ReflectionChoice), choice)) return;
        ApplyReflections(choice, reflection.Surfaces);
    }

    public bool SetReflectionSurfaces(ReflectionSurfaces surfaces)
    {
        if (disposed || !Enum.IsDefined(typeof(ReflectionSurfaces), surfaces)) return false;
        ApplyReflections(reflection.Choice, surfaces);
        return true;
    }

    private void ApplyReflections(ReflectionChoice choice, ReflectionSurfaces surfaces)
    {
        bool changed = reflection.Set(choice, surfaces, ReflectionCaps(surfaces));
        nextReflectionCheck = Time.unscaledTime + 1f;
        if (changed && applied && !released) ApplyLightingChange();
    }

    // Eligibility must mirror RavineReflections.AddRenderPasses: the main perspective game camera at the base of its stack.
    private ReflectionCapabilities ReflectionCaps(ReflectionSurfaces surfaces)
    {
        var camera = Camera.main;
        bool game = camera != null && camera.cameraType == CameraType.Game &&
            (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType == CameraRenderType.Base);
        bool renderer = reflectionFeature != null && reflectionFeature.isActive && camera == lightingCamera;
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
        if (disposed || !Enum.IsDefined(typeof(LightingMode), mode)) return false;
        requestedLighting = mode;
        overrideRejected = false;
        fallbackGate.Reset();
        if (!applied || released)
        {
            lighting = LightingResolver.Resolve(mode, Capabilities());
            return true;
        }
        if (RefreshLighting()) ApplyLightingChange();
        return true;
    }

    public string SetTrace(bool on)
    {
        if (disposed) return null;
        if (!on)
        {
            trace.Stop();
            return null;
        }
        return trace.Start();
    }

    public string Status
    {
        get
        {
            if (!applied || released) return "Graphics pending";
            var names = QualitySettings.names;
            int index = QualitySettings.GetQualityLevel();
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            string quality = (uint)index < names.Length ? names[index] : "unknown";
            string scale = asset == null ? "unknown" : asset.renderScale.ToString("P0");
            string shadows = asset == null ? "unknown" : asset.shadowDistance <= 0f ||
                (!asset.supportsMainLightShadows && !asset.supportsAdditionalLightShadows) ? "off" : "available";
            string reason = options.QualityIndex(names) < 0 ? $" · missing {options.QualityName}" : "";
            if (asset != null && lightingCamera != null && !lightingCamera.TryGetComponent<UniversalAdditionalCameraData>(out _))
                reason += " · missing URP camera data";
            else if (effects.Fallback != null) reason += " · " + effects.Fallback;
            if (pipeline.UpscalerRejected) reason += " · spatial unavailable";
            if (options.Shadows && shadows == "off") reason += " · shadows unavailable";
            if (resetHistory && eligible) reason += " · camera pending";
            if (!pipeline.Current) reason += " · external pipeline";
            return $"Quality {quality} · scale {scale} · shadows {shadows} · tone {effects.Tone} · AO {effects.Ambient}" +
                $" · passes unknown{reason}";
        }
    }

    public void Apply(GlobalSettings settings)
    {
        if (disposed || Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice || (!applied && DedicatedLaunchArgs.Requested)) return;
        var next = new GraphicsOptions(settings);
        bool first = !applied;
        bool presetChanged = first || options.Preset != next.Preset;
        bool changed = first || !options.SameAs(next);
        bool configure = presetChanged || options.Scale != next.Scale || options.Shadows != next.Shadows || !pipeline.Current;
        if (first)
        {
            oldVisibility = VisibilityRuntime.Config;
            oldOverride = VisibilityRuntime.HasOverride;
            oldNormals = Shader.GetGlobalFloat(surfaceNormalsOffId);
            RenderPipelineManager.beginContextRendering += BeforeFrame;
            RenderPipelineManager.beginCameraRendering += BeforeCamera;
            applied = true;
        }
        options = next;
        if (presetChanged)
        {
            VisibilityRuntime.ApplyPreset(next.Preset);
            visibilityRevision = VisibilityRuntime.Revision;
            writtenNormals = next.Preset == GraphicsPreset.Low ? 1f : 0f;
            Shader.SetGlobalFloat(surfaceNormalsOffId, writtenNormals);
        }
        if (configure) pipeline.Configure(next);
        RefreshBindings(changed || configure);
    }

    // Renderer data can be shared by levels. Resolve the actual camera renderer once per binding.
    private void RefreshBindings(bool force)
    {
        var camera = Camera.main;
        ServiceLocator.Services.TryGet(out MapGenerator map);
        var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        bool game = asset != null && camera != null && camera.cameraType == CameraType.Game &&
            camera.cullingMask != 0 && !MenuEnvironmentController.IsBakedView(camera);
        UniversalAdditionalCameraData additional = null;
        var selected = game && camera.TryGetComponent(out additional) ? additional.scriptableRenderer : null;
        bool rebind = released || !ReferenceEquals(camera, lightingCamera) || !ReferenceEquals(map, world) ||
            selected != renderer || asset != boundAsset || (!ReferenceEquals(cameraData, null) && !ReferenceEquals(cameraData, additional));
        bool aoAvailable = aoFeature != null && aoFeature.isActive;
        if (!rebind && !force && (options.Ambient == AmbientChoice.Off ||
            (effects.Ambient != AmbientChoice.Off) == (game && selected != null && aoAvailable))) return;
        RestoreCamera();
        if (rebind)
        {
            waterMaterial = null;
            waterShader = null;
            surfaceCache.Select(null, null);
            overrideRejected = false;
            lightingCamera = camera;
            world = map;
            boundAsset = asset;
            renderer = selected;
            released = false;
            ScanFeatures();
        }
        eligible = game && renderer != null;
        effects = options.ResolveEffects(asset != null, eligible, aoFeature != null && aoFeature.isActive);
        resetHistory = true;
        RefreshLighting();
        ConfigureVolume();
    }

    private void ScanFeatures()
    {
        rendererData = null;
        aoFeature = null;
        reflectionFeature = null;
        cacheFeature = null;
        if (renderer == null || boundAsset == null) return;
        var entries = boundAsset.rendererDataList;
        var renderers = boundAsset.renderers;
        for (int i = 0; i < entries.Length && i < renderers.Length; i++)
        {
            if (renderers[i] != renderer || entries[i] == null) continue;
            rendererData = entries[i];
            foreach (var feature in rendererData.rendererFeatures)
            {
                if (feature == null) continue;
                if (feature is RavineAmbientOcclusion ao) aoFeature = ao;
                if (feature is RavineReflections ssr) reflectionFeature = ssr;
                if (feature is SurfaceCacheBinding cache) cacheFeature = cache;
            }
            break;
        }
    }

    private LightingCapabilities Capabilities()
    {
        bool urp = boundAsset != null;
        bool feature = requestedLighting == LightingMode.SurfaceCache && cacheFeature != null && cacheFeature.isActive;
        bool backend = feature && SurfaceCacheBinding.Backend != null;
        bool hasWorld = requestedLighting == LightingMode.Probes && world != null;
        bool probeApi = requestedLighting == LightingMode.Probes && RuntimeProbeLayer.ApiAvailable;
        return new LightingCapabilities(Application.isBatchMode, SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null,
            urp, SystemInfo.supportsComputeShaders, feature, !overrideRejected, eligible, hasWorld, probeApi, backend);
    }

    private bool RefreshLighting()
    {
        var next = LightingResolver.Resolve(requestedLighting, Capabilities());
        bool changed = next.Effective != lighting.Effective;
        bool statusChanged = !next.Equals(lighting);
        lighting = next;
        surfaceCache.Select(cacheFeature, next.Effective == LightingMode.SurfaceCache ? lightingCamera : null);
        if (statusChanged)
            lightingDetail = next.Effective == LightingMode.SurfaceCache
                ? $"Inline ray tracing: {SurfaceCacheBinding.Backend}, device {SystemInfo.graphicsDeviceType}" : string.Empty;
        if (fallbackGate.ShouldReport(next))
            Debug.LogWarning($"Experimental lighting unavailable ({next.Fallback}). Using the existing lighting. {lightingDetail}");
        if (changed && next.Effective != LightingMode.Probes) DisposeProbes();
        if (next.Effective == LightingMode.Probes)
        {
            probes ??= new RuntimeProbeLayer();
            if (world != null) probes.Bind(world);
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

    public float Current => UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.renderScale : 1f;

    public bool TryOverride(float scale) => applied && scale > 0f && scale <= 1f && pipeline.TryOverride(scale);
    public void Clear() => pipeline.Clear();

    private sealed class Pipeline
    {
        private UniversalRenderPipelineAsset runtime;
        private RenderPipelineAsset original, source;
        private int initialLevel = -1, level = -1;
        private ShadowQuality initialShadows, writtenShadows;
        private bool temporary, overridden, selectUpscaler;
        private float savedScale, writtenScale;
        public bool UpscalerRejected { get; private set; }

        public bool Current => level >= 0 && level == QualitySettings.GetQualityLevel() &&
            QualitySettings.renderPipeline == (runtime != null ? runtime : original) &&
            (original != null || source == GraphicsSettings.defaultRenderPipeline);

        public void Configure(in GraphicsOptions options)
        {
            int index = options.QualityIndex(QualitySettings.names);
            int before = QualitySettings.GetQualityLevel();
            bool switching = index >= 0 && index != before;
            bool reuse = Current && !switching;
            if (!reuse)
            {
                ReleaseClone();
                RestoreShadows();
                if (initialLevel < 0 || before != level) initialLevel = before;
                if (switching) QualitySettings.SetQualityLevel(index);
                level = QualitySettings.GetQualityLevel();
                initialShadows = QualitySettings.shadows;
                original = QualitySettings.renderPipeline;
                source = original != null ? original : GraphicsSettings.defaultRenderPipeline;
            }
            writtenShadows = options.Shadows ? ShadowQuality.All : ShadowQuality.Disable;
            QualitySettings.shadows = writtenShadows;
            overridden = temporary = selectUpscaler = UpscalerRejected = false;
            if (source is not UniversalRenderPipelineAsset asset ||
                (options.Scale == ScaleChoice.Preset && options.Shadows))
            {
                ReleaseClone();
                return;
            }
            EnsureClone(asset);
            runtime.renderScale = options.RenderScale(asset.renderScale, true);
            runtime.shadowDistance = options.ShadowDistance(asset.shadowDistance);
            selectUpscaler = options.Scale != ScaleChoice.Preset && options.Scale != ScaleChoice.Native;
        }

        private void EnsureClone(UniversalRenderPipelineAsset asset)
        {
            if (runtime != null) return;
            runtime = Object.Instantiate(asset);
            runtime.hideFlags = HideFlags.DontSave;
            QualitySettings.renderPipeline = runtime;
        }

        public void SelectUpscaler()
        {
            if (!selectUpscaler || overridden || runtime == null || !Current ||
                RenderPipelineManager.currentPipeline is not UniversalRenderPipeline urp) return;
            selectUpscaler = false;
            UpscalerRejected = !urp.SetUpscaler("unity.auto");
            if (UpscalerRejected) runtime.renderScale = 1f;
        }

        public bool TryOverride(float scale)
        {
            if (!Current || source is not UniversalRenderPipelineAsset asset) return false;
            if (runtime == null)
            {
                EnsureClone(asset);
                temporary = true;
            }
            if (!overridden) savedScale = runtime.renderScale;
            runtime.renderScale = scale;
            writtenScale = runtime.renderScale;
            overridden = true;
            return true;
        }

        public void Clear()
        {
            if (!overridden) return;
            overridden = false;
            if (temporary) ReleaseClone();
            else if (runtime != null && runtime.renderScale == writtenScale) runtime.renderScale = savedScale;
        }

        private void ReleaseClone()
        {
            if (runtime != null && QualitySettings.renderPipeline == runtime) QualitySettings.renderPipeline = original;
            DestroyOwned(runtime);
            runtime = null;
            temporary = overridden = false;
        }

        private void RestoreShadows()
        {
            if (level == QualitySettings.GetQualityLevel() && QualitySettings.shadows == writtenShadows)
                QualitySettings.shadows = initialShadows;
        }

        public void Dispose()
        {
            bool restore = Current && initialLevel >= 0 && initialLevel != level && QualitySettings.shadows == writtenShadows;
            RestoreShadows();
            ReleaseClone();
            if (restore) QualitySettings.SetQualityLevel(initialLevel);
            original = source = null;
            level = initialLevel = -1;
        }
    }

    private void ConfigureVolume()
    {
        bool tone = effects.Tone != ToneChoice.Project;
        bool ao = effects.Ambient != AmbientChoice.Off;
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
            if (Application.isPlaying) Object.DontDestroyOnLoad(root);
            volume = root.AddComponent<Volume>();
            volume.weight = 0f;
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
        tonemapping.mode.Override(effects.Tone switch
        {
            ToneChoice.ACES => TonemappingMode.ACES,
            ToneChoice.Neutral => TonemappingMode.Neutral,
            _ => TonemappingMode.AgX
        });
        exposure.mode.Override(ExposureVolume.Mode.Fixed);
        exposure.fixedExposure.Override(0f);
        occlusion.mode = effects.Ambient == AmbientChoice.SSAO
            ? ScreenSpaceAmbientOcclusionMode.SSAO : ScreenSpaceAmbientOcclusionMode.GTAO;
        occlusion.quality = effects.Ambient switch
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
        if (disposed || released) return;
        if (volume != null && volume.enabled)
            volume.weight = cameraData != null && camera.gameObject == cameraData.gameObject ? 1f : 0f;
        if (!wroteWater) oldWater = Shader.GetGlobalVector(waterReflectionId);
        wroteWater = true;
        writtenWater = new Vector4(WaterSteps(camera), SkyCover.Value, 0f, 0f);
        Shader.SetGlobalVector(waterReflectionId, writtenWater);
    }

    private int WaterSteps(Camera camera)
    {
        if (camera != lightingCamera || cameraData == null || cameraData.renderType != CameraRenderType.Base ||
            options.WaterSteps == 0) return 0;
        if (!wroteTextures)
        {
            oldColor = cameraData.requiresColorOption;
            oldDepth = cameraData.requiresDepthOption;
            cameraData.requiresColorTexture = cameraData.requiresDepthTexture = true;
            wroteTextures = true;
        }
        return options.WaterSteps;
    }

    private void BeforeFrame(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (disposed) return;
        if (released)
        {
            var nextCamera = Camera.main;
            if (nextCamera == null || nextCamera.gameObject.scene == releasedScene) return;
        }
        RefreshBindings(false);
        pipeline.SelectUpscaler();
        bool reflecting = reflection.Choice != ReflectionChoice.Off;
        bool rebuild = false;
        if (reflecting && Time.unscaledTime >= nextReflectionCheck)
        {
            nextReflectionCheck = Time.unscaledTime + 1f;
            rebuild = reflection.Refresh(ReflectionCaps(reflection.Surfaces));
        }
        if (rebuild) ApplyLightingChange();
        if (requestedLighting != LightingMode.Existing)
        {
            if (surfaceCache.Rejected) overrideRejected = true;
            if (Time.unscaledTime >= nextLightingCheck ||
                (overrideRejected && lighting.Effective == LightingMode.SurfaceCache))
            {
                nextLightingCheck = Time.unscaledTime + 1f;
                if (RefreshLighting()) ApplyLightingChange();
            }
            if (lighting.Effective == LightingMode.Probes) probes?.Tick(Camera.main);
        }
        if (trace.Running)
            trace.Sample(ServiceLocator.Services.TryGet(out MapGenerator traced) ? traced : null, Camera.main, Lighting);
        var camera = lightingCamera;
        if (!eligible || camera == null || !cameras.Contains(camera)) return;
        if (cameraData == null)
        {
            if (!camera.TryGetComponent(out cameraData)) return;
            if (volume != null && volume.enabled)
            {
                originalPost = cameraData.renderPostProcessing;
                originalMask = cameraData.volumeLayerMask;
                writtenMask = originalMask.value | (1 << volume.gameObject.layer);
                cameraData.volumeLayerMask = writtenMask;
                if (effects.Tone != ToneChoice.Project) cameraData.renderPostProcessing = true;
                if (effects.Ambient != AmbientChoice.Off)
                {
                    previousAo = RavineAmbientOcclusion.Target;
                    RavineAmbientOcclusion.Target = camera;
                    wroteAo = true;
                }
                if (reflection.Plan.Active && profile.Has<Reflections>())
                {
                    previousReflections = RavineReflections.Target;
                    RavineReflections.Target = camera;
                    wroteReflections = true;
                }
                volume.weight = 1f;
                if (!cameraData.requiresVolumeFrameworkUpdate) camera.UpdateVolumeStack();
            }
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
        if (wroteAo && ReferenceEquals(RavineAmbientOcclusion.Target, lightingCamera))
            RavineAmbientOcclusion.Target = previousAo;
        if (wroteReflections && ReferenceEquals(RavineReflections.Target, lightingCamera))
            RavineReflections.Target = previousReflections;
        previousAo = previousReflections = null;
        wroteAo = wroteReflections = false;
        bool hadVolume = volume != null && volume.enabled;
        if (volume != null) volume.weight = 0f;
        if (cameraData != null)
        {
            if (wroteTextures)
            {
                if (cameraData.requiresColorOption == CameraOverrideOption.On) cameraData.requiresColorOption = oldColor;
                if (cameraData.requiresDepthOption == CameraOverrideOption.On) cameraData.requiresDepthOption = oldDepth;
            }
            if (hadVolume)
            {
                if (effects.Tone != ToneChoice.Project && cameraData.renderPostProcessing)
                    cameraData.renderPostProcessing = originalPost;
                if (cameraData.volumeLayerMask.value == writtenMask.value) cameraData.volumeLayerMask = originalMask;
                if (UniversalRenderPipeline.asset != null && !cameraData.requiresVolumeFrameworkUpdate &&
                    cameraData.TryGetComponent(out Camera camera)) camera.UpdateVolumeStack();
            }
        }
        wroteTextures = false;
        cameraData = null;
    }

    public void ReleaseWorld()
    {
        if (!applied || released) return;
        RestoreCamera();
        if (volume != null) volume.enabled = false;
        DisposeProbes();
        surfaceCache.Select(null, null);
        releasedScene = lightingCamera != null ? lightingCamera.gameObject.scene : default;
        lightingCamera = null;
        world = null;
        boundAsset = null;
        eligible = false;
        renderer = null;
        ScanFeatures();
        if (wroteWater && Shader.GetGlobalVector(waterReflectionId).Equals(writtenWater))
            Shader.SetGlobalVector(waterReflectionId, oldWater);
        wroteWater = false;
        waterMaterial = null;
        waterShader = null;
        waterDepthNormals = waterDepthNormalsOnly = false;
        nextReflectionCheck = nextLightingCheck = 0f;
        reflection.Refresh(default);
        lightingDetail = string.Empty;
        lighting = LightingResolver.Resolve(requestedLighting, default);
        released = true;
    }

    private static void DestroyOwned(Object owned)
    {
        if (owned == null) return;
        if (Application.isPlaying) Object.Destroy(owned);
        else Object.DestroyImmediate(owned);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        trace.Stop();
        if (!applied) return;
        RenderPipelineManager.beginContextRendering -= BeforeFrame;
        RenderPipelineManager.beginCameraRendering -= BeforeCamera;
        ReleaseWorld();
        applied = false;
        pipeline.Dispose();
        if (Shader.GetGlobalFloat(surfaceNormalsOffId) == writtenNormals) Shader.SetGlobalFloat(surfaceNormalsOffId, oldNormals);

        if (visibilityRevision == VisibilityRuntime.Revision) VisibilityRuntime.SetConfig(in oldVisibility, oldOverride);
        reflection.Reset();
        requestedLighting = LightingMode.Existing;
        lighting = default;
        if (volume != null)
        {
            volume.sharedProfile = null;
            DestroyOwned(volume.gameObject);
        }
        if (profile != null)
        {
            foreach (var component in profile.components) DestroyOwned(component);
            DestroyOwned(profile);
        }
        volume = null;
        profile = null;
    }
}
