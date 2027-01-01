using System;
using UnityEngine;
using TheRavine.ObjectControl;
using TheRavine.Generator;

// A plan the world can place: an authored BlueprintInfo or a BuildPlan made at run time. One validation, tally and placement path serves both.
public interface IBlueprintSource
{
    int CellCount { get; }
    int MaxCells { get; }
    int MaxRadius { get; }
    // How far a cell above the ground may sit from a cell that stands on a column of its own; 0 demands a cell right below it.
    int SupportSpan { get; }
    ref readonly BlueprintCell CellAt(int i);
}

public static class BlueprintRules
{
    public static int Tally(IBlueprintSource source, int count, Span<int> ids, Span<int> counts)
    {
        int limit = Mathf.Clamp(count, 0, source.CellCount);
        int kinds = 0;
        for (int i = 0; i < limit; i++)
        {
            int id = source.CellAt(i).ObjectId;
            int slot = ids[..kinds].IndexOf(id);
            if (slot < 0)
            {
                if (kinds >= ids.Length || kinds >= counts.Length) break;
                slot = kinds++;
                ids[slot] = id;
                counts[slot] = 0;
            }
            counts[slot]++;
        }
        return kinds;
    }

    public static BlueprintReject Check(IBlueprintSource source, ObjectInfoRegistry registry)
    {
        int count = source.CellCount;
        if (count == 0) return BlueprintReject.Empty;
        if (count > source.MaxCells || count > BlueprintInfo.CellCap) return BlueprintReject.TooManyCells;

        int maxRadius = source.MaxRadius;
        for (int i = 0; i < count; i++)
        {
            ref readonly BlueprintCell cell = ref source.CellAt(i);
            if (Mathf.Max(Mathf.Abs(cell.Offset.x), Mathf.Abs(cell.Offset.y)) > maxRadius) return BlueprintReject.OutOfRadius;
            if (i > 0 && cell.Level < source.CellAt(i - 1).Level) return BlueprintReject.Unordered;

            ObjectInfo info = registry != null ? registry.Get(cell.ObjectId) : null;
            if (info == null) return BlueprintReject.UnknownObject;
            if (info.InventoryItemInfo == null || !info.InventoryItemInfo.isPlaceable) return BlueprintReject.NotPlaceable;

            int levels = Mathf.Max(info.Levels, 1);
            if (cell.Level > ObjectInfo.MaxLevels - levels) return BlueprintReject.InvalidLevel;
        }

        for (int i = 0; i < count; i++)
            for (int j = 0; j < i; j++)
            {
                if (source.CellAt(i).Offset == source.CellAt(j).Offset && source.CellAt(i).Level == source.CellAt(j).Level) return BlueprintReject.Duplicate;
                if (Overlaps(registry, in source.CellAt(i), in source.CellAt(j))) return BlueprintReject.Overlap;
            }

        for (int i = 0; i < count; i++)
            if (source.CellAt(i).Level > 0 && !HasSupport(source, registry, i)) return BlueprintReject.Unsupported;

        return BlueprintReject.None;
    }

    private static bool ColumnSupport(IBlueprintSource source, ObjectInfoRegistry registry, int index)
    {
        ref readonly BlueprintCell cell = ref source.CellAt(index);
        int count = source.CellCount;
        for (int j = 0; j < count; j++)
        {
            ref readonly BlueprintCell below = ref source.CellAt(j);
            if (j == index || below.Offset != cell.Offset || below.Level >= cell.Level) continue;
            int levels = Mathf.Max(registry.Get(below.ObjectId).Levels, 1);
            if (below.Level + levels == cell.Level) return true;
        }
        return false;
    }

