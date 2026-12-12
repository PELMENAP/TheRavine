using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

// Stage D standalone variants. D0 builds the project as it is. D1 and D2 change project settings for the duration of
// one build and put the original back afterwards, also after a failure, a cancelled build or a killed editor:
// the snapshot is written to Library before the first change and replayed by InitializeOnLoad on the next start.
//   D0: static batching and mesh buffer target as found, no SCGI.
//   D1: static batching off, default mesh buffer target Raw, no SCGI.
//   D2: D1 plus Surface Cache on a cloned renderer, referenced by cloned URP assets (originals are never edited).
// Batch mode: -executeMethod LightingVariantBuild.BuildFromCommandLine -stageDVariant D0|D1|D2 -stageDOut <dir> [-stageDAbort]
[InitializeOnLoad]
public static class LightingVariantBuild
{
    public enum Variant { D0, D1, D2 }

    [Serializable]
    private sealed class Snapshot
    {
        public bool staticBatching, dynamicBatching;
        public int meshBufferTarget;
        public string defaultPipeline;
        public string[] qualityPipelines;
    }

    private const string StatePath = "Library/StageDLightingState.json";
    private const string TempFolder = "Assets/_StageDTemp";
    private const string RendererPath = "Assets/Settings/URP-HighFidelity-Renderer.asset";
    private const string GraphicsAsset = "ProjectSettings/GraphicsSettings.asset";
    private const string QualityAsset = "ProjectSettings/QualitySettings.asset";
    private const BuildTarget Target = BuildTarget.StandaloneWindows64;

    static LightingVariantBuild()
    {
        EditorApplication.delayCall += () => Restore("start-up recovery", requireState: true);
    }

    [MenuItem("Tools/Ravine/Lighting/Stage D/Build D0 (existing settings)")]
    private static void MenuD0() => BuildInteractive(Variant.D0);
    [MenuItem("Tools/Ravine/Lighting/Stage D/Build D1 (batching off, Raw buffers)")]
    private static void MenuD1() => BuildInteractive(Variant.D1);
    [MenuItem("Tools/Ravine/Lighting/Stage D/Build D2 (D1 + Surface Cache)")]
    private static void MenuD2() => BuildInteractive(Variant.D2);
    [MenuItem("Tools/Ravine/Lighting/Stage D/Restore project settings")]
    private static void MenuRestore() => Restore("manual", requireState: false);

    [MenuItem("Tools/Ravine/Lighting/Stage D/Check capabilities")]
    public static void CheckCapabilities()
    {
        var snapshot = Capture();
        Debug.Log($"Stage D capabilities: Unity {Application.unityVersion}, URP {UrpVersion()}, " +
            $"static batching {snapshot.staticBatching}, mesh buffer target {snapshot.meshBufferTarget}, " +
            $"D0 expectation {D0Mismatch(snapshot) ?? "met"}, SCGI feature {(FindFeatureType() != null ? FindFeatureType().FullName : "absent")}, " +
            $"renderer {RendererPath} {(AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath) != null ? "present" : "missing")}");
    }

    private static void BuildInteractive(Variant variant)
    {
        string folder = EditorUtility.SaveFolderPanel($"Output folder for {variant}", "", variant.ToString());
        if (!string.IsNullOrEmpty(folder)) Build(variant, folder, false);
    }

    public static void BuildFromCommandLine()
    {
        string variant = Arg("-stageDVariant"), output = Arg("-stageDOut");
        bool ok = Enum.TryParse(variant, out Variant parsed) && !string.IsNullOrEmpty(output) &&
            Build(parsed, output, Array.IndexOf(Environment.GetCommandLineArgs(), "-stageDAbort") >= 0);
        EditorApplication.Exit(ok ? 0 : 1);
    }

