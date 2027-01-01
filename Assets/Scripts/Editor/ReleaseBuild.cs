using System;
using System.IO;
using System.Linq;
using TheRavine.Base;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ReleaseBuild
{
    private const string Version = "0.2.0";
    private const string Output = "build/release-player";
    private static readonly string[] Scenes =
        { "Assets/Scenes/Menu.unity", "Assets/Scenes/Main_game 1/FirstAct.unity" };

    [MenuItem("Tools/TheRavine/Release/Apply 0.2.0 settings")]
    public static void Configure()
    {
        PlayerSettings.bundleVersion = Version;
        EditorUserBuildSettings.development = false;
        EditorUserBuildSettings.allowDebugging = false;
        AssetDatabase.SaveAssets();
    }

    public static void Validate(string version, string[] scenes, BuildOptions options)
    {
        if (version != Version || !Scenes.SequenceEqual(scenes) || options != BuildOptions.StrictMode)
            throw new BuildFailedException($"Expected {Version}, Menu then FirstAct and StrictMode only.");
    }

    public static void ValidateStartup()
    {
        Validate(Version, EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            BuildOptions.StrictMode);
        foreach (string path in new[] { "Objects/Fader.prefab", "Localization/en.txt", "Localization/ru.txt",
            "UI/DesignTokens.uss", "UI/Menu.uss", "UI/Fonts/Inter.ttf", "UI/Fonts/SourceCodePro-Regular.ttf" })
            if (!AssetDatabase.LoadMainAssetAtPath("Assets/Resources/" + path))
                throw new BuildFailedException("Missing resource " + path);
        var fader = Resources.Load<FaderOnTransit>("Objects/Fader");
        if (!fader || !fader.GetFaderCamera())
            throw new BuildFailedException("Missing transition controller.");
        CheckScene<MenuMainScript>(Scenes[0], "cameraData", "gameSceneIndex", 1);
        CheckScene<Bootstrap>(Scenes[1], "gameStateMachine", "isTest", 0);
    }

    private static void CheckScene<T>(string path, string reference, string field, int expected) where T : MonoBehaviour
    {
        var scene = EditorSceneManager.OpenPreviewScene(path);
        try
        {
            var entry = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>())
                .Single(c => c.enabled && c.gameObject.activeInHierarchy);
            using var data = new SerializedObject(entry);
            var value = data.FindProperty(field);
            int actual = value.propertyType == SerializedPropertyType.Boolean ? Convert.ToInt32(value.boolValue) : value.intValue;
            var dependency = data.FindProperty(reference).objectReferenceValue;
            if (!dependency || actual != expected)
                throw new BuildFailedException($"Check {reference} and {field} in {path}.");
            if (dependency is GameStateMachine machine) CheckServices(machine);
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    private static void CheckServices(GameStateMachine machine)
    {
        using var data = new SerializedObject(machine);
        foreach (string name in new[] { "scriptsLoadedOnBootstrapState", "scriptsLoadedOnInitialState", "scriptsLoadedOnLoadingState" })
        {
            var services = data.FindProperty(name);
            if (services.arraySize == 0) throw new BuildFailedException("Empty startup stage: " + name);
            for (int i = 0; i < services.arraySize; i++)
            {
                var service = services.GetArrayElementAtIndex(i).objectReferenceValue;
                if (!service || service is not ISetAble)
                    throw new BuildFailedException($"Invalid startup service {name}[{i}]");
            }
        }
    }

    public static void Run()
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        if (target != BuildTarget.StandaloneWindows64 && target != BuildTarget.StandaloneLinux64 ||
            !BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
            throw new BuildFailedException("Unsupported or missing desktop module: " + target);
        if (Application.unityVersion != "6000.7.1f1" ||
            PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.IL2CPP ||
            EditorUserBuildSettings.standaloneBuildSubtarget != StandaloneBuildSubtarget.Player ||
            LightingVariantBuild.PreparingVariant || File.Exists("Library/StageDLightingState.json"))
            throw new BuildFailedException("Expected Unity 6000.7.1f1 and a standard IL2CPP desktop Player.");
        if (Directory.Exists(Output) || File.Exists(Output) || File.Exists("build/release-report.txt"))
            throw new BuildFailedException("Output already exists: " + Output);
        ValidateStartup();
        string version = PlayerSettings.bundleVersion;
        if (version != "0.1.0" && version != Version)
            throw new BuildFailedException("Unexpected source version: " + version);
        bool development = EditorUserBuildSettings.development;
        bool debugging = EditorUserBuildSettings.allowDebugging;
        bool timing = PlayerSettings.enableFrameTimingStats;
        try
        {
            Configure();
            var build = new BuildPlayerOptions
            {
                scenes = Scenes.ToArray(),
                target = target,
                targetGroup = BuildTargetGroup.Standalone,
                subtarget = (int)StandaloneBuildSubtarget.Player,
                locationPathName = Output + (target == BuildTarget.StandaloneWindows64 ? "/TheRavine.exe" : "/TheRavine.x86_64"),
                options = BuildOptions.StrictMode
            };
            Validate(PlayerSettings.bundleVersion, build.scenes, build.options);
            if (EditorUserBuildSettings.development || EditorUserBuildSettings.allowDebugging)
                throw new BuildFailedException("Development or script debugging enabled.");
            Directory.CreateDirectory(Output);
            BuildSummary summary = BuildPipeline.BuildPlayer(build).summary;
            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0 || summary.platform != target ||
                !File.Exists(build.locationPathName))
                throw new BuildFailedException($"Player build {summary.result}, errors {summary.totalErrors}");
            Validate(PlayerSettings.bundleVersion, build.scenes, summary.options);
            File.WriteAllLines("build/release-report.txt", new[] { Version, Application.unityVersion,
                target.ToString(), summary.guid.ToString() });
        }
        finally
        {
            PlayerSettings.bundleVersion = version;
            PlayerSettings.enableFrameTimingStats = timing;
            EditorUserBuildSettings.development = development;
            EditorUserBuildSettings.allowDebugging = debugging;
            AssetDatabase.SaveAssets();
        }
    }
}
