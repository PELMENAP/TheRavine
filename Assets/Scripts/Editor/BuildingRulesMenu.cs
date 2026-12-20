using UnityEditor;
using UnityEngine;

public static class BuildingRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string BuildingsPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Buildings.asset";

    [MenuItem("Tools/Ravine/Rules/Create Building Variants")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Building rules: the base asset is missing at " + SourcePath);
            return;
        }

        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(BuildingsPath);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, BuildingsPath))
            {
                Debug.LogError("Building rules: cannot copy " + SourcePath + " to " + BuildingsPath);
                return;
            }
            target = AssetDatabase.LoadAssetAtPath<SimulationRules>(BuildingsPath);
        }
        else
        {
            string name = target.name;
            EditorUtility.CopySerialized(source, target);
            target.name = name;
        }

        var so = new SerializedObject(target);
        if (!SetBool(so, "buildingsEnabled", true) || !SetBool(so, "sheltersEnabled", true) || !SetBool(so, "simulationLogEnabled", true)) return;
        FounderBuildingTemplatesMenu.ListIn(so);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();
        Debug.Log("Building rules written to " + BuildingsPath);
    }

    private static bool SetBool(SerializedObject so, string field, bool value)
    {
        var property = so.FindProperty(field);
        if (property == null)
        {
            Debug.LogError("Building rules: unknown field " + field);
            return false;
        }
        property.boolValue = value;
        return true;
    }
}
