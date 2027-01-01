using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class GraphicsProfileSetup : IPreprocessBuildWithReport
{
    private const string RendererPath = "Assets/Settings/URP-HighFidelity-Renderer.asset";
    private static readonly string[] PipelinePaths = { "Assets/Settings/URP-HighFidelity.asset", "Assets/Settings/Low/URP-Low.asset" };

    // In shadow map texels: enough for a face that the sun only grazes.
    private const float ShadowBias = 1f;
    private const float NearCascadeMetres = 60f;

    // Install before URP gathers renderer features for shader stripping.
    public int callbackOrder => -200;

    [InitializeOnLoadMethod]
    private static void Register()
    {
        EditorApplication.playModeStateChanged -= OnPlayMode;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    private static void OnPlayMode(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode && !Application.isBatchMode)
            Install();
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.namedBuildTarget.Equals(NamedBuildTarget.Server)) return;
        if (!LightingVariantBuild.PreparingVariant) Install();
    }

    [MenuItem("Tools/TheRavine/Rendering/Install profile ambient occlusion")]
    public static void Install()
    {
        if (EditorApplication.isPlaying) return;
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (renderer == null) throw new BuildFailedException($"Missing URP renderer at {RendererPath}");
        EnsureAmbientOcclusion(renderer);
        EnsureSunShafts(renderer);
        foreach (string path in PipelinePaths) EnsureShadows(path);
        EnsureOpaqueCopy(PipelinePaths[0]);
        NormalMapSetup.Install();
    }

    // A disabled feature stays as it is: that is a choice made in the renderer asset.
    private static void EnsureSunShafts(UniversalRendererData renderer)
    {
        foreach (var feature in renderer.rendererFeatures)
            if (feature is RavineSunShafts) return;
        AddFeature<RavineSunShafts>(renderer, "Ravine Sun Shafts");
    }

    // Only a pipeline with both biases at zero is changed, so values tuned by hand are kept.
    private static void EnsureShadows(string path)
    {
        var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
        if (pipeline == null || pipeline.shadowDepthBias > 0f || pipeline.shadowNormalBias > 0f) return;

        using var data = new SerializedObject(pipeline);
        var depth = data.FindProperty("m_ShadowDepthBias");
        var normal = data.FindProperty("m_ShadowNormalBias");
        var split = data.FindProperty("m_Cascade2Split");
        if (depth == null || normal == null || split == null) throw new BuildFailedException($"Unexpected URP shadow layout in {path}.");

        depth.floatValue = ShadowBias;
        normal.floatValue = ShadowBias;
        if (pipeline.shadowDistance > NearCascadeMetres)
            split.floatValue = Mathf.Min(split.floatValue, NearCascadeMetres / pipeline.shadowDistance);
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(pipeline);
        AssetDatabase.SaveAssetIfDirty(pipeline);
        Debug.Log($"[GraphicsProfileSetup] {path}: shadow bias {ShadowBias}, near cascade {split.floatValue * pipeline.shadowDistance} m");
    }

    // The bottom seen through the water comes from the opaque texture: a quarter of the size would blur it.
    // Only the water reads that texture, and only the 4x bilinear value of the project is replaced.
    private static void EnsureOpaqueCopy(string path)
    {
        var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
        if (pipeline == null || pipeline.opaqueDownsampling != Downsampling._4xBilinear) return;

        using var data = new SerializedObject(pipeline);
        var downsampling = data.FindProperty("m_OpaqueDownsampling");
        if (downsampling == null) throw new BuildFailedException($"Unexpected URP opaque texture layout in {path}.");
        downsampling.intValue = (int)Downsampling.None;
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(pipeline);
        AssetDatabase.SaveAssetIfDirty(pipeline);
    }

    internal static void EnsureAmbientOcclusion(UniversalRendererData renderer)
    {
        foreach (var feature in renderer.rendererFeatures)
        {
            if (feature is RavineAmbientOcclusion && feature.isActive) return;
            if (feature is ScreenSpaceAmbientOcclusion)
                throw new BuildFailedException("Resolve the existing or disabled ambient occlusion feature before installing Ravine AO.");
        }

        AddFeature<RavineAmbientOcclusion>(renderer, "Ravine Ambient Occlusion");
    }

    internal static void AddFeature<T>(UniversalRendererData renderer, string label) where T : ScriptableRendererFeature
    {
        using var data = new SerializedObject(renderer);
        var features = data.FindProperty("m_RendererFeatures");
        var ids = data.FindProperty("m_RendererFeatureMap");
        if (features == null || ids == null || features.arraySize != ids.arraySize)
            throw new BuildFailedException("Unexpected URP renderer feature layout.");

        var feature = ScriptableObject.CreateInstance<T>();
        feature.name = label;
        AssetDatabase.AddObjectToAsset(feature, renderer);
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id) || id == 0)
        {
            Object.DestroyImmediate(feature, true);
            throw new BuildFailedException($"Cannot determine the local identifier for {label}.");
        }
        int index = features.arraySize;
        features.arraySize = ids.arraySize = index + 1;
        features.GetArrayElementAtIndex(index).objectReferenceValue = feature;
        ids.GetArrayElementAtIndex(index).longValue = id;
        data.ApplyModifiedPropertiesWithoutUndo();
        renderer.SetDirty();
        EditorUtility.SetDirty(renderer);
        AssetDatabase.SaveAssetIfDirty(renderer);
    }
}
