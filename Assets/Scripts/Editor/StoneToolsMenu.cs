using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the first tool of the world and what it is made of: the loose slab of rock (2 x 1 x 1 cells), the thread wood eaters leave, the stone maul and its recipe.
// The rock mass needs a tool from the moment the maul can be made.
// A rerun changes nothing that is already in place; density and look can be tuned in the assets.
public static class StoneToolsMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Stone Tools";
    public const string SlabId = "RockSlab";
    public const string ThreadId = "Thread";
    public const string MaulId = "StoneMaul";
    public const string MassId = "RockMass";
    public const string SlabProfilePath = ProfileFolder + "/" + SlabId + "SpawnProfile.asset";
    // The edge of a cube with the volume of two chunks, so a slab gives the nest the blocks of two.
    public const float SlabSize = 1.26f;

    private const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";
    private const string Tag = "[StoneTools]";
    private const float SlabDensity = 6f;
    private const float SlabDistance = 8f;
    private const float ThreadWeight = 0.5f;
    private const float ThreadDecaySeconds = 900f;
    private const float MaulWeight = 3f;
    private const float MaulSpeed = 1f;
    private const float MaulStrike = 1.5f;
    private const float MaulUses = 40f;
    private const int ThreadStack = 20;
    private const int MaulRecipe = 4;

    private static readonly Color ThreadColor = new(0.82f, 0.79f, 0.70f, 1f);
    private static readonly Color RockColor = new(0.55f, 0.55f, 0.55f, 1f);
    private static readonly Color WoodColor = new(0.36f, 0.27f, 0.19f, 1f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1 || db.Generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems, one ObjectInfoRegistry and one MapGenerator, found {db.ItemDatabases.Length}, {db.Registries.Length} and {db.Generators.Length}");
            return;
        }

        ObjectInfo slab = CreateSlab();
        if (slab == null) return;
        AddSlabProfile(db.Generators[0], slab);

        bool changed = false;
        Material threadMaterial = SolidBlockTool.LoadOrCreate(ThingTool.MaterialPath(ThreadId), () => ThingTool.CreateMaterial(ThreadId, ThreadColor), ref changed);
        Material rock = AssetDatabase.LoadAssetAtPath<Material>(SolidBlockTool.MaterialPath);
        Material wood = SolidBlockTool.LoadOrCreate(ThingTool.MaterialPath(MaulId), () => ThingTool.CreateMaterial(MaulId, WoodColor), ref changed);

        ObjectInfo thread = ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = ThreadId, Title = ThreadId, Description = "A tough thread spun by a beetle that eats wood. It binds.",
            Stack = ThreadStack, Weight = ThreadWeight, DecaySeconds = ThreadDecaySeconds,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(ThreadId), () => CreateThread(threadMaterial), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(ThingTool.IconPath(ThreadId), () => ThingTool.CreateIcon(ThreadId, ThreadPixel), ref changed),
        });
        ObjectInfo maul = ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = MaulId, Title = "Stone maul", Description = "A slab of rock bound to a branch. It breaks rock that no hand can lift.",
            Stack = 1, Weight = MaulWeight, MineSpeed = MaulSpeed,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(MaulId), () => CreateMaul(rock, wood), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(ThingTool.IconPath(MaulId), () => ThingTool.CreateIcon(MaulId, MaulPixel), ref changed),
        });
        if (thread != null) SetThreadRule(thread.Id);
        if (thread != null && maul != null && WriteRecipe(slab, thread, maul)) CloseRock();
        AssetDatabase.SaveAssets();
    }

    // An ordinary block a body may lift, creatures for the nest as well (StoneWorks).
    private static ObjectInfo CreateSlab()
    {
        SolidBlockTool.Create(new[] { new SolidBlockTool.BlockSize(SlabId, new Vector3Int(2, 1, 1)) });
        var info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(SolidBlockTool.ObjectFolder + "/" + SlabId + ".asset");
        if (info == null)
        {
            Debug.LogError($"{Tag} object {SlabId} was not written");
            return null;
        }

        var so = new SerializedObject(info);
        so.FindProperty("stoneSize").floatValue = SlabSize;
        SolidBlockTool.Commit(so, info);
        return info;
    }

    // Every climate and any dry height: a tool can be made where a life begins.
    private static void AddSlabProfile(MapGenerator generator, ObjectInfo slab)
    {
        bool created = false;
        ObjectSpawnProfileSO profile = SolidBlockTool.LoadOrCreateAsset<ObjectSpawnProfileSO>(SlabProfilePath, ref created);
        if (created)
        {
            // The masks fade out inside their range, so an open side lies past the values it is asked for.
            profile.layer = SpawnLayer.Vegetation;
            profile.density = SlabDensity;
            profile.minDistance = SlabDistance;
            profile.mask = new DensityMaskAuthoring
            {
                heightMin = -0.05f, heightMax = 1f, tempMin = -0.5f, tempMax = 1.5f, moistMin = -0.5f, moistMax = 1.5f, noiseScale = 0.02f,
            };
            profile.clusters = new ClusterSettingsAuthoring { clusterCount = 1, clusterSize = 1 };
            profile.objectInfo = slab;
            EditorUtility.SetDirty(profile);
        }

        ObjectSpawnProfileSO[] profiles = generator.Settings?.spawnProfiles;
        if (profiles == null || System.Array.IndexOf(profiles, profile) < 0) ItemPipelineValidator.AddToGenerator(generator, profile);
    }

    private static void SetThreadRule(ushort id)
    {
        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(SimulationRulesMenu.RulesPath);
        if (rules == null)
        {
            Debug.LogError($"{Tag} {SimulationRulesMenu.RulesPath} not found, no critter leaves a thread");
            return;
        }
        var so = new SerializedObject(rules);
        so.FindProperty("critterThreadId").intValue = id;
        SolidBlockTool.Commit(so, rules);
    }

    // One slab, two branches and two threads lie close enough to the target for a sound maul.
    private static bool WriteRecipe(ObjectInfo slab, ObjectInfo thread, ObjectInfo maul)
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        CraftMenu.WriteKnownMaterials(db);
        ThingTool.WriteMaterial(slab, new MaterialVector(0.95f, 0f, 0f, 0.05f, 0f, 0.90f));
        ThingTool.WriteMaterial(thread, new MaterialVector(0.15f, 1f, 0.25f, 0f, 0.15f, 0.10f));
        var made = new SerializedObject(maul);
        made.FindProperty("isCrafted").boolValue = true;
        SolidBlockTool.Commit(made, maul);
        ThingTool.WriteHeld(maul, MaulStrike, MaulUses, 0f);

        ObjectInfo branch = CraftMenu.Find(db, BranchMenu.ItemId);
        if (branch == null || !branch.IsMaterial)
        {
            Debug.LogError($"{Tag} no {BranchMenu.ItemId} to make a maul of, run {BranchMenu.MenuPath} first; {MassId} can still be lifted by hand");
            return false;
        }
        ThingTool.WriteAttractor(MaulRecipe, maul, new MaterialVector(0.63f, 0.35f, 0.31f, 0f, 0.07f, 0.55f), new MaterialVector(2f, 3f, 1f, 0f, 1f, 2f), 0.12f, 3f, 1);
        // Every maul holds rock, whatever it is bound with: a chunk is what is left of the head.
        ThingTool.WriteSalvage(maul, CraftMenu.Find(db, CraftMenu.ChunkId), 1);
        return true;
    }

    private static void CloseRock()
    {
        ObjectInfo mass = CraftMenu.Find(ItemPipelineValidator.Load(), MassId);
        if (mass == null)
        {
            Debug.LogError($"{Tag} no object with the item {MassId}, run {RocksMenu.MenuPath} first");
            return;
        }
        var so = new SerializedObject(mass);
        so.FindProperty("needsTool").boolValue = true;
        SolidBlockTool.Commit(so, mass);
    }

    // Placeholders of a few boxes until the things have meshes of their own.
    private static GameObject CreateThread(Material material)
    {
        var root = new GameObject(ThreadId);
        for (int i = 0; i < 3; i++) ThingTool.AddBox(root.transform, material, new Vector3(0f, 0.05f + 0.05f * i, 0f), new Vector3(0.5f, 0.05f, 0.05f), 60f * i);
        return ThingTool.Save(root, ThreadId);
    }

    private static GameObject CreateMaul(Material rock, Material wood)
    {
        var root = new GameObject(MaulId);
        ThingTool.AddBox(root.transform, wood, new Vector3(0f, 0.12f, 0f), new Vector3(1.2f, 0.1f, 0.1f), 0f);
        ThingTool.AddBox(root.transform, rock, new Vector3(0.5f, 0.15f, 0f), new Vector3(0.3f, 0.3f, 0.6f), 0f);
        return ThingTool.Save(root, MaulId);
    }

    private static Color ThreadPixel(int x, int y)
    {
        float d = Vector2.Distance(new Vector2(x, y), new Vector2(7.5f, 7.5f));
        return d < 6.5f && (x + 2 * y) % 4 != 0 ? ThreadColor : Color.clear;
    }

    private static Color MaulPixel(int x, int y)
    {
        if (x >= 8 && y >= 8 && x < 15 && y < 15 && Mathf.Abs(x + y - 22) <= 5) return RockColor;
        return Mathf.Abs(x - y) <= 1 && x > 1 && x < 12 ? WoodColor : Color.clear;
    }
}
