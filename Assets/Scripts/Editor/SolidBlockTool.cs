using System.IO;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public static class SolidBlockTool
{
    public const string ItemId = "SolidBlock";
    public const string Folder = "Assets/Prefabs/Dev";
    public const string PrefabPath = Folder + "/SolidBlock.prefab";
    public const string MaterialPath = Folder + "/SolidBlock.mat";
    public const string IconPath = Folder + "/SolidBlockIcon.png";
    public const string ItemPath = "Assets/Scripts/ScriptableData/Item/ItemInfo/Environment/SolidBlock.asset";
    public const string ObjectPath = ItemPipelineValidator.DefaultInfoFolder + "/Environment/SolidBlock.asset";
    public const string MenuPath = "Tools/Ravine/Dev/Create Test Block";

    private const string Tag = "[SolidBlock]";
    private const int StackSize = 100;
    private const int PoolSize = 32;
    private const int IconSize = 16;
    private const string Description = "A plain solid block, one cell wide and one level high.";
    private static readonly Color BlockColor = new(0.55f, 0.55f, 0.55f, 1f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected exactly one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }

        float buildStep = MapGenerator.BuildStep;
        float levelHeight = ReadLevelHeight(db);
        EnsureFolder();

        bool changed = false;
        Material material = LoadOrCreate(MaterialPath, () => CreateMaterial(), ref changed);
        GameObject prefab = LoadOrCreate(PrefabPath, () => CreatePrefab(material, buildStep, levelHeight), ref changed);
        changed |= FitPrefab(buildStep, levelHeight);
        Sprite icon = LoadOrCreate(IconPath, () => CreateIcon(), ref changed);

        InventoryItemInfo item = FindItem(db) ?? LoadOrCreateAsset<InventoryItemInfo>(ItemPath, ref changed);
        changed |= ApplyItem(item, prefab, icon);

        ObjectInfo info = FindInfo(db, item) ?? LoadOrCreateAsset<ObjectInfo>(ObjectPath, ref changed);
        changed |= ApplyInfo(info, prefab, item);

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
        string cell = $"{buildStep} x {levelHeight} x {buildStep} world units = one cell, {MapGenerator.scale} world units between cell centres";
        if (!resolves) Debug.LogError($"{Tag} item prefab does not resolve to the object, placement will fail", info);
        else Debug.Log($"{Tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {info.name} (id {info.Id}), box {cell}", info);
    }

    private static float ReadLevelHeight(ItemPipelineValidator.Database db)
    {
        if (db.Generators.Length == 0) return 1f;

        var so = new SerializedObject(db.Generators[0]);
        SerializedProperty height = so.FindProperty("chunkGenerationSettings.levelHeight");
        return height != null && height.floatValue > 0f ? height.floatValue : 1f;
    }

    private static bool FitPrefab(float buildStep, float levelHeight)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null) return false;

        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Transform view = root.transform.Find("View");
            if (view == null) return false;

            Vector3 scale = new Vector3(buildStep, levelHeight, buildStep);
            Vector3 position = new Vector3(0f, 0.5f * levelHeight, 0f);
            if (view.localScale == scale && view.localPosition == position) return false;

            view.localScale = scale;
            view.localPosition = position;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static InventoryItemInfo FindItem(ItemPipelineValidator.Database db)
    {
        for (int i = 0; i < db.Items.Length; i++)
            if (db.Items[i].id == ItemId) return db.Items[i];
        return null;
    }

    private static ObjectInfo FindInfo(ItemPipelineValidator.Database db, InventoryItemInfo item)
    {
        for (int i = 0; i < db.Infos.Length; i++)
            if (db.Infos[i].InventoryItemInfo == item) return db.Infos[i];
        return null;
    }

    private static bool ApplyItem(InventoryItemInfo item, GameObject prefab, Sprite icon)
    {
        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = ItemId;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = StackSize;
        so.FindProperty("_prefab").objectReferenceValue = prefab;
        SetIfEmpty(so.FindProperty("_title"), ItemId);
        SetIfEmpty(so.FindProperty("_description"), Description);
        SerializedProperty sprite = so.FindProperty("_spriteIcon");
        if (sprite.objectReferenceValue == null) sprite.objectReferenceValue = icon;
        SerializedProperty infoSprite = so.FindProperty("_infoSprite");
        if (infoSprite.objectReferenceValue == null) infoSprite.objectReferenceValue = icon;
        return Commit(so, item);
    }

    private static bool ApplyInfo(ObjectInfo info, GameObject prefab, InventoryItemInfo item)
    {
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Construction3D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("initialPoolSize").intValue = PoolSize;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Box;
        so.FindProperty("collisionSteps").vector3IntValue = Vector3Int.one;
        so.FindProperty("objectCanBurn").boolValue = false;
        return Commit(so, info);
    }

    private static void SetIfEmpty(SerializedProperty property, string value)
    {
        if (string.IsNullOrWhiteSpace(property.stringValue)) property.stringValue = value;
    }

    private static bool Commit(SerializedObject so, Object target)
    {
        if (!so.ApplyModifiedPropertiesWithoutUndo()) return false;
        EditorUtility.SetDirty(target);
        return true;
    }

    private static T LoadOrCreateAsset<T>(string path, ref bool changed) where T : ScriptableObject
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing != null) return existing;

        var created = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(created, path);
        changed = true;
        return created;
    }

    private static T LoadOrCreate<T>(string path, System.Func<T> create, ref bool changed) where T : Object
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing != null) return existing;

        changed = true;
        return create();
    }

    private static Material CreateMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", BlockColor);
        if (material.HasProperty("_Color")) material.SetColor("_Color", BlockColor);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        AssetDatabase.CreateAsset(material, MaterialPath);
        return material;
    }

    private static GameObject CreatePrefab(Material material, float buildStep, float levelHeight)
    {
        var root = new GameObject(ItemId);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.transform.localScale = new Vector3(buildStep, levelHeight, buildStep);
        view.transform.localPosition = new Vector3(0f, 0.5f * levelHeight, 0f);
        view.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        view.AddComponent<MeshRenderer>().sharedMaterial = material;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static Sprite CreateIcon()
    {
        var texture = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
        var fill = (Color32)BlockColor;
        var edge = new Color32(0, 0, 0, 255);
        for (int y = 0; y < IconSize; y++)
            for (int x = 0; x < IconSize; x++)
            {
                bool border = x == 0 || y == 0 || x == IconSize - 1 || y == IconSize - 1;
                texture.SetPixel(x, y, border ? edge : fill);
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

    private static void EnsureFolder()
    {
        if (AssetDatabase.IsValidFolder(Folder)) return;
        AssetDatabase.CreateFolder("Assets/Prefabs", "Dev");
    }
}