    private static bool HasSupport(IBlueprintSource source, ObjectInfoRegistry registry, int index)
    {
        if (ColumnSupport(source, registry, index)) return true;
        int span = source.SupportSpan;
        if (span <= 0) return false;

        ref readonly BlueprintCell cell = ref source.CellAt(index);
        int count = source.CellCount;
        for (int j = 0; j < count; j++)
        {
            if (j == index) continue;
            ref readonly BlueprintCell other = ref source.CellAt(j);
            if (other.Level != cell.Level) continue;
            if (Mathf.Max(Mathf.Abs(other.Offset.x - cell.Offset.x), Mathf.Abs(other.Offset.y - cell.Offset.y)) > span) continue;
            if (ColumnSupport(source, registry, j)) return true;
        }
        return false;
    }

    private static bool Overlaps(ObjectInfoRegistry registry, in BlueprintCell a, in BlueprintCell b)
    {
        ObjectInfo infoA = registry.Get(a.ObjectId);
        ObjectInfo infoB = registry.Get(b.ObjectId);
        int topA = a.Level + Mathf.Max(infoA.Levels, 1);
        int topB = b.Level + Mathf.Max(infoB.Levels, 1);
        if (a.Level >= topB || b.Level >= topA) return false;

        Span<Vector2Int> cellsA = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
        Span<Vector2Int> cellsB = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
        Vector2Int originA = Footprint.Anchor(infoA, a.Offset * MapGenerator.BuildScale);
        Vector2Int originB = Footprint.Anchor(infoB, b.Offset * MapGenerator.BuildScale);
        int countA = Footprint.Resolve(infoA, originA, cellsA);
        int countB = Footprint.Resolve(infoB, originB, cellsB);
        if (countA > cellsA.Length || countB > cellsB.Length) return true;

        for (int i = -1; i < countA; i++)
        {
            Vector2Int cellA = i < 0 ? originA : cellsA[i];
            if (cellA == originB) return true;
            for (int j = 0; j < countB; j++)
                if (cellA == cellsB[j]) return true;
        }
        return false;
    }
}

// A plan made at run time. The cell array is taken once at construction; development, copying and clearing allocate nothing.
public sealed class BuildPlan : IBlueprintSource
{
    private readonly BlueprintCell[] cells = new BlueprintCell[BlueprintInfo.CellCap];

    public int CellCount { get; private set; }
    public int MaxCells { get; set; } = BlueprintInfo.CellCap;
    public int MaxRadius { get; set; } = BlueprintInfo.RadiusCap;
    public int SupportSpan { get; set; }

    // The shape the cells were developed from: half extents of the footprint, wall levels, ring tiles and planned level-0 walls.
    public int HalfX, HalfY, Height, Ring, Walls, FootprintTiles, Interior;
    public float StorageShare;

    public ref readonly BlueprintCell CellAt(int i) => ref cells[i];

    public void Clear()
    {
        CellCount = 0;
        HalfX = HalfY = Height = Ring = Walls = FootprintTiles = Interior = 0;
        StorageShare = 0f;
    }

    public bool TryAdd(int x, int y, int level, int objectId)
    {
        if (CellCount >= cells.Length) return false;
        cells[CellCount++] = new BlueprintCell { Offset = new Vector2Int(x, y), Level = (byte)level, ObjectId = (ushort)objectId };
        return true;
    }

    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)CellCount) return;
        for (int i = index + 1; i < CellCount; i++) cells[i - 1] = cells[i];
        CellCount--;
    }

    public void Truncate(int count)
    {
        if (count < CellCount) CellCount = Mathf.Max(count, 0);
    }

    public void CopyFrom(IBlueprintSource source)
    {
        int count = Mathf.Min(source.CellCount, cells.Length);
        for (int i = 0; i < count; i++) cells[i] = source.CellAt(i);
        CellCount = count;
        MaxCells = source.MaxCells;
        MaxRadius = source.MaxRadius;
        SupportSpan = source.SupportSpan;
    }

    public void CopyFrom(BuildPlan other)
    {
        CopyFrom((IBlueprintSource)other);
        HalfX = other.HalfX;
        HalfY = other.HalfY;
        Height = other.Height;
        Ring = other.Ring;
        Walls = other.Walls;
        FootprintTiles = other.FootprintTiles;
        Interior = other.Interior;
        StorageShare = other.StorageShare;
    }
}
