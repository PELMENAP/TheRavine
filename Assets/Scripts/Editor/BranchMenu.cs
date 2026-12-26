using System.IO;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the branch, the fuel of the world: a small item that burns, lies under trees when a chunk is generated and falls when a tree dies.
// A rerun changes nothing that is already in place.
public static class BranchMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Branches";
    public const string ItemId = "Branch";
    public const string Folder = "Assets/Prefabs/Structs/Enviroment";
    public const string PrefabPath = Folder + "/" + ItemId + ".prefab";
    public const string MaterialPath = ThingTool.MaterialFolder + "/" + ItemId + ".mat";
    public const string IconPath = Folder + "/" + ItemId + "Icon.png";
    public const string ItemPath = SolidBlockTool.ItemFolder + "/" + ItemId + ".asset";
    public const string ObjectPath = SolidBlockTool.ObjectFolder + "/" + ItemId + ".asset";
    public const float Density = 45f;
    public const int MinDistance = 2;
    public const float NoiseThreshold = 0.38f;
    public const int BirchDeathBranches = 4;
    public const int SpruceDeathBranches = 6;

    private const string TreeFolder = ItemPipelineValidator.DefaultInfoFolder + "/Tree";
    private const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";
    private const string Tag = "[Branch]";
    private const int StackSize = 20;
    private const int IconSize = 16;
    private static readonly Color BarkColor = new(0.36f, 0.27f, 0.19f, 1f);

    public const string SpruceDeathPattern = TreeFolder + "/Spruce/Dead/SpruceDeadPattern.asset";

    public static readonly string[] DeathPatterns =
    {
        TreeFolder + "/Birch/Dead/BirchDeadPattern.asset",
        SpruceDeathPattern,
    };

    // The profile of what lies under a tree takes the place, height and climate of the grown tree it lies under.
    private static readonly string[] TreeProfiles = { "Birch", "Spruce" };

    public static string ProfilePath(string tree, string id = ItemId) => $"{ProfileFolder}/{tree}/{tree}{id}SpawnProfile.asset";

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1 || db.Generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems, one ObjectInfoRegistry and one MapGenerator, found {db.ItemDatabases.Length}, {db.Registries.Length} and {db.Generators.Length}");
            return;
        }

        bool changed = false;
        Material material = SolidBlockTool.LoadOrCreate(MaterialPath, CreateMaterial, ref changed);
        GameObject prefab = SolidBlockTool.LoadOrCreate(PrefabPath, () => CreatePrefab(material), ref changed);
        Sprite icon = SolidBlockTool.LoadOrCreate(IconPath, CreateIcon, ref changed);

        InventoryItemInfo item = SolidBlockTool.FindItem(db, ItemId) ?? SolidBlockTool.LoadOrCreateAsset<InventoryItemInfo>(ItemPath, ref changed);
        changed |= ApplyItem(item, prefab, icon);
        ObjectInfo info = SolidBlockTool.FindInfo(db, item) ?? SolidBlockTool.LoadOrCreateAsset<ObjectInfo>(ObjectPath, ref changed);
        changed |= ApplyInfo(info, prefab, item);

        DataItems items = db.ItemDatabases[0];
        ObjectInfoRegistry registry = db.Registries[0];
        if (!items.data.Contains(item)) ItemPipelineValidator.AddToItemDatabase(items, item);
        if (!registry.objectInfos.Contains(info)) ItemPipelineValidator.AddToRegistry(registry, info);
        if (info.Id == ObjectInfoRegistry.NoneId) registry.EditorAssignMissingIds();

        for (int i = 0; i < DeathPatterns.Length; i++)
            EnsureCopies(Tag, DeathPatterns[i], info, DeathPatterns[i] == SpruceDeathPattern ? SpruceDeathBranches : BirchDeathBranches);
        for (int i = 0; i < TreeProfiles.Length; i++) AddProfile(Tag, db.Generators[0], TreeProfiles[i], ItemId, info, true);

        AssetDatabase.SaveAssets();
        registry.Rebuild();
        if (!registry.TryGetIdByPrefab(item.prefab, out int id) || registry.Get(id) != info)
            Debug.LogError($"{Tag} item prefab does not resolve to the object", info);
        else Debug.Log($"{Tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {info.name} (id {info.Id})", info);
    }

    internal static void AddToPattern(string tag, string path, ObjectInfo info)
    {
        var pattern = AssetDatabase.LoadAssetAtPath<SpreadPattern>(path);
        if (pattern == null)
        {
            Debug.LogError($"{tag} {path} not found, this tree leaves no {info.name}");
            return;
        }
        pattern.other ??= System.Array.Empty<ObjectInfo>();
        if (System.Array.IndexOf(pattern.other, info) >= 0) return;
        ArrayUtility.Add(ref pattern.other, info);
        EditorUtility.SetDirty(pattern);
    }

    internal static int EnsureCopies(string tag, string path, ObjectInfo info, int copies)
    {
        var pattern = AssetDatabase.LoadAssetAtPath<SpreadPattern>(path);
        if (pattern == null)
        {
            Debug.LogError($"{tag} {path} not found, this tree leaves no {info.name}");
            return 0;
        }
        pattern.other ??= System.Array.Empty<ObjectInfo>();
        int present = 0;
        for (int i = 0; i < pattern.other.Length; i++)
            if (pattern.other[i] == info) present++;
        int added = 0;
        while (present < copies)
        {
            ArrayUtility.Add(ref pattern.other, info);
            present++;
            added++;
        }
        if (added > 0) EditorUtility.SetDirty(pattern);
        return added;
    }

    internal static void AddProfile(string tag, MapGenerator generator, string tree, string id, ObjectInfo info, bool tuneBranch = false)
    {
        string path = ProfilePath(tree, id);
        var profile = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(path);
        if (profile == null)
        {
            string source = $"{ProfileFolder}/{tree}/{tree}SpawnProfile.asset";
            if (!AssetDatabase.CopyAsset(source, path))
            {
                Debug.LogError($"{tag} {source} could not be copied, no {id} under this tree");
                return;
            }
            profile = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(path);
            profile.density = tuneBranch ? Density : 8f;
            if (tuneBranch)
            {
                profile.minDistance = MinDistance;
                profile.mask.noiseThreshold = NoiseThreshold;
            }
            profile.objectInfo = info;
            EditorUtility.SetDirty(profile);
        }

        ObjectSpawnProfileSO[] profiles = generator.Settings?.spawnProfiles;
        if (profiles == null || System.Array.IndexOf(profiles, profile) < 0) ItemPipelineValidator.AddToGenerator(generator, profile);
    }

    private static bool ApplyItem(InventoryItemInfo item, GameObject prefab, Sprite icon)
    {
        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = ItemId;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = StackSize;
        so.FindProperty("_prefab").objectReferenceValue = prefab;
        SolidBlockTool.SetIfEmpty(so.FindProperty("_title"), ItemId);
        SolidBlockTool.SetIfEmpty(so.FindProperty("_description"), "A dry branch. It burns and warms a nest.");
        SerializedProperty sprite = so.FindProperty("_spriteIcon");
        if (sprite.objectReferenceValue == null) sprite.objectReferenceValue = icon;
        SerializedProperty infoSprite = so.FindProperty("_infoSprite");
        if (infoSprite.objectReferenceValue == null) infoSprite.objectReferenceValue = icon;
        return SolidBlockTool.Commit(so, item);
    }

    // The fields ObjectSensor.IsFuel asks for: burnable, no food, no life cycle, one cell on the ground, taken without a trace.
    private static bool ApplyInfo(ObjectInfo info, GameObject prefab, InventoryItemInfo item)
    {
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("objectCanBurn").boolValue = true;
        return SolidBlockTool.Commit(so, info);
    }

    private static Material CreateMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", BarkColor);
        if (material.HasProperty("_Color")) material.SetColor("_Color", BarkColor);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
        AssetDatabase.CreateAsset(material, MaterialPath);
        return material;
    }

    // A placeholder of two crossed sticks until the branch has a mesh of its own.
    private static GameObject CreatePrefab(Material material)
    {
        var root = new GameObject(ItemId);
        AddStick(root.transform, material, 1.1f, 25f);
        AddStick(root.transform, material, 0.7f, -40f);
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void AddStick(Transform root, Material material, float length, float yaw)
    {
        var stick = new GameObject("Stick");
        stick.transform.SetParent(root, false);
        stick.transform.localPosition = new Vector3(0f, 0.06f, 0f);
        stick.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        stick.transform.localScale = new Vector3(length, 0.1f, 0.1f);
        stick.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        stick.AddComponent<MeshRenderer>().sharedMaterial = material;
    }

    private static Sprite CreateIcon()
    {
        var texture = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
        for (int y = 0; y < IconSize; y++)
            for (int x = 0; x < IconSize; x++)
            {
                bool stem = Mathf.Abs(x - y) <= 1 && x > 1 && x < IconSize - 2;
                bool twig = x + y == IconSize && x < IconSize / 2 && x > 2;
                texture.SetPixel(x, y, stem || twig ? BarkColor : Color.clear);
            }
        File.WriteAllBytes(IconPath, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);

        AssetDatabase.ImportAsset(IconPath, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(IconPath);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = IconSize;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(IconPath);
    }
}
