using TheRavine.Editor;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public static class SolidBlockTool
{
    public const string ItemId = "SolidBlock";
    public const string Folder = "Assets/Prefabs/Dev";
    public const string ItemFolder = "Assets/Scripts/ScriptableData/Item/ItemInfo/Environment";
    public const string ObjectFolder = ItemPipelineValidator.DefaultInfoFolder + "/Environment";
    public const string MenuPath = "Tools/TheRavine/Development/Create Test Block";

    public static readonly BlockSize[] Blocks =
    {
        new(ItemId, new Vector3Int(1, 1, 1)),
        new("SolidBlock2x1x1", new Vector3Int(2, 1, 1)),
        new("SolidBlock2x2x2", new Vector3Int(2, 2, 2)),
    };

    public readonly struct BlockSize
    {
        public readonly string Id;
        public readonly Vector3Int Steps;

        public BlockSize(string id, Vector3Int steps)
        {
            Id = id;
            Steps = steps;
        }

        public string PrefabPath => Folder + "/" + Id + ".prefab";
        public string ItemPath => ItemFolder + "/" + Id + ".asset";
        public string ObjectPath => ObjectFolder + "/" + Id + ".asset";
        public Vector3 OffsetSteps => new(0.5f * (Steps.x - 1), 0f, 0.5f * (Steps.z - 1));
        public Vector3 ViewScale(float buildStep, float levelHeight) => new(Steps.x * buildStep, Steps.y * levelHeight, Steps.z * buildStep);
        public Vector3 ViewCentre(float buildStep, float levelHeight) =>
            new(OffsetSteps.x * buildStep, 0.5f * Steps.y * levelHeight, OffsetSteps.z * buildStep);

        public Vector2Int[] ExtraCells()
        {
            var cells = new Vector2Int[Steps.x * Steps.z - 1];
            int n = 0;
            for (int x = 0; x < Steps.x; x++)
                for (int z = 0; z < Steps.z; z++)
                    if (x != 0 || z != 0) cells[n++] = new Vector2Int(x, z);
            return cells;
        }
    }

    private const string Tag = "[SolidBlock]";
    private const int StackSize = 100;
    private const int PoolSize = 32;
    private static readonly Color BlockColor = new(0.55f, 0.55f, 0.55f, 1f);

    [MenuItem(MenuPath)]
    public static void Create() => Create(Blocks);

    // Writes the given blocks the same way as the test blocks; a rock mass or any other plain block can ride on it.
    public static void Create(BlockSize[] blocks)
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected exactly one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }

        float buildStep = MapGenerator.BuildScale;
        float levelHeight = ReadLevelHeight(db);
        EnsureFolder();

        bool changed = false;
        Material material = ItemModelAssets.SharedMaterial();
        for (int i = 0; i < blocks.Length; i++)
        {
            bool appearance = IsPaletteBlock(blocks[i]);
            changed |= CreateBlock(db, blocks[i], material, buildStep, levelHeight, appearance);
            db = ItemPipelineValidator.Load();
        }

        if (changed) AssetDatabase.SaveAssets();
        db.Registries[0].Rebuild();
    }

    private static bool IsPaletteBlock(BlockSize size)
    {
        for (int i = 0; i < Blocks.Length; i++)
            if (Blocks[i].Id == size.Id && Blocks[i].Steps == size.Steps) return true;
        return false;
    }

    private static bool CreateBlock(ItemPipelineValidator.Database db, BlockSize block, Material material, float buildStep, float levelHeight, bool appearance)
    {
        bool changed = false;
        GameObject prefab = LoadOrCreate(block.PrefabPath, () => CreatePrefab(block, material, buildStep, levelHeight), ref changed);
        changed |= FitPrefab(block, buildStep, levelHeight);
        if (appearance) changed |= ApplyAppearanceAssets(block);
        InventoryItemInfo item = FindItem(db, block.Id) ?? LoadOrCreateAsset<InventoryItemInfo>(block.ItemPath, ref changed);
        bool missingIcon = item.spriteIcon == null || ItemPipelineStubs.IsStub(item.spriteIcon);
        bool missingInfo = item.infoSprite == null || ItemPipelineStubs.IsStub(item.infoSprite);
        Sprite icon = missingIcon || missingInfo ? ItemIconBaker.Bake(block.Id, prefab) : null;
        changed |= ApplyItem(item, block, prefab, icon);

        ObjectInfo info = FindInfo(db, item) ?? LoadOrCreateAsset<ObjectInfo>(block.ObjectPath, ref changed);
        changed |= ApplyInfo(info, block, prefab, item, appearance);

        ObjectInfoRegistry registry = db.Registries[0];
        DataItems items = db.ItemDatabases[0];
        if (!items.data.Contains(item))
        {
            ItemPipelineValidator.AddToItemDatabase(items, item);
            changed = true;
        }
        if (!registry.objectInfos.Contains(info))
        {
            ItemPipelineValidator.AddToRegistry(registry, info);
            changed = true;
        }
        if (info.Id == ObjectInfoRegistry.NoneId)
        {
            registry.EditorAssignMissingIds();
            changed = true;
        }

        if (changed) AssetDatabase.SaveAssets();

        registry.Rebuild();
        bool resolves = registry.TryGetIdByPrefab(item.prefab, out int id) && registry.Get(id) == info;
        Vector3 size = block.ViewScale(buildStep, levelHeight);
        if (!resolves) Debug.LogError($"{Tag} item prefab of {block.Id} does not resolve to the object, placement will fail", info);
        else Debug.Log($"{Tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {info.name} (id {info.Id}), {block.Steps.x} x {block.Steps.y} x {block.Steps.z} steps = {size.x} x {size.y} x {size.z} world units", info);
        return changed;
    }

    internal static float ReadLevelHeight(ItemPipelineValidator.Database db)
    {
        if (db.Generators.Length == 0) return 1f;

        var so = new SerializedObject(db.Generators[0]);
        SerializedProperty height = so.FindProperty("chunkGenerationSettings.levelHeight");
        return height != null && height.floatValue > 0f ? height.floatValue : 1f;
    }

    private static bool ApplyAppearanceAssets(BlockSize block)
    {
        if (!ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Unit, ConstructionAppearanceCatalog.Stone, out var appearance))
            return false;
        var shader = Resources.Load<Shader>("Rendering/ConstructionBlock");
        if (shader == null) return false;

        bool changed = false;
        const string folder = "Assets/Material/Items/";
        Texture2DArray layers = ConstructionAppearanceCatalog.Active?.Textures;
        if (layers == null)
            layers = LoadOrCreate(folder + "ConstructionPatterns.asset", () =>
            {
                var texture = ConstructionAppearanceCatalog.CreateBuiltInTextures(keepReadable: true);
                AssetDatabase.CreateAsset(texture, folder + "ConstructionPatterns.asset");
                return texture;
            }, ref changed);

        Material material = LoadOrCreate(folder + "Construction.mat", () =>
        {
            var created = new Material(shader) { enableInstancing = true };
            AssetDatabase.CreateAsset(created, folder + "Construction.mat");
            return created;
        }, ref changed);
        if (material.GetTexture("_Layers") != layers)
        {
            material.SetTexture("_Layers", layers);
            EditorUtility.SetDirty(material);
            changed = true;
        }

        const string meshPath = ItemModelAssets.MeshFolder + "/ConstructionCube.mesh";
        var complete = ConstructionAppearanceCatalog.CreateDefaultMesh(in appearance);
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        if (mesh == null)
        {
            mesh = complete;
            AssetDatabase.CreateAsset(mesh, meshPath);
        }
        else
        {
            EditorUtility.CopySerialized(complete, mesh);
            Object.DestroyImmediate(complete);
        }
        EditorUtility.SetDirty(mesh);
        changed = true;

        GameObject root = PrefabUtility.LoadPrefabContents(block.PrefabPath);
        try
        {
            Transform view = root.transform.Find("View");
            if (view == null || !view.TryGetComponent(out MeshFilter filter) || !view.TryGetComponent(out MeshRenderer renderer))
                return changed;
            if (filter.sharedMesh == mesh && renderer.sharedMaterial == material) return changed;
            filter.sharedMesh = mesh;
            renderer.sharedMaterial = material;
            PrefabUtility.SaveAsPrefabAsset(root, block.PrefabPath);
            return true;
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static bool FitPrefab(BlockSize block, float buildStep, float levelHeight)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(block.PrefabPath) == null) return false;

        GameObject root = PrefabUtility.LoadPrefabContents(block.PrefabPath);
        try
        {
            Transform view = root.transform.Find("View");
            if (view == null) return false;

            Vector3 scale = block.ViewScale(buildStep, levelHeight);
            Vector3 position = block.ViewCentre(buildStep, levelHeight);
            if (view.localScale == scale && view.localPosition == position) return false;

            view.localScale = scale;
            view.localPosition = position;
            PrefabUtility.SaveAsPrefabAsset(root, block.PrefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    internal static InventoryItemInfo FindItem(ItemPipelineValidator.Database db, string id)
    {
        for (int i = 0; i < db.Items.Length; i++)
            if (db.Items[i].id == id) return db.Items[i];
        return null;
    }

    internal static ObjectInfo FindInfo(ItemPipelineValidator.Database db, InventoryItemInfo item)
    {
        for (int i = 0; i < db.Infos.Length; i++)
            if (db.Infos[i].InventoryItemInfo == item) return db.Infos[i];
        return null;
    }

    private static bool ApplyItem(InventoryItemInfo item, BlockSize block, GameObject prefab, Sprite icon)
    {
        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = block.Id;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = StackSize;
        so.FindProperty("_prefab").objectReferenceValue = prefab;
        SetIfEmpty(so.FindProperty("_title"), block.Id);
        SetIfEmpty(so.FindProperty("_description"), $"A plain solid block, {block.Steps.x} x {block.Steps.y} x {block.Steps.z} cells.");
        SerializedProperty sprite = so.FindProperty("_spriteIcon");
        if ((sprite.objectReferenceValue == null || ItemPipelineStubs.IsStub(sprite.objectReferenceValue as Sprite)) && icon != null)
            sprite.objectReferenceValue = icon;
        SerializedProperty infoSprite = so.FindProperty("_infoSprite");
        if ((infoSprite.objectReferenceValue == null || ItemPipelineStubs.IsStub(infoSprite.objectReferenceValue as Sprite)) && icon != null)
            infoSprite.objectReferenceValue = icon;
        return Commit(so, item);
    }

    private static bool ApplyInfo(ObjectInfo info, BlockSize block, GameObject prefab, InventoryItemInfo item, bool appearance)
    {
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Construction3D;
        so.FindProperty("levels").intValue = block.Steps.y;
        SetCells(so.FindProperty("additionalOccupiedCells"), block.ExtraCells());
        so.FindProperty("buildGrid").boolValue = true;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("initialPoolSize").intValue = PoolSize;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Box;
        so.FindProperty("collisionSteps").vector3IntValue = block.Steps;
        so.FindProperty("collisionOffsetSteps").vector3Value = block.OffsetSteps;
        so.FindProperty("objectCanBurn").boolValue = false;
        if (appearance && so.FindProperty("defaultAppearanceId").intValue == 0)
            so.FindProperty("defaultAppearanceId").intValue = ConstructionAppearanceCatalog.Stone;
        return Commit(so, info);
    }

    internal static void SetCells(SerializedProperty array, Vector2Int[] cells)
    {
        array.arraySize = cells.Length;
        for (int i = 0; i < cells.Length; i++) array.GetArrayElementAtIndex(i).vector2IntValue = cells[i];
    }

    internal static void SetIfEmpty(SerializedProperty property, string value)
    {
        if (string.IsNullOrWhiteSpace(property.stringValue)) property.stringValue = value;
    }

    internal static bool Commit(SerializedObject so, Object target)
    {
        if (!so.ApplyModifiedPropertiesWithoutUndo()) return false;
        EditorUtility.SetDirty(target);
        return true;
    }

    internal static T LoadOrCreateAsset<T>(string path, ref bool changed) where T : ScriptableObject
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing != null) return existing;

        var created = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(created, path);
        changed = true;
        return created;
    }

    internal static T LoadOrCreate<T>(string path, System.Func<T> create, ref bool changed) where T : Object
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing != null) return existing;

        changed = true;
        return create();
    }

    private static GameObject CreatePrefab(BlockSize block, Material material, float buildStep, float levelHeight)
    {
        var root = new GameObject(block.Id);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.transform.localScale = block.ViewScale(buildStep, levelHeight);
        view.transform.localPosition = block.ViewCentre(buildStep, levelHeight);
        view.AddComponent<MeshFilter>().sharedMesh = ItemModelAssets.Box(ItemId, BlockColor, ItemModelAssets.Stone);
        view.AddComponent<MeshRenderer>().sharedMaterial = material;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, block.PrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    internal static void EnsureFolder()
    {
        if (AssetDatabase.IsValidFolder(Folder)) return;
        AssetDatabase.CreateFolder("Assets/Prefabs", "Dev");
    }
}
