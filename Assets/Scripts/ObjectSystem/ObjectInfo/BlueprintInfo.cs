using System;
using UnityEngine;
using TheRavine.ObjectControl;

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
public class BlueprintInfo : ScriptableObject, IBlueprintSource
{
    public const int CellCap = 512;
    public const int RadiusCap = 12;

    [SerializeField] private ushort id;
    [Range(1, CellCap)]
    [SerializeField] private int maxCells = 16;
    [Range(1, RadiusCap)]
    [SerializeField] private int maxRadius = 3;
    [SerializeField] private BlueprintCell[] cells = Array.Empty<BlueprintCell>();

#if UNITY_EDITOR
    internal void ConfigureForTests(ushort blueprintId, int limit, int radius, BlueprintCell[] plan)
    {
        id = blueprintId;
        maxCells = limit;
        maxRadius = radius;
        cells = plan;
    }
#endif

    public ushort Id => id;
    public int MaxCells => maxCells;
    public int MaxRadius => maxRadius;
    public int CellCount => cells != null ? cells.Length : 0;
    public int SupportSpan => 0;

    public ref readonly BlueprintCell CellAt(int i) => ref cells[i];

    public int Tally(int count, Span<int> ids, Span<int> counts) => BlueprintRules.Tally(this, count, ids, counts);

    public bool TryValidate(ObjectInfoRegistry registry, out BlueprintReject reason)
    {
        reason = BlueprintRules.Check(this, registry);
        return reason == BlueprintReject.None;
    }
}
