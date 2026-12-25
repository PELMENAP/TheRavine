using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the slot machine: a block that stands in the world and takes coins, and its recipe, so whoever has hands can make it and put it up.
// A rerun rebuilds the mesh in place and leaves the recipe as it was tuned.
public static class SlotMachineMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Slot Machine";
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

    private static readonly Color Rock = new(0.47f, 0.47f, 0.46f, 1f);
    private static readonly Color Wood = new(0.50f, 0.34f, 0.20f, 1f);
    private static readonly Color Dark = new(0.24f, 0.17f, 0.11f, 1f);
    private static readonly Color Amber = new(0.93f, 0.62f, 0.16f, 1f);
    private static readonly Color Honey = new(0.97f, 0.80f, 0.38f, 1f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }
        Shader shader = Shader.Find(RemainsMenu.ShaderName);
        if (shader == null)
        {
            Debug.LogError($"{Tag} shader {RemainsMenu.ShaderName} not found");
            return;
        }

        SolidBlockTool.EnsureFolder();
        RemainsMenu.EnsureFolder("Assets/Meshes", "Remains");
        RemainsMenu.EnsureFolder("Assets/Material", "Remains");
        Mesh mesh = RemainsMenu.SaveMesh(MachineId, SlotMachineMeshBuilder.Build, Pixels);
        Material material = RemainsMenu.LoadMaterial(MachineId, shader, null, Gloss);

        bool changed = false;
        ObjectInfo machine = ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = MachineId, Title = "Slot machine", Description = "A slab, a lever and drops of resin that never fall the same way. It takes coins and sometimes gives them back.",
            Stack = 1, Weight = Weight,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(MachineId), () => CreatePrefab(mesh, material), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(ThingTool.IconPath(MachineId), () => ThingTool.CreateIcon(MachineId, Pixel), ref changed),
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

    // Seen from the front: five by three drops in a box on a slab, the lever on the right.
    private static Color Pixel(int x, int y)
    {
        if (x >= 13)
        {
            if (y >= 12 && y < 15) return Amber;
            return (x == 14 && y > 4 && y < 12) || (x == 13 && y == 5) ? Dark : y < 2 && x == 13 ? Rock : Color.clear;
        }
        if (y < 2) return Rock;
        if (x < 1) return Color.clear;
        if (y >= 13) return x > 3 && x < 10 ? y == 14 && (x == 6 || x == 7) ? Amber : Wood : Color.clear;
        if (y == 12 || x == 1 || x == 12) return Dark;
        if (y >= 5)
        {
            if (x == 2 || x % 2 == 0 || y % 2 == 1) return Dark;
            return (x / 2 + y / 2 * 2) % 3 == 0 ? Honey : Amber;
        }
        return y == 3 && x > 3 && x < 9 ? Dark : Wood;
    }
}
