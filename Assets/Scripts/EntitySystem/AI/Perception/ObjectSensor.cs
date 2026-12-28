using Unity.Mathematics;
using TheRavine.EntitySystem.AI.Perception;

using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// A thing a creature sees. Cell is the build cell the object is anchored to.
public struct ObjectSighting
{
    public bool   Valid;
    public int    PrefabId;
    public long   Cell;
    public float2 Position;
    public float  Distance;

    public static ObjectSighting None => new ObjectSighting { PrefabId = ObjectInstInfo.PlaceholderId, Distance = -1f };
}

public static class ObjectSensor
{
    private static readonly Unity.Profiling.ProfilerMarker FindMarker = new("Perception.Object");

    public static SpatialMemory.Kind Resource(ObjectInfo info)
    {
        if (info != null && info.CanGather) info = info.GatherYield;
        return IsStone(info) ? SpatialMemory.Kind.Stone : IsFuel(info) ? SpatialMemory.Kind.Fuel : SpatialMemory.Kind.Material;
    }

    public static bool Standing(BuildSiteBoard sites, long cell)
    {
        if (sites == null) return false;
        var position = new float2(Position2Int.GetX(cell), Position2Int.GetY(cell));
        foreach (var site in sites.Slots)
            if (site.Active && site.GroundStanding > 0 && site.Covers(position) && site.TryFindCell(cell, 0, out int i) && site.IsStanding(i)) return true;
        return false;
    }

    public static bool TryFindNearest(IWorldCommandTarget world, ObjectInfoRegistry registry, in float2 self, int radius,
        out float2 position, out float distance, out int prefabId, SpatialMemory.Kind? wanted = null, BuildSiteBoard sites = null)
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

            if ((wanted.HasValue && Resource(registry.Get(inst.PrefabID)) != wanted) || Standing(sites, worldPos)) continue;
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

