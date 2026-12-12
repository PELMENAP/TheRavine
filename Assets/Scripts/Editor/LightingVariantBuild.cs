using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

// Stage D standalone variants. All variants use private copies with the same AO feature. D1 and D2 change project settings for the duration of
// one build and put the original back afterwards, also after a failure, a cancelled build or a killed editor:
// the snapshot is written to Library before the first change and replayed by InitializeOnLoad on the next start.
//   D0: static batching and mesh buffer target as found, no SCGI.
//   D1: static batching off, default mesh buffer target Raw, no SCGI.
//   D2: D1 plus Surface Cache on a cloned renderer, referenced by cloned URP assets (originals are never edited).
//   E1: D0 settings, AO and opaque SSR on the renderer at index 0, plus an AO-only control renderer at index 1 that is never selected
//       and only keeps the SSR-off shader variants (see Apply).
// Batch mode: -executeMethod LightingVariantBuild.BuildFromCommandLine -stageDVariant D0|D1|D2|E1 -stageDOut <dir> [-stageDAbort]
[InitializeOnLoad]
public static class LightingVariantBuild
{
    public enum Variant { D0, D1, D2, E1 }

    [Serializable]
    private sealed class Snapshot
    {
        public bool staticBatching;
        public int meshBufferTarget;
        public string defaultPipeline;
        public string[] qualityPipelines;
        public string folder, folderGuid;
        public List<string> copies = new();
        public bool dirty;
    }

    private const string StatePath = "Library/StageDLightingState.json";
    private const string Prefix = "Assets/_StageD_";
    internal static bool PreparingVariant { get; private set; }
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
    [MenuItem("Tools/Ravine/Lighting/Stage E/Build E1 (opaque reflections)")]
    private static void MenuE1() => BuildInteractive(Variant.E1);
    [MenuItem("Tools/Ravine/Lighting/Stage D/Restore project settings")]
    private static void MenuRestore() => Restore("manual", requireState: false);

    [MenuItem("Tools/Ravine/Lighting/Stage D/Check capabilities")]
    public static void CheckCapabilities()
    {
        var snapshot = Capture();
        Debug.Log($"Stage D capabilities: Unity {Application.unityVersion}, URP {UrpVersion()}, " +
            $"static batching {snapshot.staticBatching}, mesh buffer target {snapshot.meshBufferTarget}, " +
            $"D0 expectation {D0Mismatch(snapshot) ?? "met"}, SCGI feature {typeof(SurfaceCacheBinding).Name}, " +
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
        if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer || PreparingVariant ||
            !Enum.IsDefined(typeof(Variant), variant)) return false;
        if (File.Exists(StatePath)) Restore("previous run", requireState: true);
        if (File.Exists(StatePath)) return false;
        Snapshot original = Capture();
        original.dirty = Git("status --porcelain Assets ProjectSettings Packages").Length > 0;
        string mismatch = D0Mismatch(original);
        if (mismatch != null) Debug.LogWarning($"Stage D: the project differs from the expected D0 settings: {mismatch}");
        Directory.CreateDirectory(outputFolder);
        bool success = false;
        try
        {
            PreparingVariant = true;
            original.folder = Prefix + Guid.NewGuid().ToString("N");
            if (Directory.Exists(original.folder)) throw new BuildFailedException("Stage D folder collision.");
            original.folderGuid = AssetDatabase.CreateFolder("Assets", Path.GetFileName(original.folder));
            if (string.IsNullOrEmpty(original.folderGuid) || AssetDatabase.GUIDToAssetPath(original.folderGuid) != original.folder)
                throw new BuildFailedException("Cannot create isolated Stage D folder.");
            SaveState(original);
            Apply(variant, original);
            if (abortAfterApply)
            {
                Debug.LogWarning("Stage D: simulated interruption. Settings stay changed until the next editor start restores them.");
                AssetDatabase.SaveAssets();
                return false;
            }
            string manifest = Path.Combine(outputFolder, "stageD-manifest.json");
            string manifestData = Manifest(variant, original, mismatch);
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
            if (success) File.WriteAllText(manifest, manifestData);
            else Debug.LogError($"Stage D {variant}: build {summary.result}, {summary.totalErrors} errors.");
        }
        catch (Exception e)
        {
            Debug.LogError($"Stage D {variant}: {e}");
        }
        finally
        {
            PreparingVariant = false;
            if (!abortAfterApply) Restore($"{variant} build", requireState: true);
        }
        return success && !File.Exists(StatePath);
    }

