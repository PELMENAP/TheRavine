using System;
using Unity.Mathematics;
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
    private static readonly string[] BalanceFields =
    {
        "critterWoodBiteEnergy", "critterWoodBitePortion", "critterReseedRate", "critterViralDrainMul", "caravanFoodKeep",
        "treeGermination",
    };

    private const string RecommendedMenu = "Tools/TheRavine/Apply Recommended Settings and Enable All Systems";
    private static readonly string[] Systems =
    {
        "biosphereViewEnabled", "crittersEnabled", "critterViewEnabled", "treeSeedsEnabled", "lifeLeversEnabled",
        "reproductionTransferEnabled", "mateLociEnabled", "mateConsentEnabled", "obedienceGeneEnabled",
        "handleEnabled", "willEnabled", "familiarityTruce", "agentStancesEnabled", "strikeChargeEnabled",
        "knowledgeEnabled", "beliefsEnabled", "transplantTrainGuests", "periodicGenotypeOverwrite",
        "stressContagionEnabled", "playerStressEnabled", "buildingsEnabled", "sheltersEnabled", "craftEnabled",
        "fissionEnabled", "buddingEnabled", "nestRelocationEnabled", "colonyMergeEnabled", "colonyStagesEnabled",
        "farColonySimEnabled", "economyEnabled", "casinoEnabled", "bountiesEnabled", "knowledgeTradeEnabled",
        "caravansEnabled", "peddlersEnabled", "loansEnabled", "shadowMarketEnabled", "transitEnabled",
        "spatialMemoryEnabled", "spatialAdaptiveCapacity", "spatialReinforcement", "spatialPartialPaths",
        "spatialSmoothing", "spatialDiagonal", "gradientConflictEnabled",
    };

    [MenuItem(RecommendedMenu, true)]
    private static bool CanApplyRecommended() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem(RecommendedMenu)]
    public static void ApplyRecommended() => Write("recommended settings and all systems", Recommended);

    internal static bool SelectionCandidate(SerializedObject so)
        => Set(so, "digestRateActive", 1.8f) & Set(so, "warmthDecayPerSecond", 0.0231f) & Set(so, "heldObjectSpeedMul", 0.75f)
         & Set(so, "biosphereEnabled", true) & Set(so, "biosphereReseedRate", 0f) & Set(so, "soilReturnFraction", 0f)
         & Set(so, "mealForecastSeconds", 10f) & Set(so, "fuelBurnPerSecond", 0.8f) & Set(so, "cellSelection", true)
         & Set(so, "wildBirths", true) & Set(so, "birdEcology", true) & Set(so, "birdDispersal", true);

    public static bool Recommended(SerializedObject so)
    {
        bool ok = SelectionCandidate(so) & Stress(so)
                & Set(so, "biosphereFoundersPerChunk", 16) & Set(so, "soilPerDepletion", 200f)
                & Set(so, "basalEnergyDrain", 0.5f) & Set(so, "digestRateRest", 4f) & Set(so, "digestEffActive", 0.9f)
                & Set(so, "objectFuelHeatPerUnit", 8f) & Set(so, "fuelDeliverySeconds", 30f)
                & Set(so, "maskStressInput", false) & Set(so, "maskTaskSignal", false) & Set(so, "speechMuteSampling", false);
        foreach (string field in Systems) ok &= Set(so, field, true);
        // Restore disabled founder populations without replacing positive custom counts.
        var defaults = ScriptableObject.CreateInstance<SimulationRules>();
        try
        {
            using var from = new SerializedObject(defaults);
            foreach (string field in new[] { "predatorCount", "birdFounders", "critterFoundersPerChunk" })
            {
                var count = Find(so, field);
                if (count == null) return false;
                if (count.intValue <= 0) so.CopyFromSerializedProperty(from.FindProperty(field));
            }
            return ok;
        }
        finally { UnityEngine.Object.DestroyImmediate(defaults); }
    }

    [MenuItem(Root + "Apply All Features", priority = 0)]
    public static void ApplyAll() => Write("all features", so => Food(so) & Life(so) & Biosphere(so) & Buildings(so) & Budding(so) & Balance(so));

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

    // Forests that outlive the beetles: slow gnawing, rare founders, a lethal strain, and grown trees that seed saplings.
    [MenuItem(Root + "Apply Living Forest", priority = 26)]
    public static void ApplyBalance() => Write("living forest", Balance);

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
            set &= CopyDefaults(so, from, FoodWebFields);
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

    private static bool Balance(SerializedObject so)
    {
        var defaults = ScriptableObject.CreateInstance<SimulationRules>();
        try { return CopyDefaults(so, new SerializedObject(defaults), BalanceFields) && CellBodies(so, defaults) && SeedTrees(); }
        finally { UnityEngine.Object.DestroyImmediate(defaults); }
    }

    // The cell species of the code hold the Adhere genes; of the cell types only the pull of a bond is written, the tuned rest stays.
    private static bool CellBodies(SerializedObject so, SimulationRules defaults)
    {
        so.CopyFromSerializedProperty(new SerializedObject(defaults).FindProperty("cellSpecies"));
        SerializedProperty types = Find(so, "biosphereCellTypes");
        if (types == null) return false;
        for (int i = 0; i < math.min(types.arraySize, defaults.BiosphereCellTypes.Length); i++)
            types.GetArrayElementAtIndex(i).FindPropertyRelative("bondPull").floatValue = defaults.BiosphereCellTypes[i].bondPull;
        return true;
    }

    private static bool CopyDefaults(SerializedObject so, SerializedObject from, string[] fields)
    {
        bool all = true;
        foreach (string field in fields)
        {
            SerializedProperty value = from.FindProperty(field);
            if (Find(so, field) == null || value == null) all = false;
            else so.CopyFromSerializedProperty(value);
        }
        return all;
    }

    // A grown tree that spreads (NAL) but has no offspring gets the first step of its own growth, its sapling.
    private static bool SeedTrees()
    {
        string[] guids = AssetDatabase.FindAssets("t:ObjectInfo", new[] { TreeFolder });
        var trees = Array.ConvertAll(guids, guid => AssetDatabase.LoadAssetAtPath<ObjectInfo>(AssetDatabase.GUIDToAssetPath(guid)));
        int seeders = 0;
        foreach (ObjectInfo tree in trees)
        {
            if (tree == null || tree.BehaviourType != BehaviourType.NAL) continue;
            if (tree.EvolutionStep == null)
            {
                ObjectInfo first = tree;
                for (int step = 0; step < trees.Length; step++)
                {
                    ObjectInfo before = Array.Find(trees, t => t != null && t.EvolutionStep == first);
                    if (before == null) break;
                    first = before;
                }
                if (first == tree) continue;
                tree.EditorAssignEvolution(first);
                EditorUtility.SetDirty(tree);
            }
            seeders++;
        }
        if (seeders == 0)
        {
            Debug.LogError($"{Tag} no tree under {TreeFolder} has a sapling, no tree seeds");
            return false;
        }
        AssetDatabase.SaveAssets();
        return true;
    }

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
