using UnityEditor;
using UnityEngine;

// A rules variant for an A/B run against the base rules: the same world with a gentler starvation.
public static class FedRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string FedPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Fed.asset";
    public const float StarvationDamage = 3f;

    [MenuItem("Tools/Ravine/Rules/Create Fed Variant")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Fed rules: the base asset is missing at " + SourcePath);
            return;
        }

        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(FedPath);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, FedPath))
            {
                Debug.LogError("Fed rules: cannot copy " + SourcePath + " to " + FedPath);
                return;
            }
            target = AssetDatabase.LoadAssetAtPath<SimulationRules>(FedPath);
        }
        else
        {
            string name = target.name;
            EditorUtility.CopySerialized(source, target);
            target.name = name;
        }

        var so = new SerializedObject(target);
        var damage = so.FindProperty("starvationDamage");
        if (damage == null)
        {
            Debug.LogError("Fed rules: starvationDamage is missing");
            return;
        }

        damage.floatValue = StarvationDamage;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();
        Debug.Log("Fed rules written to " + FedPath);
    }
}
