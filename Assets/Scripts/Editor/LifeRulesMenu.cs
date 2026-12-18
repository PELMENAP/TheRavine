using UnityEditor;
using UnityEngine;

public static class LifeRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string TargetPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Life.asset";

    [MenuItem("Tools/Ravine/Rules/Create Life Variant")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Life rules: the base asset is missing at " + SourcePath);
            return;
        }

        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(TargetPath);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, TargetPath))
            {
                Debug.LogError("Life rules: cannot copy " + SourcePath + " to " + TargetPath);
                return;
            }
            target = AssetDatabase.LoadAssetAtPath<SimulationRules>(TargetPath);
        }
        else
        {
            string name = target.name;
            EditorUtility.CopySerialized(source, target);
            target.name = name;
        }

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