    public static bool Build(Variant variant, string outputFolder, bool abortAfterApply)
    {
        if (EditorApplication.isPlaying || BuildPipeline.isBuildingPlayer) return false;
        if (File.Exists(StatePath)) Restore("previous run", requireState: true);
        Snapshot original = Capture();
        string mismatch = D0Mismatch(original);
        if (mismatch != null) Debug.LogWarning($"Stage D: the project differs from the expected D0 settings: {mismatch}");
        if (variant == Variant.D2 && FindFeatureType() == null)
        {
            Debug.LogError("Stage D: no Surface Cache renderer feature in the installed URP. D2 was not built.");
            return false;
        }

        Directory.CreateDirectory(outputFolder);
        bool success = false;
        try
        {
            if (variant != Variant.D0)
            {
                // The state file exists before the first change so an interrupted editor can undo it.
                File.WriteAllText(StatePath, JsonUtility.ToJson(original));
                Apply(variant);
            }
            if (abortAfterApply)
            {
                Debug.LogWarning("Stage D: simulated interruption. Settings stay changed until the next editor start restores them.");
                AssetDatabase.SaveAssets();
                return false;
            }
            string manifest = Path.Combine(outputFolder, "stageD-manifest.json");
            File.WriteAllText(manifest, Manifest(variant, original, mismatch));
            var options = new BuildPlayerOptions
            {
                scenes = EnabledScenes(),
                locationPathName = Path.Combine(outputFolder, "TheRavine.exe"),
                target = Target,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };
            BuildSummary summary = BuildPipeline.BuildPlayer(options).summary;
            success = summary.result == BuildResult.Succeeded;
            if (!success) Debug.LogError($"Stage D {variant}: build {summary.result}, {summary.totalErrors} errors.");
        }
        catch (Exception e)
        {
            Debug.LogError($"Stage D {variant}: {e}");
        }
        finally
        {
            if (!abortAfterApply && variant != Variant.D0) Restore($"{variant} build", requireState: true);
        }
        return success;
    }

    private static void Apply(Variant variant)
    {
        PlayerSettings.GetBatchingForPlatform(Target, out _, out bool dynamic);
        PlayerSettings.SetBatchingForPlatform(Target, false, dynamic);
        using (var graphics = new SerializedObject(LoadSettings(GraphicsAsset)))
        {
            SerializedProperty property = graphics.FindProperty("m_DefaultMeshBufferTarget");
            property.intValue = RawBufferValue(property);
            graphics.ApplyModifiedPropertiesWithoutUndo();
        }
        if (variant == Variant.D2) InstallSurfaceCache();
        AssetDatabase.SaveAssets();
    }

