using System.IO;
using UnityEditor;
using UnityEngine;
using TheRavine.ObjectControl;

public static class EmberTool
{
    public const string ItemId = "Ember";
    public const string Folder = "Assets/Prefabs/Dev";
    public const string PrefabPath = Folder + "/" + ItemId + ".prefab";
    public const string MaterialPath = ThingTool.MaterialFolder + "/" + ItemId + ".mat";
    public const string IconPath = Folder + "/" + ItemId + "Icon.png";
    public const string ItemPath = "Assets/Scripts/ScriptableData/Item/ItemInfo/Environment/" + ItemId + ".asset";
    public const string ObjectPath = ItemPipelineValidator.DefaultInfoFolder + "/Environment/" + ItemId + ".asset";
    public const string MenuPath = "Tools/Ravine/Dev/Create Ember";

    private const string Tag = "[Ember]";
    private const int IconSize = 16;
    private const float ViewSize = 0.3f;
    private static readonly Color FlameColor = new(1f, 0.62f, 0.28f, 1f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected exactly one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }

        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Prefabs", "Dev");

        bool changed = false;
        Material material = LoadOrCreate(MaterialPath, CreateMaterial, ref changed);
        GameObject prefab = LoadOrCreate(PrefabPath, () => CreatePrefab(material), ref changed);
        Sprite icon = LoadOrCreate(IconPath, CreateIcon, ref changed);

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
        if (!resolves) Debug.LogError($"{Tag} item prefab does not resolve to the object, holding will fail", info);
        else Debug.Log($"{Tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {info.name} (id {info.Id})", info);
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
        so.FindProperty("_isPlaceable").boolValue = false;
        so.FindProperty("_maxItemsInInventorySlot").intValue = 1;
        so.FindProperty("_prefab").objectReferenceValue = prefab;
        SetIfEmpty(so.FindProperty("_title"), ItemId);
        SetIfEmpty(so.FindProperty("_description"), "A small flame that never goes out. It lights and warms the one who holds it.");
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
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("initialPoolSize").intValue = 4;
        so.FindProperty("objectCanBurn").boolValue = false;
        so.FindProperty("emitsWhenHeld").boolValue = true;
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
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", FlameColor);
        if (material.HasProperty("_Color")) material.SetColor("_Color", FlameColor);
        AssetDatabase.CreateAsset(material, MaterialPath);
        return material;
    }

    private static GameObject CreatePrefab(Material material)
    {
        var root = new GameObject(ItemId);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.transform.localScale = Vector3.one * ViewSize;
        view.transform.localPosition = new Vector3(0f, ViewSize * 0.5f, 0f);
        view.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        view.AddComponent<MeshRenderer>().sharedMaterial = material;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static Sprite CreateIcon()
    {
        var texture = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
        var clear = new Color32(0, 0, 0, 0);
        var fill = (Color32)FlameColor;
        float centre = (IconSize - 1) * 0.5f;
        float radius = IconSize * 0.35f;
        for (int y = 0; y < IconSize; y++)
            for (int x = 0; x < IconSize; x++)
            {
                float dx = x - centre, dy = y - centre;
                texture.SetPixel(x, y, dx * dx + dy * dy <= radius * radius ? fill : clear);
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
