using UnityEditor;
using UnityEngine;

public static class ReproductionRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string ConsentLowPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.ConsentLow.asset";
    private const string ConsentOffPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.ConsentOff.asset";

    [MenuItem("Tools/Ravine/Rules/Create Reproduction Variants")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Reproduction rules: the base asset is missing at " + SourcePath);
            return;
        }

        bool low = WriteVariant(source, ConsentLowPath, "mateConsentMinEnergy", 0.3f);
        bool off = WriteVariant(source, ConsentOffPath, "mateConsentEnabled", false);
        if (!low || !off) return;
        AssetDatabase.SaveAssets();
        Debug.Log("Reproduction rules written to " + ConsentLowPath + " and " + ConsentOffPath);
    }

    private static bool WriteVariant(SimulationRules source, string path, string field, object value)
    {
        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(path);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, path))
            {
                Debug.LogError("Reproduction rules: cannot copy " + SourcePath + " to " + path);
                return false;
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
        var property = so.FindProperty(field);
        if (property == null)
        {
            Debug.LogError("Reproduction rules: unknown field " + field);
            return false;
        }
        if (value is float f) property.floatValue = f;
        else property.boolValue = (bool)value;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        return true;
    }
}