    private static int RawBufferValue(SerializedProperty property)
    {
        if (property.propertyType == SerializedPropertyType.Enum && property.enumNames.Length > 0)
        {
            int index = Array.FindIndex(property.enumNames, n => string.Equals(n, "Raw", StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new BuildFailedException("Default Mesh Buffer Target has no Raw entry.");
            return index;
        }
        return (int)GraphicsBuffer.Target.Raw;
    }

    // Clones the renderer and the URP assets that use it, adds the Surface Cache feature to the clone and points
    // the default pipeline and each quality level at the clones. The tracked assets stay untouched.
    private static void InstallSurfaceCache()
    {
        Type featureType = FindFeatureType();
        if (!AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.CreateFolder("Assets", "_StageDTemp");
        string rendererClone = $"{TempFolder}/Renderer.asset";
        if (!AssetDatabase.CopyAsset(RendererPath, rendererClone)) throw new BuildFailedException("Cannot clone the renderer.");
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererClone);

        using (var data = new SerializedObject(renderer))
        {
            SerializedProperty features = data.FindProperty("m_RendererFeatures");
            SerializedProperty ids = data.FindProperty("m_RendererFeatureMap");
            if (features == null || ids == null || features.arraySize != ids.arraySize)
                throw new BuildFailedException("Unexpected URP renderer feature layout.");
            var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(featureType);
            feature.name = "Stage D Surface Cache";
            AssetDatabase.AddObjectToAsset(feature, renderer);
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id) || id == 0)
                throw new BuildFailedException("Cannot determine the local identifier of the Surface Cache feature.");
            int index = features.arraySize;
            features.arraySize = ids.arraySize = index + 1;
            features.GetArrayElementAtIndex(index).objectReferenceValue = feature;
            ids.GetArrayElementAtIndex(index).longValue = id;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorUtility.SetDirty(renderer);

        var clones = new Dictionary<string, RenderPipelineAsset>();
        RenderPipelineAsset Clone(RenderPipelineAsset source)
        {
            if (source == null) return null;
            string path = AssetDatabase.GetAssetPath(source);
            if (clones.TryGetValue(path, out var existing)) return existing;
            string target = $"{TempFolder}/{clones.Count}_{Path.GetFileName(path)}";
            if (!AssetDatabase.CopyAsset(path, target)) throw new BuildFailedException($"Cannot clone {path}.");
            var clone = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(target);
            using (var asset = new SerializedObject(clone))
            {
                SerializedProperty list = asset.FindProperty("m_RendererDataList");
                for (int i = 0; i < list.arraySize; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = renderer;
                asset.ApplyModifiedPropertiesWithoutUndo();
            }
            clones[path] = clone;
            return clone;
        }

        using (var graphics = new SerializedObject(LoadSettings(GraphicsAsset)))
        {
            SerializedProperty pipeline = graphics.FindProperty("m_CustomRenderPipeline");
            pipeline.objectReferenceValue = Clone(pipeline.objectReferenceValue as RenderPipelineAsset);
            graphics.ApplyModifiedPropertiesWithoutUndo();
        }
        using (var quality = new SerializedObject(LoadSettings(QualityAsset)))
        {
            SerializedProperty levels = quality.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize; i++)
            {
                SerializedProperty pipeline = levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline");
                pipeline.objectReferenceValue = Clone(pipeline.objectReferenceValue as RenderPipelineAsset);
            }
            quality.ApplyModifiedPropertiesWithoutUndo();
        }
        AssetDatabase.SaveAssets();
    }

    private static Snapshot Capture()
    {
        var snapshot = new Snapshot();
        PlayerSettings.GetBatchingForPlatform(Target, out snapshot.staticBatching, out snapshot.dynamicBatching);
        using (var graphics = new SerializedObject(LoadSettings(GraphicsAsset)))
        {
            snapshot.meshBufferTarget = graphics.FindProperty("m_DefaultMeshBufferTarget").intValue;
            snapshot.defaultPipeline = PathOf(graphics.FindProperty("m_CustomRenderPipeline"));
        }
        using (var quality = new SerializedObject(LoadSettings(QualityAsset)))
        {
            SerializedProperty levels = quality.FindProperty("m_QualitySettings");
            snapshot.qualityPipelines = new string[levels.arraySize];
            for (int i = 0; i < levels.arraySize; i++)
                snapshot.qualityPipelines[i] = PathOf(levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline"));
        }
        return snapshot;
    }

    private static void Restore(string reason, bool requireState)
    {
        if (!File.Exists(StatePath))
        {
            if (!requireState) Debug.Log("Stage D: nothing to restore.");
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
        {
            EditorApplication.delayCall += () => Restore(reason, requireState);
            return;
        }
        var original = JsonUtility.FromJson<Snapshot>(File.ReadAllText(StatePath));
        PlayerSettings.SetBatchingForPlatform(Target, original.staticBatching, original.dynamicBatching);
        using (var graphics = new SerializedObject(LoadSettings(GraphicsAsset)))
        {
            graphics.FindProperty("m_DefaultMeshBufferTarget").intValue = original.meshBufferTarget;
            graphics.FindProperty("m_CustomRenderPipeline").objectReferenceValue = Load(original.defaultPipeline);
            graphics.ApplyModifiedPropertiesWithoutUndo();
        }
        using (var quality = new SerializedObject(LoadSettings(QualityAsset)))
        {
            SerializedProperty levels = quality.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize && i < original.qualityPipelines.Length; i++)
                levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline").objectReferenceValue = Load(original.qualityPipelines[i]);
            quality.ApplyModifiedPropertiesWithoutUndo();
        }
        if (AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.DeleteAsset(TempFolder);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Snapshot now = Capture();
        bool same = now.staticBatching == original.staticBatching && now.dynamicBatching == original.dynamicBatching &&
            now.meshBufferTarget == original.meshBufferTarget && now.defaultPipeline == original.defaultPipeline &&
            string.Join("|", now.qualityPipelines) == string.Join("|", original.qualityPipelines);
        if (same)
        {
            File.Delete(StatePath);
            Debug.Log($"Stage D: project settings restored ({reason}).");
        }
        else Debug.LogError($"Stage D: restore after {reason} did not reproduce the original settings. The snapshot stays in {StatePath}.");
    }

    private static string D0Mismatch(Snapshot snapshot)
    {
        var problems = new List<string>();
        if (!snapshot.staticBatching) problems.Add("static batching is off");
        if (snapshot.meshBufferTarget != 0) problems.Add($"mesh buffer target is {snapshot.meshBufferTarget}, expected the original 0");
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    private static string Manifest(Variant variant, Snapshot original, string mismatch)
    {
        Snapshot effective = Capture();
        var renderers = new List<string>();
        var active = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
        string rendererPath = variant == Variant.D2 ? $"{TempFolder}/Renderer.asset" : RendererPath;
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
        if (data != null)
            foreach (var feature in data.rendererFeatures) renderers.Add(feature == null ? "null" : $"{feature.GetType().Name}:{feature.isActive}");
        return JsonUtility.ToJson(new ManifestData
        {
            variant = variant.ToString(),
            commit = Git("rev-parse HEAD"),
            dirty = Git("status --porcelain Assets ProjectSettings Packages").Length > 0,
            unity = Application.unityVersion,
            urp = UrpVersion(),
            originalStaticBatching = original.staticBatching,
            originalMeshBufferTarget = original.meshBufferTarget,
            effectiveStaticBatching = effective.staticBatching,
            effectiveMeshBufferTarget = effective.meshBufferTarget,
            defaultPipeline = effective.defaultPipeline,
            qualityPipelines = effective.qualityPipelines,
            rendererFeatures = renderers.ToArray(),
            d0Mismatch = mismatch ?? string.Empty,
            activePipelineName = active != null ? active.name : string.Empty
        }, true);
    }

    [Serializable]
    private sealed class ManifestData
    {
        public string variant, commit, unity, urp, defaultPipeline, d0Mismatch, activePipelineName;
        public bool dirty, originalStaticBatching, effectiveStaticBatching;
        public int originalMeshBufferTarget, effectiveMeshBufferTarget;
        public string[] qualityPipelines, rendererFeatures;
    }

    private static Type FindFeatureType()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!assembly.GetName().Name.StartsWith("Unity.RenderPipelines", StringComparison.Ordinal)) continue;
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = Array.FindAll(e.Types, t => t != null); }
            foreach (Type type in types)
                if (!type.IsAbstract && type.Name.IndexOf("SurfaceCache", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    typeof(ScriptableRendererFeature).IsAssignableFrom(type)) return type;
        }
        return null;
    }

    private static string UrpVersion() =>
        UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UniversalRenderPipeline).Assembly)?.version ?? "unknown";

    private static UnityEngine.Object LoadSettings(string path)
    {
        UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
        if (all == null || all.Length == 0) throw new BuildFailedException($"Cannot load {path}.");
        return all[0];
    }

    private static string PathOf(SerializedProperty property) =>
        property.objectReferenceValue != null ? AssetDatabase.GetAssetPath(property.objectReferenceValue) : string.Empty;

    private static RenderPipelineAsset Load(string path) =>
        string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(path);

    private static string[] EnabledScenes() => Array.ConvertAll(
        Array.FindAll(EditorBuildSettings.scenes, s => s.enabled), s => s.path);

    private static string Arg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Git(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("git", arguments)
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
            });
            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(5000);
            return output;
        }
        catch { return string.Empty; }
    }
}
