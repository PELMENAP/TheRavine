using System;
using UnityEditor;
using UnityEngine;

// Writes feature settings into the one rules asset. A run touches only the fields it names; compare settings with --set of tools/headless_run.sh.
public static class SimulationRulesMenu
{
    public const string RulesPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string Root = "Tools/Ravine/Rules/";
    private const string Tag = "[SimulationRules]";

    [MenuItem(Root + "Apply All Features", priority = 0)]
    public static void ApplyAll() => Write("all features", so => Food(so) & Life(so) & Buildings(so) & Budding(so));

    [MenuItem(Root + "Apply Food And Healing", priority = 20)]
    public static void ApplyFood() => Write("food and healing", Food);

    [MenuItem(Root + "Apply Life Density And Speed", priority = 21)]
    public static void ApplyLife() => Write("life density and speed", Life);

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
