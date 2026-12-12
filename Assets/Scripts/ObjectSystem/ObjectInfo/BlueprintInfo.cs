using System;
using UnityEngine;
using TheRavine.ObjectControl;
using TheRavine.Generator;

public enum BlueprintReject : byte
{
    None,
    Empty,
    TooManyCells,
    OutOfRadius,
    Unordered,
    Duplicate,
    Overlap,
    UnknownObject,
    NotPlaceable,
    InvalidLevel,
    Unsupported,
}

[Serializable]
public struct BlueprintCell
{
    public Vector2Int Offset;
    public byte Level;
    public ushort ObjectId;
}

[CreateAssetMenu(fileName = "Blueprint", menuName = "Gameplay/Create New Blueprint")]
public class BlueprintInfo : ScriptableObject
{
    public const int CellCap = 64;
    public const int RadiusCap = 8;

    [SerializeField] private ushort id;
    [Range(1, CellCap)]
    [SerializeField] private int maxCells = 16;
    [Range(1, RadiusCap)]
    [SerializeField] private int maxRadius = 3;
    [SerializeField] private BlueprintCell[] cells = Array.Empty<BlueprintCell>();

    public ushort Id => id;
    public int MaxCells => maxCells;
    public int MaxRadius => maxRadius;
    public int CellCount => cells != null ? cells.Length : 0;

    public ref readonly BlueprintCell CellAt(int i) => ref cells[i];

    public int Tally(int count, Span<int> ids, Span<int> counts)
    {
        int limit = Mathf.Clamp(count, 0, CellCount);
        int kinds = 0;
        for (int i = 0; i < limit; i++)
        {
            int id = cells[i].ObjectId;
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

    public bool TryValidate(ObjectInfoRegistry registry, out BlueprintReject reason)
    {
        reason = Check(registry);
        return reason == BlueprintReject.None;
    }

    private BlueprintReject Check(ObjectInfoRegistry registry)
    {
        int count = CellCount;
        if (count == 0) return BlueprintReject.Empty;
        if (count > maxCells || count > CellCap) return BlueprintReject.TooManyCells;

        for (int i = 0; i < count; i++)
        {
            ref readonly BlueprintCell cell = ref cells[i];
            if (Mathf.Max(Mathf.Abs(cell.Offset.x), Mathf.Abs(cell.Offset.y)) > maxRadius) return BlueprintReject.OutOfRadius;
            if (i > 0 && cell.Level < cells[i - 1].Level) return BlueprintReject.Unordered;

            ObjectInfo info = registry != null ? registry.Get(cell.ObjectId) : null;
            if (info == null) return BlueprintReject.UnknownObject;
            if (info.InventoryItemInfo == null || !info.InventoryItemInfo.isPlaceable) return BlueprintReject.NotPlaceable;

            int levels = Mathf.Max(info.Levels, 1);
            if (cell.Level > ObjectInfo.MaxLevels - levels) return BlueprintReject.InvalidLevel;
        }

        for (int i = 0; i < count; i++)
            for (int j = 0; j < i; j++)
            {
                if (cells[i].Offset == cells[j].Offset && cells[i].Level == cells[j].Level) return BlueprintReject.Duplicate;
                if (Overlaps(registry, in cells[i], in cells[j])) return BlueprintReject.Overlap;
            }

        for (int i = 0; i < count; i++)
            if (cells[i].Level > 0 && !HasSupport(registry, i)) return BlueprintReject.Unsupported;

        return BlueprintReject.None;
    }

    private bool HasSupport(ObjectInfoRegistry registry, int index)
    {
        ref readonly BlueprintCell cell = ref cells[index];
        for (int j = 0; j < cells.Length; j++)
        {
            if (j == index || cells[j].Offset != cell.Offset || cells[j].Level >= cell.Level) continue;
            int levels = Mathf.Max(registry.Get(cells[j].ObjectId).Levels, 1);
            if (cells[j].Level + levels == cell.Level) return true;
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
