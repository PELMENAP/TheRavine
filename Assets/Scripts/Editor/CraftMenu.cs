using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the start of craft: which things are materials, the two materials that bind (bark and resin), the first made things and their recipes.
// A rerun changes nothing that is already in place; vectors, recipes and densities can be tuned in the assets.
public static class CraftMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Craft Things";
    public const string BarkId = "Bark";
    public const string ResinId = "Resin";
    public const string CharcoalId = "Charcoal";
    public const string RationId = "Ration";
    public const string TorchId = "Torch";
    public const string ChunkId = "RockChunk";

    private const string Tag = "[Craft]";
    private const float BinderWeight = 0.5f;
    private const float CharcoalYield = 1.75f;
    private const float RationYield = 1.5f;
    private const float TorchYield = 0.25f;
    private const float TorchSeconds = 160f;
    private const int StackSize = 20;

    private static readonly Color BarkColor = new(0.45f, 0.36f, 0.27f, 1f);
    private static readonly Color ResinColor = new(0.80f, 0.52f, 0.16f, 1f);
    private static readonly Color CharcoalColor = new(0.12f, 0.12f, 0.13f, 1f);
    private static readonly Color TorchColor = new(0.62f, 0.34f, 0.12f, 1f);
    private static readonly Color RationColor = new(0.72f, 0.58f, 0.38f, 1f);

    // Things the world already holds, by item id. Axes: hardness, binding, energy, conductivity, bioactivity, mass.
    private static readonly (string Id, MaterialVector Vector)[] KnownMaterials =
    {
        ("Branch", new MaterialVector(0.45f, 0.35f, 0.60f, 0f, 0.10f, 0.35f)),
        (ChunkId, new MaterialVector(0.95f, 0f, 0f, 0.05f, 0f, 0.90f)),
        ("Porchini", new MaterialVector(0.10f, 0.20f, 0.30f, 0.05f, 0.70f, 0.25f)),
        ("BirchBolete", new MaterialVector(0.10f, 0.25f, 0.25f, 0.05f, 0.60f, 0.25f)),
        ("AspenBolete", new MaterialVector(0.15f, 0.25f, 0.25f, 0.05f, 0.60f, 0.30f)),
        ("Saffron", new MaterialVector(0.05f, 0.15f, 0.20f, 0.05f, 0.80f, 0.15f)),
        ("Toadstool", new MaterialVector(0.10f, 0.15f, 0.35f, 0.10f, 0.95f, 0.20f)),
    };

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1 || db.Generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems, one ObjectInfoRegistry and one MapGenerator, found {db.ItemDatabases.Length}, {db.Registries.Length} and {db.Generators.Length}");
            return;
        }

        WriteKnownMaterials(db);

        ObjectInfo bark = Write(BarkId, "A strip of bark. It ties things together and burns.", BinderWeight, BarkColor, new Vector3(0.7f, 0.05f, 0.25f), out _);
        ObjectInfo resin = Write(ResinId, "Sticky resin of a spruce. It glues and burns hot.", BinderWeight, ResinColor, new Vector3(0.25f, 0.18f, 0.25f), out _);
        ObjectInfo charcoal = Write(CharcoalId, "Wood burnt without air. It gives more heat than a branch.", 0f, CharcoalColor, new Vector3(0.4f, 0.25f, 0.3f), out bool newCharcoal);
        ObjectInfo ration = Write(RationId, "Mushrooms pressed in bark. It feeds longer than a fresh one.", 0f, RationColor, new Vector3(0.4f, 0.2f, 0.4f), out bool newRation);
        ObjectInfo torch = Write(TorchId, "Bark and resin on a branch. It lights and warms the one who holds it, and burns out.", 0f, TorchColor, new Vector3(0.12f, 0.12f, 0.9f), out bool newTorch);
        if (bark == null || resin == null || charcoal == null || ration == null || torch == null) return;

        SetBurns(bark);
        SetBurns(resin);
        SetBurns(charcoal);
        SetBurns(torch);
        ThingTool.WriteMaterial(bark, new MaterialVector(0.20f, 0.90f, 0.40f, 0f, 0.15f, 0.20f));
        ThingTool.WriteMaterial(resin, new MaterialVector(0.10f, 0.60f, 0.95f, 0f, 0.20f, 0.30f));
        SetMade(charcoal, false, newCharcoal ? CharcoalYield : charcoal.YieldMul);
        SetMade(ration, true, newRation ? RationYield : ration.YieldMul);
        SetMade(torch, false, newTorch ? TorchYield : torch.YieldMul);
        ThingTool.WriteHeld(torch, 1f, 0f, TorchSeconds);

        for (int i = 0; i < BranchMenu.DeathPatterns.Length; i++) BranchMenu.AddToPattern(Tag, BranchMenu.DeathPatterns[i], bark);
        BranchMenu.AddToPattern(Tag, BranchMenu.SpruceDeathPattern, resin);
        MapGenerator generator = db.Generators[0];
        BranchMenu.AddProfile(Tag, generator, "Birch", BarkId, bark);
        BranchMenu.AddProfile(Tag, generator, "Spruce", BarkId, bark);
        BranchMenu.AddProfile(Tag, generator, "Spruce", ResinId, resin);

        ThingTool.WriteAttractor(0, charcoal, new MaterialVector(0.42f, 0.42f, 0.96f, 0f, 0.13f, 0.33f), new MaterialVector(2f, 1f, 3f, 0f, 1f, 1f), 0.11f, 1.5f, 4);
        ThingTool.WriteAttractor(1, ration, new MaterialVector(0.13f, 0.38f, 0.31f, 0f, 0.55f, 0.24f), new MaterialVector(1f, 3f, 2f, 0f, 3f, 1f), 0.11f, 2.5f, 4);
        ObjectInfo block = Find(db, SolidBlockTool.ItemId);
        if (block == null) Debug.LogError($"{Tag} no object with the item {SolidBlockTool.ItemId}, run {SolidBlockTool.MenuPath} first");
        else
        {
            ThingTool.WriteAttractor(2, block, new MaterialVector(0.84f, 0.13f, 0.06f, 0f, 0.02f, 0.79f), new MaterialVector(2f, 1f, 1f, 0f, 1f, 2f), 0.13f, 2.5f, 4);
            ThingTool.WriteSalvage(block, Find(db, ChunkId), 1);
        }
        ThingTool.WriteAttractor(3, torch, new MaterialVector(0.32f, 0.50f, 0.70f, 0f, 0.12f, 0.33f), new MaterialVector(1f, 2f, 3f, 0f, 1f, 1f), 0.13f, 1.5f, 4);
        ThingTool.WriteSalvage(torch, bark, 1);

        AssetDatabase.SaveAssets();
    }

    public static void WriteKnownMaterials(ItemPipelineValidator.Database db)
    {
        foreach ((string id, MaterialVector vector) in KnownMaterials)
        {
            ObjectInfo known = Find(db, id);
            if (known == null) Debug.LogError($"{Tag} no object with the item {id}, run the menu that creates it first");
            else ThingTool.WriteMaterial(known, in vector);
        }
    }

    public static ObjectInfo Find(ItemPipelineValidator.Database db, string itemId)
    {
        InventoryItemInfo item = SolidBlockTool.FindItem(db, itemId);
        return item != null ? SolidBlockTool.FindInfo(db, item) : null;
    }

    private static ObjectInfo Write(string id, string description, float weight, Color color, Vector3 size, out bool created)
    {
        created = Find(ItemPipelineValidator.Load(), id) == null;
        bool changed = false;
        Material material = SolidBlockTool.LoadOrCreate(ThingTool.MaterialPath(id), () => ThingTool.CreateMaterial(id, color), ref changed);
        return ThingTool.Write(Tag, new ThingTool.Thing
        {
            Id = id, Title = id, Description = description, Stack = StackSize, Weight = weight,
            Prefab = SolidBlockTool.LoadOrCreate(ThingTool.PrefabPath(id), () => CreatePrefab(id, material, size), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(ThingTool.IconPath(id), () => ThingTool.CreateIcon(id, (x, y) => Pixel(x, y, color, size)), ref changed),
        });
    }

    private static void SetBurns(ObjectInfo info)
    {
        var so = new SerializedObject(info);
        so.FindProperty("objectCanBurn").boolValue = true;
        SolidBlockTool.Commit(so, info);
    }

    private static void SetMade(ObjectInfo info, bool food, float yield)
    {
        var so = new SerializedObject(info);
        so.FindProperty("isCrafted").boolValue = true;
        so.FindProperty("yieldMul").floatValue = yield;
        so.FindProperty("isFood").boolValue = food;
        so.FindProperty("foodKind").enumValueIndex = (int)FoodKind.Plant;
        SolidBlockTool.Commit(so, info);
    }

    // Placeholders of two boxes until the things have meshes of their own.
    private static GameObject CreatePrefab(string id, Material material, Vector3 size)
    {
        var root = new GameObject(id);
        ThingTool.AddBox(root.transform, material, new Vector3(0f, 0.5f * size.y, 0f), size, 15f);
        ThingTool.AddBox(root.transform, material, new Vector3(0.1f, 0.4f * size.y, 0.1f), 0.8f * size, 65f);
        return ThingTool.Save(root, id);
    }

    private static Color Pixel(int x, int y, Color color, Vector3 size)
    {
        float half = 7f * size.x / Mathf.Max(size.x, size.z), high = 7f * size.z / Mathf.Max(size.x, size.z);
        float dx = Mathf.Abs(x - 7.5f) / half, dy = Mathf.Abs(y - 7.5f) / high;
        if (dx * dx + dy * dy > 1f) return Color.clear;
        return (x + y) % 4 == 0 ? color * 0.8f + new Color(0f, 0f, 0f, 0.2f) : color;
    }
}
