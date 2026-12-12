using System;
using System.Collections.Generic;
using TheRavine.Base;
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
        ConfigureVolume();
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
        if ((!tone && !ao) || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset))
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
        profile.Reset();
        volume.enabled = true;
    }

    private void BeforeCamera(ScriptableRenderContext context, Camera camera)
    {
        if (volume != null && volume.enabled)
            volume.weight = cameraData != null && camera.gameObject == cameraData.gameObject ? 1f : 0f;
    }

    private void BeforeFrame(ScriptableRenderContext context, List<Camera> cameras)
    {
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
