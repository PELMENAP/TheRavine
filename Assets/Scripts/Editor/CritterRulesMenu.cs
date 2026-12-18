using UnityEditor;
using UnityEngine;

public static class CritterRulesMenu
{
    private const string SourcePath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string AllPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Critters.asset";
    private const string GrazersPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.CritterGrazers.asset";

    [MenuItem("Tools/Ravine/Rules/Create Critter Variants")]
    public static void CreateOrUpdate()
    {
        var source = AssetDatabase.LoadAssetAtPath<SimulationRules>(SourcePath);
        if (source == null)
        {
            Debug.LogError("Critter rules: the base asset is missing at " + SourcePath);
            return;
        }

        Write(source, AllPath, 0);
        Write(source, GrazersPath, 1);
        AssetDatabase.SaveAssets();
    }

    private static void Write(SimulationRules source, string path, int speciesLimit)
    {
        var target = AssetDatabase.LoadAssetAtPath<SimulationRules>(path);
        if (target == null)
        {
            if (!AssetDatabase.CopyAsset(SourcePath, path))
            {
                Debug.LogError("Critter rules: cannot copy " + SourcePath + " to " + path);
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
        var enabled = so.FindProperty("crittersEnabled");
        var log = so.FindProperty("simulationLogEnabled");
        var species = so.FindProperty("critterSpecies");
        if (enabled == null || log == null || species == null)
        {
            Debug.LogError("Critter rules: a critter or log field is missing");
            return;
        }

        enabled.boolValue = true;
        log.boolValue = true;
        if (speciesLimit > 0 && species.arraySize > speciesLimit) species.arraySize = speciesLimit;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
        Debug.Log("Critter rules written to " + path);
    }
}
