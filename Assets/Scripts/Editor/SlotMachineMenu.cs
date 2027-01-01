using TheRavine.Editor;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the slot machine: a block that stands in the world and takes coins, and its recipe, so whoever has hands can make it and put it up.
// A rerun rebuilds the mesh in place and leaves the recipe as it was tuned.
public static class SlotMachineMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Slot Machine";
    public const string MachineId = "SlotMachine";
    public const int Recipe = 6;

    private const string Tag = "[SlotMachine]";
    // The most one body can lift.
    private const float Weight = 4f;
    private const float UnitWeight = 4.5f;
    private const float Gloss = 0.2f;
    // Room for the crest and the lever; the body collides only with the box.
    private const int Levels = 2;
    private static readonly Vector2 Pixels = new(150f, 60f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }
        RemainsMenu.EnsureFolder("Assets/Meshes", "Items");
        Mesh mesh = RemainsMenu.SaveMesh(MachineId, SlotMachineMeshBuilder.Build, Pixels, ItemModelAssets.MeshFolder, Gloss);
        Material material = ItemModelAssets.SharedMaterial();

        bool changed = false;
        ObjectInfo machine = ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = MachineId, Title = "Slot machine", Description = "A slab, a lever and drops of resin that never fall the same way. It takes coins and sometimes gives them back.",
            Stack = 1, Weight = Weight,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(MachineId), () => CreatePrefab(mesh, material), ref changed),
        });
        if (machine == null) return;
        SetMachine(machine);
        WriteRecipe(machine);
        AssetDatabase.SaveAssets();
    }

    private static void SetMachine(ObjectInfo machine)
    {
        var so = new SerializedObject(machine);
        so.FindProperty("isSlotMachine").boolValue = true;
        so.FindProperty("isCrafted").boolValue = true;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Construction3D;
        so.FindProperty("buildGrid").boolValue = true;
        so.FindProperty("levels").intValue = Levels;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Box;
        so.FindProperty("collisionSteps").vector3IntValue = Vector3Int.one;
        SolidBlockTool.Commit(so, machine);
    }

    // A slab or two chunks of rock, two branches and three drops of resin lie close enough to the target for a sound one.
    private static void WriteRecipe(ObjectInfo machine)
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        bool missing = false;
        foreach ((string id, string menu) in new[]
        {
            (CraftMenu.ChunkId, CraftMenu.MenuPath), (BranchMenu.ItemId, CraftMenu.MenuPath), (CraftMenu.ResinId, CraftMenu.MenuPath),
            (StoneToolsMenu.SlabId, StoneToolsMenu.MenuPath),
        })
        {
            ObjectInfo part = CraftMenu.Find(db, id);
            if (part != null && part.IsMaterial) continue;
            Debug.LogError($"{Tag} {id} is no material yet, so the recipe is not written: run {menu} and then this menu again");
            missing = true;
        }
        if (missing) return;

        ThingTool.WriteAttractor(Recipe, machine, new MaterialVector(0.55f, 0.28f, 0.45f, 0.02f, 0.09f, 0.54f), new MaterialVector(2f, 1f, 3f, 0f, 1f, 2f), 0.09f, UnitWeight, 1);
        ThingTool.WriteSalvage(machine, CraftMenu.Find(db, CraftMenu.ChunkId), 1);
    }

    private static GameObject CreatePrefab(Mesh mesh, Material material)
    {
        var root = new GameObject(MachineId);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.AddComponent<MeshFilter>().sharedMesh = mesh;
        view.AddComponent<MeshRenderer>().sharedMaterial = material;
        return ThingTool.Save(root, MachineId);
    }
}
