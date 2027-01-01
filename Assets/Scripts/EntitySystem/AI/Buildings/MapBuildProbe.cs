using TheRavine.Extensions;
using TheRavine.Generator;
using UnityEngine;

// The ground under a build site, read from the loaded map; a tile that is not loaded reads as unbuildable.
public readonly struct MapBuildProbe : IBuildProbe
{
    private readonly MapGenerator _map;
    private readonly long _anchor;

    public MapBuildProbe(MapGenerator map, long anchor)
    {
        _map = map;
        _anchor = anchor;
    }

    public float HeightAt(int dx, int dy)
    {
        long pos = WorldEdits.BlueprintCellPos(_anchor, new Vector2Int(dx, dy));
        return _map != null && _map.TrySampleHeightBilinear(Position2Int.GetX(pos), Position2Int.GetY(pos), out float h)
            ? h : float.NaN;
    }

    public bool OccupiedAt(int dx, int dy)
        => _map == null || _map.ContainsObject(WorldEdits.BlueprintCellPos(_anchor, new Vector2Int(dx, dy)));
}
