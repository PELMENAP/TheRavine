using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Applies resource balance updates without hand-editing asset YAML:
// scatters more branches across forests and fallen trees, adds the ThreadWad fuel recipe (number 7),
// and tunes mushroom regrowth and biosphere grazing in SimulationRules.asset.
// Runs once on Play per Revision (skipped in batch mode); Tools/Ravine/World/Apply Resource Balance reruns it any time.
public static class WorldBalanceSetup
{
    public const string MenuPath = "Tools/Ravine/World/Apply Resource Balance";
    public const string ThreadWadId = "ThreadWad";
    public const string ThreadId = "Thread";
    public const int ThreadWadRecipeNumber = 7;

    private const int Revision = 1;
    private const string PrefKey = "TheRavine.WorldBalanceSetup.Revision";
    private const string Tag = "[WorldBalance]";
    private const string RulesPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const int StackSize = 20;
    private const float ThreadWadYield = 0.5f;
    private const float ThreadWadUnitWeight = 1.0f;
    private const float ThreadWadRadius = 0.14f;
    private static readonly Color WadColor = new(0.66f, 0.62f, 0.52f, 1f);
    private static readonly string[] TreeProfiles = { "Birch", "Spruce" };

    [InitializeOnLoadMethod]
    private static void Register()
    {
        EditorApplication.playModeStateChanged -= OnPlayMode;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    private static void OnPlayMode(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.ExitingEditMode || Application.isBatchMode) return;
        if (EditorPrefs.GetInt(PrefKey, 0) < Revision) Apply();
    }

    [MenuItem(MenuPath)]
    public static void Apply()
    {
        if (EditorApplication.isPlaying) return;
        int changes = 0;
        changes += TuneBranches();
        changes += EnsureThreadWad();
        changes += TuneRules();
        AssetDatabase.SaveAssets();
        EditorPrefs.SetInt(PrefKey, Revision);
        Debug.Log($"{Tag} balance applied ({changes} updates)");
    }

    private static int TuneBranches()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        ObjectInfo branch = CraftMenu.Find(db, BranchMenu.ItemId);
        if (branch == null)
        {
            Debug.LogWarning($"{Tag} no {BranchMenu.ItemId} found; run {BranchMenu.MenuPath} first");
            return 0;
        }

        int changes = 0;
        for (int i = 0; i < TreeProfiles.Length; i++)
        {
            string path = BranchMenu.ProfilePath(TreeProfiles[i]);
            var profile = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(path);
            if (profile == null) continue;
            bool dirty = false;
            if (profile.density < BranchMenu.Density) { profile.density = BranchMenu.Density; dirty = true; }
            if (profile.minDistance > BranchMenu.MinDistance) { profile.minDistance = BranchMenu.MinDistance; dirty = true; }
            if (profile.mask.noiseThreshold > BranchMenu.NoiseThreshold) { profile.mask.noiseThreshold = BranchMenu.NoiseThreshold; dirty = true; }
            if (!dirty) continue;
            EditorUtility.SetDirty(profile);
            changes++;
        }