    // One pass over the cells around a body for two answers: the nearest thing it can lift, whatever it is, and, when harvest is asked for,
    // the nearest one the nest has a use for (IsPortable). The chunk is looked up once and then indexed. skipCell is overlooked while skip is set.
    // craft, when given, is offered everything the body can lift, its own put cell too.
    public static void Scan(MapGenerator map, ObjectInfoRegistry registry, in float2 self, int radius, float maxWeight, bool harvest,
        bool skip, long skipCell, out ObjectSighting thing, out ObjectSighting forNest, CraftReach craft = null, SpatialMemory.Kind? wanted = null, BuildSiteBoard sites = null)
    {
        using var scope = FindMarker.Auto();
        PerceptionCounters.Object++;
        thing   = ObjectSighting.None;
        forNest = ObjectSighting.None;
        if (map == null || registry == null || radius <= 0) return;

        radius = math.min(radius, SimulationRules.MaxObjectSenseRadius);
        var traits = ObjectTraitsTable.For(registry);
        Position2Int.Unpack(ChunkFoodIndex.CellOf(self.x, self.y), out int cx, out int cy);
        int x0 = (cx - radius) * MapGenerator.BuildSub, x1 = (cx + radius + 1) * MapGenerator.BuildSub - 1;
        int z0 = (cy - radius) * MapGenerator.BuildSub, z1 = (cy + radius + 1) * MapGenerator.BuildSub - 1;

        float bestThing = float.MaxValue, bestNest = float.MaxValue;
        for (int chz = z0 >> MapGenerator.BuildRowShift; chz <= z1 >> MapGenerator.BuildRowShift; chz++)
        for (int chx = x0 >> MapGenerator.BuildRowShift; chx <= x1 >> MapGenerator.BuildRowShift; chx++)
        {
            if (!map.TryGetChunk(Position2Int.Pack(chx, chz), out ChunkData cd) || cd == null) continue;

            int baseX = chx << MapGenerator.BuildRowShift, baseZ = chz << MapGenerator.BuildRowShift;
            int fromX = math.max(x0 - baseX, 0), toX = math.min(x1 - baseX, MapGenerator.BuildRowMask);
            int fromZ = math.max(z0 - baseZ, 0), toZ = math.min(z1 - baseZ, MapGenerator.BuildRowMask);
            for (int z = fromZ; z <= toZ; z++)
            for (int x = fromX; x <= toX; x++)
            {
                // Only the anchor cell of an object holds a positive handle.
                int handle = cd.Occupancy[z * MapGenerator.BuildSide + x];
                if (handle <= 0 || handle > cd.Objects.Length) continue;

                ref readonly ObjectInstInfo inst = ref cd.Objects.ElementAt(handle - 1);
                if (inst.BaseLevel != 0 || inst.Amount <= 0) continue;
                ObjectInfo info = registry.Get(inst.PrefabID);
                if (info == null) continue;

                // A natural object fills its terrain cell; a block only its own build cell.
                float half = (info.BuildGrid ? MapGenerator.BuildScale : MapGenerator.TerrainScale) * 0.5f;
                var center = new float2((baseX + x) * MapGenerator.BuildScale + half, (baseZ + z) * MapGenerator.BuildScale + half);
                float d2 = math.distancesq(center, self);
                bool nearer = d2 < bestThing;
                if (!nearer && craft == null && (!harvest || d2 >= bestNest)) continue;
                long cell = Position2Int.Pack((baseX + x) * MapGenerator.BuildScale, (baseZ + z) * MapGenerator.BuildScale);
                if (Standing(sites, cell)) continue;
                bool matches = !wanted.HasValue || (Resource(info) == wanted && IsPortable(info.CanGather ? info.GatherYield : info,
                    info.CanGather && info.GatherYield != null ? info.GatherYield.Id : info.Id, info.CanGather ? info.GatherAmount : inst.Amount));
                bool lifts = (nearer || craft != null) && !info.CanGather && (uint)inst.PrefabID < (uint)traits.Length && traits[inst.PrefabID].Liftable && traits[inst.PrefabID].Weight <= maxWeight;
                if (lifts) craft?.Offer(in inst, info, cell, d2);
                if (!matches || (skip && cell == skipCell)) continue;

                ObjectInfo gather = info.CanGather ? info.GatherYield : null;
                bool gathers = gather != null && (uint)gather.Id < (uint)traits.Length && traits[gather.Id].Liftable && traits[gather.Id].Weight <= maxWeight;
                if (nearer && (lifts || gathers))
                {
                    bestThing = d2;
                    thing = new ObjectSighting { Valid = true, PrefabId = inst.PrefabID, Cell = cell, Position = center };
                }
                if (harvest && d2 < bestNest && (IsPortable(info, in inst) || (gather != null && IsPortable(gather, gather.Id, info.GatherAmount))))
                {
                    bestNest = d2;
                    forNest = new ObjectSighting { Valid = true, PrefabId = inst.PrefabID, Cell = cell, Position = center };
                }
            }
        }

        thing.Distance   = thing.Valid ? math.sqrt(bestThing) : -1f;
        forNest.Distance = forNest.Valid ? math.sqrt(bestNest) : -1f;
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

    public static bool IsPortable(ObjectInfo info, int objectId, int amount)
        => info != null && amount > 0 && (IsFuel(info) || IsStone(info)
            || (SimulationRules.Frame.BuildingsEnabled && SimulationRules.Active.IsBuildingMaterial(objectId)
                && info.InventoryItemInfo != null && info.InventoryItemInfo.isPlaceable));

    public static bool IsPortable(ObjectInfo info, in ObjectInstInfo item)
        => IsFuel(info, in item) || IsMaterial(info, in item) || IsStone(info, in item);

    public static bool IsFuel(ObjectInfo info, in ObjectInstInfo item)
        => IsFuel(info) && item.Amount > 0 && item.Levels == 1 && item.SecondaryCount <= Footprint.Count(info);
}
