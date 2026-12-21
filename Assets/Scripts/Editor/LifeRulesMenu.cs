using UnityEditor;
using UnityEngine;

public static class LifeRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string TargetPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Life.asset";
    private const string FastPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.LifeFast.asset";
    private const float FastTimeScale = 4f;

    // A chunk holds at most 4095 cells (short occupancy encoding), so 49 chunks hold at most 200,655.
    // Targets above that need more loaded chunks; they are not clamped to 49-chunk assets.
    private const int AssumedChunks = 49;
    private const int MaxCellsPerChunk = 4095;
    private const int MaxAssumedCells = AssumedChunks * MaxCellsPerChunk;

    private static readonly (int cells, string name, int critterCapacity, int critterFounders)[] Loads =
    {
        (50000, "LifeLoad50k", 4096, 12),
        (100000, "LifeLoad100k", 8192, 16),
        (MaxAssumedCells, "LifeLoad200k", 16384, 24),
    };

    private static string LoadPath(string name) => "Assets/Scripts/EntitySystem/AI/SimulationRules." + name + ".asset";

    [MenuItem("Tools/Ravine/Rules/Create Life Variant")]
    public static void CreateOrUpdate()
    {
        var target = Copy(SourcePath, TargetPath);
        if (target == null) return;

        var so = new SerializedObject(target);
        if (!SetBool(so, "biosphereEnabled", true) | !SetBool(so, "biosphereViewEnabled", true)
            | !SetBool(so, "crittersEnabled", true) | !SetBool(so, "critterViewEnabled", true)
            | !SetBool(so, "simulationLogEnabled", true)
            | !SetInt(so, "biosphereFoundersPerChunk", 16) | !SetFloat(so, "biosphereReseedRate", 0.2f)
            | !SetInt(so, "critterFoundersPerChunk", 12) | !SetFloat(so, "critterReseedRate", 0.2f))
        {
            Debug.LogError("Life rules: a life field is missing");
            return;
        }

        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();
        Debug.Log("Life rules written to " + TargetPath);
        CreateFast();
    }

    // The life variant with the biosphere run faster, to watch spread and competition within a session.
    private static void CreateFast()
    {
        var fast = Copy(TargetPath, FastPath);
        if (fast == null) return;

        var so = new SerializedObject(fast);
        if (!SetFloat(so, "biosphereTimeScale", FastTimeScale))
        {
            Debug.LogError("Life rules: biosphereTimeScale is missing");
            return;
        }

        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(fast);
        AssetDatabase.SaveAssets();
        Debug.Log("Life fast rules written to " + FastPath);
    }

    [MenuItem("Tools/Ravine/Rules/Create Life Load Variants")]
    public static void CreateLoadVariants()
    {
        CreateOrUpdate();
        foreach (var load in Loads)
        {
            string path = LoadPath(load.name);
            var target = Copy(TargetPath, path);
            if (target == null) return;

            int perChunk = Mathf.Min(Mathf.CeilToInt(load.cells / (float)AssumedChunks), MaxCellsPerChunk);
            int effectiveCap = perChunk * AssumedChunks;
            if (load.cells > MaxAssumedCells)
                Debug.LogWarning($"Life load {load.name} target {load.cells} exceeds {AssumedChunks} chunks * {MaxCellsPerChunk} cells ({MaxAssumedCells}); capped at {effectiveCap}");
            var so = new SerializedObject(target);
            if (!SetInt(so, "biosphereMaxCellsPerChunk", perChunk) | !SetInt(so, "biosphereReseedMaxCells", perChunk)
                | !SetInt(so, "biosphereFoundersPerChunk", Mathf.Clamp(perChunk / 4, 16, 512))
                | !SetFloat(so, "biosphereReseedRate", 1f) | !SetBool(so, "biosphereReseedEmptyOnly", false)
                | !SetInt(so, "critterCapacity", load.critterCapacity)
                | !SetInt(so, "critterFoundersPerChunk", load.critterFounders)
                | !SetInt(so, "critterReseedMaxPerChunk", load.critterFounders * 2)
                | !SetFloat(so, "critterReseedRate", 0.5f)
                | !SetBool(so, "simulationLogEnabled", true) | !SetBool(so, "perfColumnsEnabled", true))
            {
                Debug.LogError("Life rules: a load field is missing");
                return;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
            Debug.Log($"Life load written to {path}: {perChunk} cells per chunk limit, {effectiveCap} max over {AssumedChunks} chunks (target {load.cells} cells)");
        }

        var sync = Copy(LoadPath("LifeLoad100k"), LoadPath("LifeLoad100kSync"));
        if (sync != null)
        {
            var syncObject = new SerializedObject(sync);
            if (SetBool(syncObject, "lifeJobsDeferred", false))
            {
                syncObject.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(sync);
            }
            else Debug.LogError("Life rules: lifeJobsDeferred is missing");
        }
        AssetDatabase.SaveAssets();
    }

    private static SimulationRules Copy(string sourcePath, string targetPath)
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(sourcePath);
        if (source == null)
        {
            Debug.LogError("Life rules: the source asset is missing at " + sourcePath);
            return null;
        }

        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(targetPath);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(sourcePath, targetPath))
            {
                Debug.LogError("Life rules: cannot copy " + sourcePath + " to " + targetPath);
                return null;
            }
            return AssetDatabase.LoadAssetAtPath<SimulationRules>(targetPath);
        }

        string name = target.name;
        EditorUtility.CopySerialized(source, target);
        target.name = name;
        return target;
    }

    private static bool SetBool(SerializedObject so, string field, bool value)
    {
        var p = so.FindProperty(field);
        if (p == null) return false;
        p.boolValue = value;
        return true;
    }

    private static bool SetInt(SerializedObject so, string field, int value)
    {
        var p = so.FindProperty(field);
        if (p == null) return false;
        p.intValue = value;
        return true;
    }

    private static bool SetFloat(SerializedObject so, string field, float value)
    {
        var p = so.FindProperty(field);
        if (p == null) return false;
        p.floatValue = value;
        return true;
    }
}
