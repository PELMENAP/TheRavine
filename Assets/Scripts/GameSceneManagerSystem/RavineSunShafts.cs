using System;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public sealed class RavineSunShafts : ScriptableRendererFeature
{
#if UNITY_EDITOR
    public static Camera CaptureCamera;
#endif
    [Serializable]
    public sealed class Settings
    {
        [Range(0f, 2f)] public float shafts = 0.5f;
        [Range(0f, 2f)] public float flares = 0.35f;
        [Tooltip("Share of the shafts and flares left when the sun stands high.")]
        [Range(0f, 1f)] public float highSun = 0.4f;
        [Tooltip("Share of them left under a sky closed by clouds. The clouds in front of the sun hide it on their own.")]
        [Range(0f, 1f)] public float overcast = 0.2f;
        [Tooltip("Radius of the glow the shafts start from, in screen heights.")]
        [Range(0.05f, 1.5f)] public float radius = 0.55f;
        [Range(0.1f, 1f)] public float reach = 0.85f;
        [Tooltip("How much a light haze strengthens the shafts. Thick fog hides them.")]
        [Range(0f, 5f)] public float hazeGain = 2.5f;
        [Tooltip("Fog density at which nothing of the sun is left.")]
        [Range(0.01f, 0.5f)] public float fogLimit = 0.3f;
    }

    private const string ShaderPath = "Weather/SunShafts";
    private const int Downsample = 4;
    private const float ScreenMargin = 0.35f;
    private const float FogEdge = 8f;
    private const float Cutoff = 0.002f;

    private static readonly int SunId = Shader.PropertyToID("_ShaftSun");
    private static readonly int ShaftColorId = Shader.PropertyToID("_ShaftColor");
    private static readonly int FlareColorId = Shader.PropertyToID("_FlareColor");
    private static readonly int ShapeId = Shader.PropertyToID("_ShaftShape");
    private static readonly int FogId = Shader.PropertyToID("_ShaftFog");

    [SerializeField] private Settings settings = new();

    private SunShaftsPass pass;
    private Material material;

    public override void Create()
    {
        // After the fog, which is recorded at BeforeRenderingPostProcessing, and before bloom and tone mapping.
        pass = new SunShaftsPass { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing + 1 };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var data = renderingData.cameraData;
        Camera camera = data.camera;
        if (data.cameraType != CameraType.Game || data.renderType == CameraRenderType.Overlay || !data.postProcessEnabled ||
            camera.orthographic) return;
        if (camera.targetTexture != null
#if UNITY_EDITOR
            && camera != CaptureCamera
#endif
        ) return;

        Light sun = WorldDayPhase.Sun != null ? WorldDayPhase.Sun : RenderSettings.sun;
        if (sun == null || !sun.isActiveAndEnabled) return;

        Vector3 toSun = -sun.transform.forward;
        float strength = SunStrength(camera, toSun) * sun.intensity;
        if (strength * Mathf.Max(settings.shafts, settings.flares) < Cutoff || !EnsureMaterial()) return;

        Vector3 eye = camera.transform.position;
        float inFog = Mathf.Clamp01((SkyCover.FogTop + FogEdge - eye.y) / (2f * FogEdge));
        Color light = sun.color.linear * strength;
        material.SetVector(SunId, toSun);
        material.SetVector(ShaftColorId, light * settings.shafts);
        material.SetVector(FlareColorId, light * settings.flares);
        material.SetVector(ShapeId, new Vector4(settings.radius, settings.reach, 0f, 0f));
        material.SetVector(FogId, new Vector4(SkyCover.FogDensity / settings.fogLimit * inFog, settings.hazeGain, 0f, 0f));

        pass.Setup(material);
        renderer.EnqueuePass(pass);
    }

    // Zero while the sun is below the horizon or far outside the frame, so nights and turned backs cost nothing.
    private float SunStrength(Camera camera, Vector3 toSun)
    {
        float risen = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.05f, toSun.y));
        if (risen <= 0f) return 0f;

        Vector3 view = camera.WorldToViewportPoint(camera.transform.position + toSun * 1000f);
        if (view.z <= 0f) return 0f;

        float outside = Mathf.Max(Mathf.Max(-view.x, view.x - 1f), Mathf.Max(-view.y, view.y - 1f));
        float edge = 1f - Mathf.Clamp01(outside / ScreenMargin);
        float height = Mathf.Lerp(1f, settings.highSun, Mathf.InverseLerp(0.15f, 0.6f, toSun.y));
        float sky = Mathf.Lerp(1f, settings.overcast, SkyCover.Value) * (1f - Mathf.Clamp01(SkyCover.Rain));
        return risen * edge * height * sky;
    }

    private bool EnsureMaterial()
    {
        if (material != null) return true;
        var shader = Resources.Load<Shader>(ShaderPath);
        if (shader == null || !shader.isSupported) return false;
        material = CoreUtils.CreateEngineMaterial(shader);
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        CoreUtils.Destroy(material);
        material = null;
    }

    private sealed class SunShaftsPass : ScriptableRenderPass
    {
        private const int PassMask = 0;
        private const int PassWide = 1;
        private const int PassFine = 2;
        private const int PassComposite = 3;

        private Material material;

        private sealed class PassData
        {
            public TextureHandle Source;
            public Material Material;
            public int Pass;
        }

        public SunShaftsPass()
        {
            requiresIntermediateTexture = true;
        }

        public void Setup(Material shafts) => material = shafts;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (material == null) return;

            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            TextureHandle color = resources.activeColorTexture;
            TextureHandle depth = resources.activeDepthTexture;
            if (!color.IsValid() || !depth.IsValid()) return;

            TextureDesc desc = renderGraph.GetTextureDesc(color);
            if (desc.msaaSamples != MSAASamples.None) return;

            desc.width = Mathf.Max(1, desc.width / Downsample);
            desc.height = Mathf.Max(1, desc.height / Downsample);
            desc.colorFormat = GraphicsFormat.R16_SFloat;
            desc.clearBuffer = false;
            desc.depthBufferBits = DepthBits.None;
            desc.bindTextureMS = false;
            desc.filterMode = FilterMode.Bilinear;
            desc.wrapMode = TextureWrapMode.Clamp;

            desc.name = "SunShafts_Mask";
            TextureHandle mask = renderGraph.CreateTexture(desc);
            desc.name = "SunShafts_Wide";
            TextureHandle wide = renderGraph.CreateTexture(desc);
            desc.name = "SunShafts_Fine";
            TextureHandle fine = renderGraph.CreateTexture(desc);

            Blit(renderGraph, "SunShafts_Mask", depth, mask, PassMask);
            Blit(renderGraph, "SunShafts_Wide", mask, wide, PassWide);
            Blit(renderGraph, "SunShafts_Fine", wide, fine, PassFine);
            Blit(renderGraph, "SunShafts_Composite", fine, color, PassComposite);
        }

        private void Blit(RenderGraph renderGraph, string name, TextureHandle source, TextureHandle target, int shaderPass)
        {
            using var builder = renderGraph.AddRasterRenderPass<PassData>(name, out var data);
            data.Source = source;
            data.Material = material;
            data.Pass = shaderPass;

            builder.UseTexture(source, AccessFlags.Read);
            builder.SetRenderAttachment(target, 0, shaderPass == PassComposite ? AccessFlags.ReadWrite : AccessFlags.WriteAll);
            builder.SetRenderFunc(static (PassData pass, RasterGraphContext context) =>
                Blitter.BlitTexture(context.cmd, pass.Source, new Vector4(1f, 1f, 0f, 0f), pass.Material, pass.Pass));
        }
    }
}
