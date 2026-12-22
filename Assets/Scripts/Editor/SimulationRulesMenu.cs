using System;
using UnityEditor;
using UnityEngine;

// Writes feature settings into the one rules asset. A run touches only the fields it names; compare settings with --set of tools/headless_run.sh.
public static class SimulationRulesMenu
{
    public const string RulesPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string Root = "Tools/Ravine/Rules/";
    private const string Tag = "[SimulationRules]";
    private const string TreeFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Tree";
    private static readonly string[] FoodWebFields =
    {
        "plantImmigrationWeight", "foodGrowthWinter", "foodGrowthSummer", "critterGnawMinDiet", "critterWoodBiteEnergy",
        "critterWoodBitePortion", "critterDeadWoodWearMul", "critterStoneBitePortion", "critterStoneBiteCost", "critterStoneFertility",
        "critterStoneFertilityCeiling",
    };

    [MenuItem(Root + "Apply All Features", priority = 0)]
    public static void ApplyAll() => Write("all features", so => Food(so) & Life(so) & Biosphere(so) & Buildings(so) & Budding(so));

    [MenuItem(Root + "Apply Food And Healing", priority = 20)]
    public static void ApplyFood() => Write("food and healing", Food);

    [MenuItem(Root + "Apply Life Density And Speed", priority = 21)]
    public static void ApplyLife() => Write("life density and speed", Life);

    [MenuItem(Root + "Apply Closed Biosphere", priority = 24)]
    public static void ApplyBiosphere() => Write("closed biosphere", Biosphere);

    [MenuItem(Root + "Enable Buildings", priority = 22)]
    public static void ApplyBuildings() => Write("buildings", Buildings);

    [MenuItem(Root + "Enable Budding", priority = 23)]
    public static void ApplyBudding() => Write("budding", Budding);

    [MenuItem(Root + "Enable Stress And Social Relief", priority = 40)]
    public static void ApplyStress() => Write("stress and social relief", Stress);

    private static bool Food(SerializedObject so)
        => Set(so, "baseMaxHealth", 300f) & Set(so, "starvationDamage", 3f);

    private static bool Life(SerializedObject so)
        => Set(so, "biosphereEnabled", true) & Set(so, "biosphereViewEnabled", true)
         & Set(so, "crittersEnabled", true) & Set(so, "critterViewEnabled", true)
         & Set(so, "biosphereMaxCellsPerChunk", 1024) & Set(so, "biosphereViewMaxInstances", 60000)
         & Set(so, "biosphereReseedRareBias", 0f) & Set(so, "biosphereTimeScale", 4f)
         & Set(so, "critterLegMaxCells", 8);

    // Soil returns, critters that can breed, cell genomes with spores and the food web. The cell species list is replaced by the code defaults;
    // missing critter species are appended. Trees are marked as wood on their ObjectInfo.
    private static bool Biosphere(SerializedObject so)
    {
        var rules = (SimulationRules)so.targetObject;
        var defaults = ScriptableObject.CreateInstance<SimulationRules>();
        try
        {
            var from = new SerializedObject(defaults);
            if (!SimulationRules.TryAppendSpecies(rules.CritterSpecies, defaults.CritterSpecies, out var species, out string error))
            {
                Debug.LogError($"{Tag} critterSpecies: {error}; nothing is written");
                return false;
            }

            so.CopyFromSerializedProperty(from.FindProperty("cellSpecies"));
            bool set = Set(so, "soilReturnFraction", 0.5f) & Set(so, "soilPerDepletion", 200f)
                     & Set(so, "critterEnergyPerSize", 80f);
            foreach (string field in FoodWebFields)
            {
                SerializedProperty value = from.FindProperty(field);
                if (Find(so, field) == null || value == null) set = false;
                else so.CopyFromSerializedProperty(value);
            }
            SerializedProperty list = Find(so, "critterSpecies");
            if (!set || list == null || !MarkWood()) return false;

            for (int i = list.arraySize; i < species.Length; i++)
            {
                list.arraySize = i + 1;
                list.GetArrayElementAtIndex(i).boxedValue = species[i];
            }
            return true;
        }
        finally { UnityEngine.Object.DestroyImmediate(defaults); }
    }

    // The trees of the project are wood; the folder Dead holds dead trees and stumps. At runtime only ObjectInfo.WoodKind is read.
    [MenuItem(Root + "Mark Wood Objects", priority = 25)]
    private static void MarkWoodMenu() => MarkWood();

    private static bool MarkWood()
    {
        string[] guids = AssetDatabase.FindAssets("t:ObjectInfo", new[] { TreeFolder });
        if (guids.Length == 0)
        {
            Debug.LogError($"{Tag} no ObjectInfo under {TreeFolder}, no wood is marked");
            return false;
        }

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(path);
            WoodKind kind = path.Contains("/Dead/") ? WoodKind.Dead : WoodKind.Living;
            if (info == null || info.WoodKind == kind) continue;
            info.EditorAssignWood(kind);
            EditorUtility.SetDirty(info);
        }
        AssetDatabase.SaveAssets();
        return true;
    }

    private static bool Buildings(SerializedObject so)
    {
        FounderBuildingTemplatesMenu.ListIn(so);
        return Set(so, "buildingsEnabled", true) & Set(so, "sheltersEnabled", true);
    }

    private static bool Budding(SerializedObject so) => Set(so, "buddingEnabled", true);

    private static bool Stress(SerializedObject so)
        => Set(so, "stressSourcesEnabled", true) & Set(so, "socialReliefEnabled", true) & Set(so, "helpLogEnabled", true);

    private static void Write(string what, Func<SerializedObject, bool> apply)
    {
        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(RulesPath);
        if (rules == null)
        {
            Debug.LogError($"{Tag} the asset is missing at {RulesPath}");
            return;
        }

        var so = new SerializedObject(rules);
        if (!apply(so)) return;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(rules);
        AssetDatabase.SaveAssetIfDirty(rules);
        Selection.activeObject = rules;
        Debug.Log($"{Tag} {what} written to {RulesPath}");
    }

    private static bool Set(SerializedObject so, string field, bool value)
    {
        SerializedProperty p = Find(so, field);
        if (p == null) return false;
        p.boolValue = value;
        return true;
    }

    private static bool Set(SerializedObject so, string field, int value)
    {
        SerializedProperty p = Find(so, field);
        if (p == null) return false;
        p.intValue = value;
        return true;
    }

    private static bool Set(SerializedObject so, string field, float value)
    {
        SerializedProperty p = Find(so, field);
        if (p == null) return false;
        p.floatValue = value;
        return true;
    }

    private static SerializedProperty Find(SerializedObject so, string field)
    {
        SerializedProperty p = so.FindProperty(field);
        if (p == null) Debug.LogError($"{Tag} unknown field {field}, nothing is written");
        return p;
    }
}
