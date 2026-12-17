using UnityEditor;
using UnityEngine;

public static class StressRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string HabitPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.StressHabit.asset";

    [MenuItem("Tools/Ravine/Rules/Create Stress Variants")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Stress rules: the base asset is missing at " + SourcePath);
            return;
        }

        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(HabitPath);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, HabitPath))
            {
                Debug.LogError("Stress rules: cannot copy " + SourcePath + " to " + HabitPath);
                return;
            }
            target = AssetDatabase.LoadAssetAtPath<SimulationRules>(HabitPath);
        }
        else
        {
            string name = target.name;
            EditorUtility.CopySerialized(source, target);
            target.name = name;
        }

        var so = new SerializedObject(target);
        if (!SetFloat(so, "stressDiscountMul", 0f) || !SetFloat(so, "stressLrMul", 0f) || !SetFloat(so, "stressHabitMul", 1f)
            || !SetBool(so, "stressSourcesEnabled", true) || !SetBool(so, "simulationLogEnabled", true)) return;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();
        Debug.Log("Stress rules written to " + HabitPath);
    }

    private static bool SetFloat(SerializedObject so, string field, float value)
    {
        var property = so.FindProperty(field);
        if (property == null) return Missing(field);
        property.floatValue = value;
        return true;
    }

    private static bool SetBool(SerializedObject so, string field, bool value)
    {
        var property = so.FindProperty(field);
        if (property == null) return Missing(field);
        property.boolValue = value;
        return true;
    }

    private static bool Missing(string field)
    {
        Debug.LogError("Stress rules: unknown field " + field);
        return false;
    }
}
