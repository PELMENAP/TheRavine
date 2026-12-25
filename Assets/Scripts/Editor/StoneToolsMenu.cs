using System.IO;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the first tool of the world and what it is made of: the loose slab of rock (2 x 1 x 1 cells), the thread wood eaters leave and the stone maul.
// A rerun changes nothing that is already in place; density and look can be tuned in the assets.
public static class StoneToolsMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Stone Tools";
    public const string SlabId = "RockSlab";
    public const string ThreadId = "Thread";
    public const string MaulId = "StoneMaul";
    public const string SlabProfilePath = ProfileFolder + "/" + SlabId + "SpawnProfile.asset";
    // The edge of a cube with the volume of two chunks, so a slab gives the nest the blocks of two.
    public const float SlabSize = 1.26f;

    private const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";
    private const string Folder = BranchMenu.Folder;
    private const string Tag = "[StoneTools]";
    private const float SlabDensity = 6f;
    private const float SlabDistance = 8f;
    private const float ThreadWeight = 0.5f;
    private const float ThreadDecaySeconds = 900f;
    private const float MaulWeight = 3f;
    private const float MaulSpeed = 1f;
    private const int ThreadStack = 20;
    private const int IconSize = 16;

    private static readonly Color ThreadColor = new(0.82f, 0.79f, 0.70f, 1f);
    private static readonly Color RockColor = new(0.55f, 0.55f, 0.55f, 1f);
    private static readonly Color WoodColor = new(0.36f, 0.27f, 0.19f, 1f);

    private struct Thing
    {
        public string Id;
        public string Title;
        public string Description;
        public int Stack;
        public float Weight;
        public float DecaySeconds;
        public float MineSpeed;
        public GameObject Prefab;
        public Sprite Icon;
    }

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
        Material threadMaterial = SolidBlockTool.LoadOrCreate(MaterialPath(ThreadId), () => CreateMaterial(ThreadId, ThreadColor), ref changed);
        Material rock = AssetDatabase.LoadAssetAtPath<Material>(SolidBlockTool.MaterialPath);
        Material wood = SolidBlockTool.LoadOrCreate(MaterialPath(MaulId), () => CreateMaterial(MaulId, WoodColor), ref changed);

        ObjectInfo thread = Write(new Thing
        {
            Id = ThreadId, Title = ThreadId, Description = "A tough thread spun by a beetle that eats wood. It binds.",
            Stack = ThreadStack, Weight = ThreadWeight, DecaySeconds = ThreadDecaySeconds,
            Prefab = SolidBlockTool.LoadOrCreate(PrefabPath(ThreadId), () => CreateThread(threadMaterial), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(IconPath(ThreadId), () => CreateIcon(ThreadId, ThreadPixel), ref changed),
        });
        Write(new Thing
        {
            Id = MaulId, Title = "Stone maul", Description = "A slab of rock bound to a branch. It breaks rock that no hand can lift.",
            Stack = 1, Weight = MaulWeight, MineSpeed = MaulSpeed,
            Prefab = SolidBlockTool.LoadOrCreate(PrefabPath(MaulId), () => CreateMaul(rock, wood), ref changed),
            Icon = SolidBlockTool.LoadOrCreate(IconPath(MaulId), () => CreateIcon(MaulId, MaulPixel), ref changed),
        });
        if (thread != null) SetThreadRule(thread.Id);
        AssetDatabase.SaveAssets();
    }

    private static string PrefabPath(string id) => Folder + "/" + id + ".prefab";
    private static string MaterialPath(string id) => Folder + "/" + id + ".mat";
    private static string IconPath(string id) => Folder + "/" + id + "Icon.png";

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

    private static ObjectInfo Write(Thing thing)
    {
        bool changed = false;
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        InventoryItemInfo item = SolidBlockTool.FindItem(db, thing.Id) ??
            SolidBlockTool.LoadOrCreateAsset<InventoryItemInfo>(SolidBlockTool.ItemFolder + "/" + thing.Id + ".asset", ref changed);
        changed |= ApplyItem(item, in thing);
        ObjectInfo info = SolidBlockTool.FindInfo(db, item) ??
            SolidBlockTool.LoadOrCreateAsset<ObjectInfo>(SolidBlockTool.ObjectFolder + "/" + thing.Id + ".asset", ref changed);
        changed |= ApplyInfo(info, item, in thing);

        DataItems items = db.ItemDatabases[0];
        ObjectInfoRegistry registry = db.Registries[0];
        if (!items.data.Contains(item)) ItemPipelineValidator.AddToItemDatabase(items, item);
        if (!registry.objectInfos.Contains(info)) ItemPipelineValidator.AddToRegistry(registry, info);
        if (info.Id == ObjectInfoRegistry.NoneId) registry.EditorAssignMissingIds();
        AssetDatabase.SaveAssets();

        registry.Rebuild();
        if (!registry.TryGetIdByPrefab(item.prefab, out int id) || registry.Get(id) != info)
        {
            Debug.LogError($"{Tag} item prefab of {thing.Id} does not resolve to the object", info);
            return null;
        }
        Debug.Log($"{Tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {info.name} (id {info.Id})", info);
        return info;
    }

    private static bool ApplyItem(InventoryItemInfo item, in Thing thing)
    {
        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = thing.Id;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = thing.Stack;
        so.FindProperty("_prefab").objectReferenceValue = thing.Prefab;
        SolidBlockTool.SetIfEmpty(so.FindProperty("_title"), thing.Title);
        SolidBlockTool.SetIfEmpty(so.FindProperty("_description"), thing.Description);
        SerializedProperty sprite = so.FindProperty("_spriteIcon");
        if (sprite.objectReferenceValue == null) sprite.objectReferenceValue = thing.Icon;
        SerializedProperty infoSprite = so.FindProperty("_infoSprite");
        if (infoSprite.objectReferenceValue == null) infoSprite.objectReferenceValue = thing.Icon;
        return SolidBlockTool.Commit(so, item);
    }

    private static bool ApplyInfo(ObjectInfo info, InventoryItemInfo item, in Thing thing)
    {
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = thing.Prefab;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("weight").floatValue = thing.Weight;
        so.FindProperty("decaySeconds").floatValue = thing.DecaySeconds;
        so.FindProperty("mineSpeed").floatValue = thing.MineSpeed;
        return SolidBlockTool.Commit(so, info);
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

    private static Material CreateMaterial(string id, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
        AssetDatabase.CreateAsset(material, MaterialPath(id));
        return material;
    }

    // Placeholders of a few boxes until the things have meshes of their own.
    private static GameObject CreateThread(Material material)
    {
        var root = new GameObject(ThreadId);
        for (int i = 0; i < 3; i++) AddBox(root.transform, material, new Vector3(0f, 0.05f + 0.05f * i, 0f), new Vector3(0.5f, 0.05f, 0.05f), 60f * i);
        return Save(root, ThreadId);
    }

    private static GameObject CreateMaul(Material rock, Material wood)
    {
        var root = new GameObject(MaulId);
        AddBox(root.transform, wood, new Vector3(0f, 0.12f, 0f), new Vector3(1.2f, 0.1f, 0.1f), 0f);
        AddBox(root.transform, rock, new Vector3(0.5f, 0.15f, 0f), new Vector3(0.3f, 0.3f, 0.6f), 0f);
        return Save(root, MaulId);
    }

    private static GameObject Save(GameObject root, string id)
    {
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(id));
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void AddBox(Transform root, Material material, Vector3 at, Vector3 size, float yaw)
    {
        var box = new GameObject("Box");
        box.transform.SetParent(root, false);
        box.transform.localPosition = at;
        box.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        box.transform.localScale = size;
        box.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        box.AddComponent<MeshRenderer>().sharedMaterial = material;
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

    private static Sprite CreateIcon(string id, System.Func<int, int, Color> pixel)
    {
        string path = IconPath(id);
        var texture = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
        for (int y = 0; y < IconSize; y++)
            for (int x = 0; x < IconSize; x++) texture.SetPixel(x, y, pixel(x, y));
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);

        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = IconSize;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
}