    private static void SaveState(Snapshot state)
    {
        const string pending = StatePath + ".tmp";
        File.WriteAllText(pending, JsonUtility.ToJson(state));
        if (File.Exists(StatePath)) File.Replace(pending, StatePath, null);
        else File.Move(pending, StatePath);
    }

    private static void Copy(Snapshot state, string source, string destination)
    {
        if (!AssetDatabase.CopyAsset(source, destination)) throw new BuildFailedException($"Cannot clone {source}.");
        string guid = AssetDatabase.AssetPathToGUID(destination);
        if (string.IsNullOrEmpty(guid)) throw new BuildFailedException($"Missing GUID for {destination}.");
        state.copies.Add(guid);
        SaveState(state);
    }

    private static void Apply(Variant variant, Snapshot state)
    {
        if (variant == Variant.D1 || variant == Variant.D2)
        {
            PlayerSettings.SetStaticBatchingForPlatform(Target, false);
            EditorGraphicsSettings.defaultMeshBufferTarget = DefaultMeshBufferTarget.Raw;
        }
        string rendererClone = $"{state.folder}/Renderer.asset";
        Copy(state, RendererPath, rendererClone);
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererClone);
        GraphicsProfileSetup.EnsureAmbientOcclusion(renderer);
        RejectExperimentalLighting(renderer);
        if (variant == Variant.D2)
            GraphicsProfileSetup.AddFeature<SurfaceCacheBinding>(renderer, "Stage D Surface Cache");
        UniversalRendererData control = null;
        if (variant == Variant.E1)
        {
            GraphicsProfileSetup.AddFeature<RavineReflections>(renderer, "Stage E Reflections");
            // URP prefilters per pipeline asset. When every renderer of an asset has the SSR feature and unused variants are
            // stripped, ShaderBuildPreprocessor selects only the _SCREEN_SPACE_REFLECTION variant (everyRendererHasSSR,
            // ShaderBuildPreprocessor.cs 738-756 and 1239-1248). Transparent draws run with the keyword off while the mode is
            // opaques only (DrawObjectsPass.cs 364-366), so the water would find no variant. A second, never selected renderer
            // without SSR keeps both variants. It is the D0 renderer with AO and sits behind the SSR renderer at index 1.
            string controlClone = $"{state.folder}/ControlRenderer.asset";
            Copy(state, RendererPath, controlClone);
            control = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(controlClone);
            GraphicsProfileSetup.EnsureAmbientOcclusion(control);
            RejectExperimentalLighting(control);
        }
        InstallPipelines(state, renderer, control);
    }

    private static void RejectExperimentalLighting(UniversalRendererData renderer)
    {
        foreach (var existing in renderer.rendererFeatures)
            if (existing is SurfaceCacheGIRendererFeature || existing is ScreenSpaceReflectionRendererFeature)
                throw new BuildFailedException("The control renderer already contains experimental lighting.");
    }

    private static void InstallPipelines(Snapshot state, UniversalRendererData renderer, UniversalRendererData control)
    {
        var clones = new Dictionary<string, RenderPipelineAsset>();
        RenderPipelineAsset Clone(RenderPipelineAsset source)
        {
            if (source == null) return null;
            string path = AssetDatabase.GetAssetPath(source);
            if (clones.TryGetValue(path, out var existing)) return existing;
            string target = $"{state.folder}/{clones.Count}_{Path.GetFileName(path)}";
            Copy(state, path, target);
            var clone = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(target);
            using (var asset = new SerializedObject(clone))
            {
                SerializedProperty list = asset.FindProperty("m_RendererDataList");
                if (list == null || list.arraySize != 1 || PathOf(list.GetArrayElementAtIndex(0)) != RendererPath)
                    throw new BuildFailedException($"Unexpected renderer configuration in {path}.");
                list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                if (control != null)
                {
                    // Index 0 stays the default renderer, so cameras that select -1 or 0 keep the SSR renderer.
                    SerializedProperty defaultIndex = asset.FindProperty("m_DefaultRendererIndex");
                    if (defaultIndex == null || defaultIndex.intValue != 0)
                        throw new BuildFailedException($"Unexpected default renderer index in {path}.");
                    list.arraySize = 2;
                    list.GetArrayElementAtIndex(1).objectReferenceValue = control;
                }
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
        snapshot.staticBatching = PlayerSettings.GetStaticBatchingForPlatform(Target);
        snapshot.meshBufferTarget = (int)EditorGraphicsSettings.defaultMeshBufferTarget;
        using (var graphics = new SerializedObject(LoadSettings(GraphicsAsset)))
        {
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
        if (PreparingVariant) return;
        if (!File.Exists(StatePath))
        {
            if (!requireState) Debug.Log("Stage D: nothing to restore.");
            return;
        }
        // Default Mesh Buffer Target cannot change in Play mode: wait for edit mode instead of throwing.
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            void OnMode(PlayModeStateChange change)
            {
                if (change != PlayModeStateChange.EnteredEditMode) return;
                EditorApplication.playModeStateChanged -= OnMode;
                Restore(reason, requireState);
            }
            EditorApplication.playModeStateChanged += OnMode;
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
        {
            EditorApplication.delayCall += () => Restore(reason, requireState);
            return;
        }
        var original = JsonUtility.FromJson<Snapshot>(File.ReadAllText(StatePath));
        if (original == null || original.qualityPipelines == null ||
            original.qualityPipelines.Length != QualitySettings.names.Length ||
            (!string.IsNullOrEmpty(original.defaultPipeline) && Load(original.defaultPipeline) == null) ||
            Array.Exists(original.qualityPipelines, path => !string.IsNullOrEmpty(path) && Load(path) == null))
            throw new BuildFailedException("Cannot safely restore the Stage D snapshot.");
        PlayerSettings.SetStaticBatchingForPlatform(Target, original.staticBatching);
        EditorGraphicsSettings.defaultMeshBufferTarget = (DefaultMeshBufferTarget)original.meshBufferTarget;
        using (var graphics = new SerializedObject(LoadSettings(GraphicsAsset)))
        {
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
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Snapshot now = Capture();
        bool same = now.staticBatching == original.staticBatching &&
            now.meshBufferTarget == original.meshBufferTarget && now.defaultPipeline == original.defaultPipeline &&
            string.Join("|", now.qualityPipelines) == string.Join("|", original.qualityPipelines);
        if (same)
        {
            CleanCopies(original);
            File.Delete(StatePath);
            Debug.Log($"Stage D: project settings restored ({reason}).");
        }
        else Debug.LogError($"Stage D: restore after {reason} did not reproduce the original settings. The snapshot stays in {StatePath}.");
    }

    private static void CleanCopies(Snapshot state)
    {
        // Old snapshots have no ownership record. Never delete their shared folder.
        if (string.IsNullOrEmpty(state.folder)) return;
        if (!state.folder.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(state.folder.Substring(Prefix.Length), "N", out _) ||
            string.IsNullOrEmpty(state.folderGuid) || AssetDatabase.GUIDToAssetPath(state.folderGuid) != state.folder)
            throw new BuildFailedException("Stage D temporary folder ownership could not be verified.");

        for (int i = state.copies.Count - 1; i >= 0; i--)
        {
            string path = AssetDatabase.GUIDToAssetPath(state.copies[i]);
            if (string.IsNullOrEmpty(path)) continue;
            if (!path.StartsWith(state.folder + "/", StringComparison.Ordinal) ||
                AssetDatabase.IsValidFolder(path) || !AssetDatabase.DeleteAsset(path))
                throw new BuildFailedException($"Cannot clean up Stage D copy {path}.");
        }
        if (Directory.GetFileSystemEntries(state.folder).Length == 0)
        {
            if (!AssetDatabase.DeleteAsset(state.folder)) throw new BuildFailedException("Cannot remove empty Stage D folder.");
        }
        else Debug.LogWarning($"Preserving unowned files in {state.folder}.");
    }

    private static string D0Mismatch(Snapshot snapshot)
    {
        var problems = new List<string>();
        if (!snapshot.staticBatching) problems.Add("static batching is off");
        if (snapshot.meshBufferTarget != (int)DefaultMeshBufferTarget.None) problems.Add($"mesh buffer target is {(DefaultMeshBufferTarget)snapshot.meshBufferTarget}, expected None");
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    private static string Manifest(Variant variant, Snapshot original, string mismatch)
    {
        Snapshot effective = Capture();
        var renderers = new List<string>();
        var active = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
        string rendererPath = $"{original.folder}/Renderer.asset";
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
        if (data != null)
            foreach (var feature in data.rendererFeatures) renderers.Add(feature == null ? "null" : $"{feature.GetType().Name}:{feature.isActive}");
        var controlData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>($"{original.folder}/ControlRenderer.asset");
        if (controlData != null)
            foreach (var feature in controlData.rendererFeatures) renderers.Add(feature == null ? "control:null" : $"control:{feature.GetType().Name}:{feature.isActive}");
        return JsonUtility.ToJson(new ManifestData
        {
            variant = variant.ToString(),
            commit = Git("rev-parse HEAD"),
            dirty = original.dirty,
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
