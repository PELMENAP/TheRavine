using TheRavine.Editor;
using UnityEditor;
using UnityEngine;
using TheRavine.ObjectControl;

// What the menus that write small things share: the item, its object, their place in the databases and a placeholder look.
public static class ThingTool
{
    private const string Folder = BranchMenu.Folder;
    public const string MaterialFolder = "Assets/Material/Items";

    public struct Thing
    {
        public string Id;
        public string Title;
        public string Description;
        public int Stack;
        public float Weight;
        public float DecaySeconds;
        public float MineSpeed;
        public GameObject Prefab;
    }

    public static string PrefabPath(string id) => Folder + "/" + id + ".prefab";

    public static ObjectInfo Write(string tag, Thing thing)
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
            Debug.LogError($"{tag} item prefab of {thing.Id} does not resolve to the object", info);
            return null;
        }
        Debug.Log($"{tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {info.name} (id {info.Id})", info);
        return info;
    }

    private static bool ApplyItem(InventoryItemInfo item, in Thing thing)
    {
        bool missingIcon = item.spriteIcon == null || ItemPipelineStubs.IsStub(item.spriteIcon);
        bool missingInfo = item.infoSprite == null || ItemPipelineStubs.IsStub(item.infoSprite);
        Sprite icon = missingIcon || missingInfo ? ItemIconBaker.Bake(thing.Id, thing.Prefab) : null;
        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = thing.Id;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = thing.Stack;
        so.FindProperty("_prefab").objectReferenceValue = thing.Prefab;
        SolidBlockTool.SetIfEmpty(so.FindProperty("_title"), thing.Title);
        SolidBlockTool.SetIfEmpty(so.FindProperty("_description"), thing.Description);
        SerializedProperty sprite = so.FindProperty("_spriteIcon");
        if (missingIcon && icon != null) sprite.objectReferenceValue = icon;
        SerializedProperty infoSprite = so.FindProperty("_infoSprite");
        if (missingInfo && icon != null) infoSprite.objectReferenceValue = icon;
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

    // Makes an object a material of craft. One that already is a material keeps its vector, so tuning in the asset survives a rerun.
    public static bool WriteMaterial(ObjectInfo info, in MaterialVector vector)
    {
        if (info.IsMaterial) return false;
        var so = new SerializedObject(info);
        so.FindProperty("isMaterial").boolValue = true;
        WriteVector(so.FindProperty("material"), in vector);
        return SolidBlockTool.Commit(so, info);
    }

    // Writes a recipe under its number. An asset that is there is left as it is.
    public static bool WriteAttractor(int number, ObjectInfo result, in MaterialVector target, in MaterialVector weights, float radius, float unitWeight, int maxUnits)
    {
        string path = AttractorPath(result.InventoryItemInfo.id);
        if (AssetDatabase.LoadAssetAtPath<CraftAttractor>(path) != null) return false;

        if (!AssetDatabase.IsValidFolder("Assets/Resources/" + CraftAttractor.ResourcesFolder)) AssetDatabase.CreateFolder("Assets/Resources", CraftAttractor.ResourcesFolder);
        bool changed = false;
        var so = new SerializedObject(SolidBlockTool.LoadOrCreateAsset<CraftAttractor>(path, ref changed));
        so.FindProperty("number").intValue = number;
        so.FindProperty("result").objectReferenceValue = result;
        WriteVector(so.FindProperty("target"), in target);
        WriteVector(so.FindProperty("axisWeights"), in weights);
        so.FindProperty("radius").floatValue = radius;
        so.FindProperty("unitWeight").floatValue = unitWeight;
        so.FindProperty("maxUnits").intValue = maxUnits;
        return SolidBlockTool.Commit(so, so.targetObject);
    }

    // What a thing does in the hands. Values that are already there are left as they are.
    public static void WriteHeld(ObjectInfo info, float strikeMul, float uses, float flameSeconds)
    {
        if (info.StrikeMul != 1f || info.ExpectedUses != 0f || info.FlameSeconds != 0f) return;
        var so = new SerializedObject(info);
        so.FindProperty("emitsWhenHeld").boolValue |= flameSeconds > 0f;
        so.FindProperty("flameSeconds").floatValue = flameSeconds;
        so.FindProperty("strikeMul").floatValue = strikeMul;
        so.FindProperty("expectedUses").floatValue = uses;
        SolidBlockTool.Commit(so, info);
    }

    // What taking the thing apart gives back; a recipe that has a list keeps it.
    public static void WriteSalvage(ObjectInfo result, ObjectInfo thing, int units)
    {
        var attractor = AssetDatabase.LoadAssetAtPath<CraftAttractor>(AttractorPath(result.InventoryItemInfo.id));
        if (attractor == null || thing == null || (attractor.Salvage != null && attractor.Salvage.Length > 0)) return;
        var so = new SerializedObject(attractor);
        SerializedProperty list = so.FindProperty("salvage");
        list.arraySize = 1;
        SerializedProperty part = list.GetArrayElementAtIndex(0);
        part.FindPropertyRelative("thing").objectReferenceValue = thing;
        part.FindPropertyRelative("units").intValue = units;
        SolidBlockTool.Commit(so, attractor);
    }

    public static string AttractorPath(string itemId) => $"Assets/Resources/{CraftAttractor.ResourcesFolder}/{itemId}.asset";

    private static void WriteVector(SerializedProperty property, in MaterialVector vector)
    {
        property.FindPropertyRelative("hardness").floatValue = vector.hardness;
        property.FindPropertyRelative("binding").floatValue = vector.binding;
        property.FindPropertyRelative("energy").floatValue = vector.energy;
        property.FindPropertyRelative("conductivity").floatValue = vector.conductivity;
        property.FindPropertyRelative("bioactivity").floatValue = vector.bioactivity;
        property.FindPropertyRelative("mass").floatValue = vector.mass;
    }

    public static GameObject Save(GameObject root, string id)
    {
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(id));
        Object.DestroyImmediate(root);
        return prefab;
    }

    public static void AddBox(Transform root, Mesh mesh, Vector3 at, Vector3 size, float yaw)
    {
        var box = new GameObject("Box");
        box.transform.SetParent(root, false);
        box.transform.localPosition = at;
        box.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        box.transform.localScale = size;
        box.AddComponent<MeshFilter>().sharedMesh = mesh;
        box.AddComponent<MeshRenderer>().sharedMaterial = ItemModelAssets.SharedMaterial();
    }
}
