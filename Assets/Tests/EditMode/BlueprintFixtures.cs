using System.Reflection;
using TheRavine.ObjectControl;
using UnityEngine;

public static class BlueprintFixtures
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    public static ObjectInfo MakeObject(ushort id, int levels = 1, bool placeable = true, Vector2Int[] extra = null, bool buildGrid = true)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        typeof(ObjectInfo).GetField("id", Flags).SetValue(info, id);
        typeof(ObjectInfo).GetField("levels", Flags).SetValue(info, levels);
        typeof(ObjectInfo).GetField("instanceType", Flags).SetValue(info, InstanceType.Interactable);
        if (extra != null) typeof(ObjectInfo).GetField("additionalOccupiedCells", Flags).SetValue(info, extra);
        typeof(ObjectInfo).GetField("buildGrid", Flags).SetValue(info, buildGrid);
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        typeof(InventoryItemInfo).GetField("_isPlaceable", Flags).SetValue(item, placeable);
        typeof(InventoryItemInfo).GetField("_id", Flags).SetValue(item, "item" + id);
        typeof(ObjectInfo).GetField("inventoryItemInfo", Flags).SetValue(info, item);
        return info;
    }

    public static ObjectInfo MakeUnplaceable(ushort id)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        typeof(ObjectInfo).GetField("id", Flags).SetValue(info, id);
        return info;
    }

    public static BlueprintInfo MakeBlueprint(ushort id, int maxCells, int maxRadius, params BlueprintCell[] cells)
    {
        var blueprint = ScriptableObject.CreateInstance<BlueprintInfo>();
        typeof(BlueprintInfo).GetField("id", Flags).SetValue(blueprint, id);
        typeof(BlueprintInfo).GetField("maxCells", Flags).SetValue(blueprint, maxCells);
        typeof(BlueprintInfo).GetField("maxRadius", Flags).SetValue(blueprint, maxRadius);
        typeof(BlueprintInfo).GetField("cells", Flags).SetValue(blueprint, cells);
        return blueprint;
    }

    public static BlueprintCell Cell(int x, int y, int level, int objectId) =>
        new BlueprintCell { Offset = new Vector2Int(x, y), Level = (byte)level, ObjectId = (ushort)objectId };

    public static void Destroy(ObjectInfo info)
    {
        if (info == null) return;
        if (info.InventoryItemInfo != null) Object.DestroyImmediate(info.InventoryItemInfo);
        Object.DestroyImmediate(info);
    }
}
