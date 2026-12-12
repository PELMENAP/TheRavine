using System;
using UnityEngine;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public static class Footprint
    {
        public const int NaturalCellCount = MapGenerator.BuildSub * MapGenerator.BuildSub;

        public static int Resolve(ObjectInfo info, Vector2Int origin, Span<Vector2Int> cells)
        {
            if (info == null) return 0;
            ReadOnlySpan<Vector2Int> offsets = info.AdditionalOccupiedCells;
            return Resolve(offsets, info.BuildGrid, origin, cells);
        }

        public static int Resolve(ReadOnlySpan<Vector2Int> offsets, bool buildGrid, Vector2Int origin, Span<Vector2Int> cells) =>
            buildGrid ? ResolveBuild(offsets, origin, cells) : ResolveNatural(offsets, origin, cells);

        public static int ResolveLocalIdxs(ObjectInfo info, int terrainCellX, int terrainCellZ, Span<int> idxs)
        {
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            Vector2Int origin = new(terrainCellX << MapGenerator.TerrainShift, terrainCellZ << MapGenerator.TerrainShift);
            int count = Resolve(info, origin, cells);
            if (count > cells.Length || count > idxs.Length) return -1;

            int chunkX = origin.x >> MapGenerator.ChunkShift;
            int chunkZ = origin.y >> MapGenerator.ChunkShift;
            for (int i = 0; i < count; i++)
            {
                if (cells[i].x >> MapGenerator.ChunkShift != chunkX || cells[i].y >> MapGenerator.ChunkShift != chunkZ) return -1;
                idxs[i] = MapGenerator.BuildIdx(cells[i].x >> MapGenerator.BuildShift, cells[i].y >> MapGenerator.BuildShift);
            }

            return count;
        }

        public static int Count(ObjectInfo info)
        {
            if (info == null) return 0;
            int extra = info.AdditionalOccupiedCells != null ? info.AdditionalOccupiedCells.Length : 0;
            return info.BuildGrid ? extra : (extra + 1) * NaturalCellCount - 1;
        }

        public static Vector2Int Anchor(ObjectInfo info, Vector2Int pos) =>
            info != null && info.BuildGrid ? pos : TerrainAnchor(pos);

        public static long Anchor(ObjectInfo info, long worldPos) =>
            info != null && info.BuildGrid ? worldPos : TerrainAnchor(worldPos);

        public static Vector2Int TerrainAnchor(Vector2Int pos) =>
            new(pos.x >> MapGenerator.TerrainShift << MapGenerator.TerrainShift, pos.y >> MapGenerator.TerrainShift << MapGenerator.TerrainShift);

        public static long TerrainAnchor(long worldPos) =>
            Position2Int.Pack(
                Position2Int.GetX(worldPos) >> MapGenerator.TerrainShift << MapGenerator.TerrainShift,
                Position2Int.GetY(worldPos) >> MapGenerator.TerrainShift << MapGenerator.TerrainShift);

        public static int ResolveBuild(ReadOnlySpan<Vector2Int> offsets, Vector2Int origin, Span<Vector2Int> cells)
        {
            int count = offsets.Length;
            if (count > cells.Length) return count;

            for (int i = 0; i < count; i++)
                cells[i] = origin + offsets[i] * MapGenerator.BuildScale;

            return count;
        }

        public static int ResolveNatural(ReadOnlySpan<Vector2Int> offsets, Vector2Int origin, Span<Vector2Int> cells)
        {
            int count = (offsets.Length + 1) * NaturalCellCount - 1;
            if (count > cells.Length) return count;

            Vector2Int anchor = TerrainAnchor(origin);
            int n = 0;
            for (int t = 0; t <= offsets.Length; t++)
            {
                Vector2Int cell = t == 0 ? anchor : anchor + offsets[t - 1] * MapGenerator.TerrainScale;
                for (int z = 0; z < MapGenerator.BuildSub; z++)
                for (int x = 0; x < MapGenerator.BuildSub; x++)
                {
                    if (t == 0 && x == 0 && z == 0) continue;
                    cells[n++] = cell + new Vector2Int(x, z) * MapGenerator.BuildScale;
                }
            }

            return count;
        }
    }
}
