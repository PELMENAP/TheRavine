using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class GraphicsProfileSetup : IPreprocessBuildWithReport
{
    private const string RendererPath = "Assets/Settings/URP-HighFidelity-Renderer.asset";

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

    [MenuItem("Tools/Ravine/Rendering/Install profile ambient occlusion")]
    public static void Install()
    {
        if (EditorApplication.isPlaying) return;
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (renderer == null) throw new BuildFailedException($"Missing URP renderer at {RendererPath}");
        EnsureAmbientOcclusion(renderer);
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