        for (int i = 0; i < BranchMenu.DeathPatterns.Length; i++)
        {
            string path = BranchMenu.DeathPatterns[i];
            int copies = path == BranchMenu.SpruceDeathPattern ? BranchMenu.SpruceDeathBranches : BranchMenu.BirchDeathBranches;
            changes += BranchMenu.EnsureCopies(Tag, path, branch, copies);
        }
        return changes;
    }

    private static int EnsureThreadWad()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        ObjectInfo thread = CraftMenu.Find(db, ThreadId);
        if (thread == null)
        {
            Debug.LogWarning($"{Tag} no {ThreadId} found; ThreadWad recipe skipped");
            return 0;
        }

        bool created = CraftMenu.Find(db, ThreadWadId) == null;
        bool changed = false;
        var size = new Vector3(0.32f, 0.24f, 0.32f);
        Material material = SolidBlockTool.LoadOrCreate(ThingTool.MaterialPath(ThreadWadId), () => ThingTool.CreateMaterial(ThreadWadId, WadColor), ref changed);
        ObjectInfo wad = ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = ThreadWadId,
            Title = "Thread wad",
            Description = "A tight wad of beetle thread. Unlike loose strands, it holds a flame and feeds a fire.",
            Stack = StackSize,
            Weight = 0f,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(ThreadWadId), () => CreateWadPrefab(material, size), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(ThingTool.IconPath(ThreadWadId), () => ThingTool.CreateIcon(ThreadWadId, Pixel), ref changed),
        });
        if (wad == null) return 0;

        var so = new SerializedObject(wad);
        so.FindProperty("objectCanBurn").boolValue = true;
        so.FindProperty("isFood").boolValue = false;
        so.FindProperty("isCrafted").boolValue = true;
        if (created || wad.YieldMul == 1f) so.FindProperty("yieldMul").floatValue = ThreadWadYield;
        SolidBlockTool.Commit(so, wad);

        // Two threads (0.5 weight, 2.0 latent heat each) yield one wad (1.0 weight, 4.0 heat) with no free energy.
        var target = thread.Material;
        var weights = new MaterialVector(1f, 3f, 2f, 0f, 1f, 1f);
        bool wroteRecipe = ThingTool.WriteAttractor(ThreadWadRecipeNumber, wad, in target, in weights, ThreadWadRadius, ThreadWadUnitWeight, 4);
        ThingTool.WriteSalvage(wad, thread, 1);
        return (created ? 1 : 0) + (wroteRecipe ? 1 : 0);
    }

    private static int TuneRules()
    {
        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(RulesPath);
        if (rules == null)
        {
            Debug.LogWarning($"{Tag} no SimulationRules at {RulesPath}");
            return 0;
        }

        var so = new SerializedObject(rules);
        int changes = 0;
        changes += RaiseMin(so, "foodChunkCapacity", 120f);
        changes += RaiseMin(so, "foodGrowthRate", 0.18f);
        changes += RaiseMin(so, "plantDryGrowth", 0.65f);
        changes += RaiseMin(so, "plantImmigrationWeight", 0.35f);
        changes += LowerMax(so, "pastureDepletionPerEat", 0.012f);
        changes += LowerMax(so, "compactionFertilityLoss", 0.55f);
        changes += RaiseMin(so, "cellGrazeFraction", 0.45f);
        changes += LowerMax(so, "cellBondGuard", 0.55f);
        if (changes == 0) return 0;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(rules);
        return changes;
    }

    private static int RaiseMin(SerializedObject so, string field, float value)
    {
        SerializedProperty p = so.FindProperty(field);
        if (p == null || p.floatValue >= value) return 0;
        p.floatValue = value;
        return 1;
    }

    private static int LowerMax(SerializedObject so, string field, float value)
    {
        SerializedProperty p = so.FindProperty(field);
        if (p == null || p.floatValue <= value) return 0;
        p.floatValue = value;
        return 1;
    }

    private static GameObject CreateWadPrefab(Material material, Vector3 size)
    {
        var root = new GameObject(ThreadWadId);
        ThingTool.AddBox(root.transform, material, new Vector3(0f, 0.5f * size.y, 0f), size, 12f);
        ThingTool.AddBox(root.transform, material, new Vector3(0.03f, 0.45f * size.y, -0.02f), size * 0.85f, 54f);
        return ThingTool.Save(root, ThreadWadId);
    }

    private static Color Pixel(int x, int y)
    {
        float dx = (x - 7.5f) / 6f, dy = (y - 7.5f) / 6f;
        if (dx * dx + dy * dy > 1f) return Color.clear;
        return (x * 3 + y * 5) % 4 == 0 ? WadColor * 0.78f + new Color(0f, 0f, 0f, 0.22f) : WadColor;
    }
}
