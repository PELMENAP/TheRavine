using Unity.Mathematics;

using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public static class ObjectSensor
{
    private static readonly Unity.Profiling.ProfilerMarker FindMarker = new("Perception.Object");

    public static bool TryFindNearest(IWorldCommandTarget world, ObjectInfoRegistry registry, in float2 self, int radius,
        out float2 position, out float distance, out int prefabId)
    {
        using var scope = FindMarker.Auto();
        PerceptionCounters.Object++;
        position = default;
        distance = -1f;
        prefabId = ObjectInstInfo.PlaceholderId;
        if (world == null || registry == null || radius <= 0) return false;

        radius = math.min(radius, SimulationRules.MaxObjectSenseRadius);
        Position2Int.Unpack(ChunkFoodIndex.CellOf(self.x, self.y), out int cx, out int cy);

        float best  = float.MaxValue;
        bool  found = false;
        for (int dy = -radius; dy <= radius; dy++)
        for (int dx = -radius; dx <= radius; dx++)
        {
            long cell = Position2Int.Pack(cx + dx, cy + dy);
            long worldPos = Position2Int.Pack((cx + dx) * MapGenerator.TerrainScale, (cy + dy) * MapGenerator.TerrainScale);
            if (!world.TryGetObject(worldPos, out ObjectInstInfo inst) || !IsPortable(registry.Get(inst.PrefabID), in inst)) continue;

            float2 center = ChunkFoodIndex.CellCenter(cell);
            float d2 = math.distancesq(center, self);
            if (d2 >= best) continue;

            best     = d2;
            position = center;
            prefabId = inst.PrefabID;
            found    = true;
        }

        if (found) distance = math.sqrt(best);
        return found;
    }

    public static bool IsFuel(ObjectInfo info)
        => info != null && info.ObjectCanBurn && !info.IsFood && !info.HasLifecycle
        && info.InstanceType == InstanceType.Interactable && info.InventoryItemInfo != null
        && info.InventoryItemInfo.isPlaceable && info.PlacementKind == PlacementKind.Surface2D
        && (info.AdditionalOccupiedCells == null || info.AdditionalOccupiedCells.Length == 0)
        && info.OnPickUpPattern == null;

    // A plain item the rules name as building material, lying level 0 where a body can lift it.
    public static bool IsMaterial(ObjectInfo info, in ObjectInstInfo item)
        => info != null && SimulationRules.Frame.BuildingsEnabled && SimulationRules.Active.IsBuildingMaterial(item.PrefabID)
        && info.InventoryItemInfo != null && info.InventoryItemInfo.isPlaceable && item.Amount > 0 && item.Levels == 1;

    // A loose rock no wider than the rules let a body lift; the nest turns it into blocks.
    public static bool IsStone(ObjectInfo info)
        => info != null && info.StoneSize > 0f && SimulationRules.Frame.BuildingsEnabled && info.StoneSize <= SimulationRules.Frame.StoneGatherMaxSize
        && info.InstanceType == InstanceType.Interactable && info.InventoryItemInfo != null && info.InventoryItemInfo.isPlaceable;

    public static bool IsStone(ObjectInfo info, in ObjectInstInfo item)
        => IsStone(info) && item.Amount > 0 && item.Levels == 1 && item.SecondaryCount <= Footprint.Count(info);

    public static bool IsPortable(ObjectInfo info, in ObjectInstInfo item)
        => IsFuel(info, in item) || IsMaterial(info, in item) || IsStone(info, in item);

    public static bool IsFuel(ObjectInfo info, in ObjectInstInfo item)
        => IsFuel(info) && item.Amount > 0 && item.Levels == 1 && item.SecondaryCount <= Footprint.Count(info);
}
