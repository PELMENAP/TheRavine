using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the radio: a block that stands in the world and plays the station, and its recipe, so whoever has hands can make it and put it up.
// A rerun rebuilds the mesh in place and leaves the recipe as it was tuned.
public static class RadioMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Radio";
    public const string RadioId = "Radio";
    public const int Recipe = 5;

    private const string Tag = "[Radio]";
    // Lighter than what it is made of and light enough for one body.
    private const float Weight = 3f;
    private const float UnitWeight = 3.5f;
    private const float Gloss = 0.15f;
    // Room for the mast; the body collides only with the box.
    private const int Levels = 2;
    private static readonly Vector2 Pixels = new(150f, 60f);

    private static readonly Color Wood = new(0.50f, 0.34f, 0.20f, 1f);
    private static readonly Color Dark = new(0.24f, 0.17f, 0.11f, 1f);
    private static readonly Color Cone = new(0.78f, 0.66f, 0.46f, 1f);
    private static readonly Color Cap = new(0.74f, 0.16f, 0.10f, 1f);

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
        Mesh mesh = RemainsMenu.SaveMesh(RadioId, RadioMeshBuilder.Build, Pixels);
        Material material = RemainsMenu.LoadMaterial(RadioId, shader, null, Gloss);

        bool changed = false;
        ObjectInfo radio = ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = RadioId, Title = RadioId, Description = "A crystal, a coil of thread and living toadstools in a box. Put up, it plays a far station.",
            Stack = 1, Weight = Weight,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(RadioId), () => CreatePrefab(mesh, material), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(ThingTool.IconPath(RadioId), () => ThingTool.CreateIcon(RadioId, Pixel), ref changed),
        });
        if (radio == null) return;
        SetRadio(radio);
        WriteRecipe(radio);
        AssetDatabase.SaveAssets();
    }

    private static void SetRadio(ObjectInfo radio)
    {
        var so = new SerializedObject(radio);
        so.FindProperty("isRadio").boolValue = true;
        so.FindProperty("isCrafted").boolValue = true;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Construction3D;
        so.FindProperty("buildGrid").boolValue = true;
        so.FindProperty("levels").intValue = Levels;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Box;
        so.FindProperty("collisionSteps").vector3IntValue = Vector3Int.one;
        SolidBlockTool.Commit(so, radio);
    }

    // A chunk of rock, a branch, a toadstool and two threads or strips of bark lie close enough to the target for a sound one.
    private static void WriteRecipe(ObjectInfo radio)
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        foreach (string id in new[] { CraftMenu.ChunkId, BranchMenu.ItemId, CraftMenu.BarkId })
        {
            ObjectInfo part = CraftMenu.Find(db, id);
            if (part != null && part.IsMaterial) continue;
            Debug.LogError($"{Tag} {id} is no material yet, so nothing can make the radio: run {CraftMenu.MenuPath} and then this menu again");
            return;
        }
        ThingTool.WriteAttractor(Recipe, radio, new MaterialVector(0.44f, 0.35f, 0.28f, 0.04f, 0.28f, 0.42f), new MaterialVector(2f, 2f, 1f, 0f, 3f, 2f), 0.13f, UnitWeight, 1);
        ThingTool.WriteSalvage(radio, CraftMenu.Find(db, CraftMenu.ChunkId), 1);
    }

    private static GameObject CreatePrefab(Mesh mesh, Material material)
    {
        var root = new GameObject(RadioId);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.AddComponent<MeshFilter>().sharedMesh = mesh;
        view.AddComponent<MeshRenderer>().sharedMaterial = material;
        return ThingTool.Save(root, RadioId);
    }

    private static Color Pixel(int x, int y)
    {
        if (y >= 11) return x == 4 || (y == 14 && x > 1 && x < 8) ? Dark : y < 13 && x > 9 && x < 13 ? Cap : Color.clear;
        if (x < 1 || x > 14 || y < 1) return Color.clear;
        if (y == 10 || y == 1 || x == 1 || x == 14) return Dark;
        float d = Vector2.Distance(new Vector2(x, y), new Vector2(5.5f, 5.5f));
        if (d < 1.2f) return Dark;
        if (d < 3.4f) return Cone;
        return x > 10 && x < 13 && y > 6 && y < 9 ? Cone : Wood;
    }
}
