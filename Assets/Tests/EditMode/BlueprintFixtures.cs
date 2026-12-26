using UnityEngine;

public static class BlueprintFixtures
{
    public static ObjectInfo MakeObject(ushort id, int levels = 1, bool placeable = true, Vector2Int[] extra = null, bool buildGrid = true)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        item.ConfigureForTests("item" + id, placeable: placeable);
        info.ConfigurePlacementForTests(item, levels, extra, buildGrid);
        return info;
    }

    public static ObjectInfo MakeUnplaceable(ushort id)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        return info;
    }

    public static BlueprintInfo MakeBlueprint(ushort id, int maxCells, int maxRadius, params BlueprintCell[] cells)
    {
        var blueprint = ScriptableObject.CreateInstance<BlueprintInfo>();
        blueprint.ConfigureForTests(id, maxCells, maxRadius, cells);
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
