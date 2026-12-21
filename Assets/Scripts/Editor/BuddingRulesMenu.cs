using UnityEditor;
using UnityEngine;

// Rules variants for an A/B run of colony budding: a daughter colony instead of moving the nest, and both together.
public static class BuddingRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string BuddingPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Budding.asset";
    private const string BothPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.BuddingAndRelocation.asset";

    [MenuItem("Tools/Ravine/Rules/Create Budding Variants")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Budding rules: the base asset is missing at " + SourcePath);
            return;
        }

        Write(source, BuddingPath, false);
        Write(source, BothPath, true);
        AssetDatabase.SaveAssets();
    }

    private static void Write(SimulationRules source, string path, bool relocation)
    {
        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(path);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, path))
            {
                Debug.LogError("Budding rules: cannot copy " + SourcePath + " to " + path);
                return;
            }
            target = AssetDatabase.LoadAssetAtPath<SimulationRules>(path);
        }
        else
        {
            string name = target.name;
            EditorUtility.CopySerialized(source, target);
            target.name = name;
        }

        var so = new SerializedObject(target);
        var budding = so.FindProperty("buddingEnabled");
        var move = so.FindProperty("nestRelocationEnabled");
        var log = so.FindProperty("simulationLogEnabled");
        if (budding == null || move == null || log == null)
        {
            Debug.LogError("Budding rules: a budding or log field is missing");
            return;
        }

        budding.boolValue = true;
        move.boolValue = relocation;
        log.boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        Debug.Log("Budding rules written to " + path);
    }
}
