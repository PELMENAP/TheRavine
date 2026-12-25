using System;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    // Writes one placement of a generated structure into a chunk during generation, with the occupancy, level
    // and footprint rules of ChunkData. A natural object stands on the raw terrain like a spawned one;
    // a build-grid object is stacked and snapped to levels like a placed one, and fills the ground under it.
    public static class StructureStamp
    {
        public static int Apply(ChunkData chunk, int2 chunkOrigin, in StructurePlacement placement, ObjectInfo info,
            in StructureTile tile, float levelHeight)
        {
            if ((uint)placement.TerrainIdx >= (uint)ChunkData.TerrainCells) return 0;

            int terrainIdx = placement.TerrainIdx;
            if (placement.Leveled) chunk.HeightRaw[terrainIdx] = placement.Floor;
            if (info == null) return 0;

            int tx = terrainIdx & MapGenerator.TerrainRowMask;
            int tz = terrainIdx >> MapGenerator.TerrainRowShift;
            Span<int> secondary = stackalloc int[ObjectInstInfo.MaxSecondary];

            if (!info.BuildGrid)
            {
                int count = Footprint.ResolveLocalIdxs(info, chunkOrigin.x * MapGenerator.TerrainSide + tx,
                    chunkOrigin.y * MapGenerator.TerrainSide + tz, secondary);
                if (count < 0) return 0;

                int anchor = MapGenerator.BuildAnchorOf(terrainIdx);
                var inst = new ObjectInstInfo(WorldPosition(chunkOrigin, anchor, chunk.HeightRaw[terrainIdx]), info.Id, 1);
                return chunk.TryAddObject(anchor, in inst, secondary[..count], 1) ? 1 : 0;
            }

            int levels = math.max(info.Levels, 1);
            int subs = tile.Fill ? MapGenerator.BuildPerTerrain : 1;
            float ground = chunk.HeightRaw[terrainIdx];
            float floor = LevelSpace.SnapY(ground, 0, levelHeight);
            int placed = 0;
            bool grounded = false;

            for (int sub = 0; sub < subs; sub++)
            {
                int build = MapGenerator.BuildOfTerrain(terrainIdx, sub);
                int count = ResolveBuild(info, chunkOrigin, build, secondary);
                if (count < 0) continue;

                for (int k = 0; k < placement.Stack; k++)
                {
                    int baseLevel = k * levels;
                    if (baseLevel + levels > ObjectInfo.MaxLevels) break;

                    float y = LevelSpace.SnapY(ground, baseLevel, levelHeight);
                    var inst = new ObjectInstInfo(WorldPosition(chunkOrigin, build, y), info.Id, 1);
                    if (!chunk.TryAddObject(build, in inst, secondary[..count], levels, baseLevel)) break;

                    placed++;
                    grounded |= baseLevel == 0;
                }
            }

            if (grounded && LevelSpace.NeedsFill(floor, ground, levelHeight))
                chunk.HeightRaw[terrainIdx] = floor;
            return placed;
        }

        private static int ResolveBuild(ObjectInfo info, int2 chunkOrigin, int build, Span<int> idxs)
        {
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            Vector2Int origin = new(
                chunkOrigin.x * MapGenerator.chunkSize + MapGenerator.BuildCellX(build) * MapGenerator.BuildScale,
                chunkOrigin.y * MapGenerator.chunkSize + MapGenerator.BuildCellZ(build) * MapGenerator.BuildScale);

            int count = Footprint.Resolve(info, origin, cells);
            if (count > cells.Length) return -1;

            for (int i = 0; i < count; i++)
            {
                if (cells[i].x >> MapGenerator.ChunkShift != chunkOrigin.x || cells[i].y >> MapGenerator.ChunkShift != chunkOrigin.y) return -1;
                idxs[i] = MapGenerator.BuildIdx(cells[i].x >> MapGenerator.BuildShift, cells[i].y >> MapGenerator.BuildShift);
            }
            return count;
        }

        private static Vector3 WorldPosition(int2 chunkOrigin, int build, float y) => new(
            chunkOrigin.x * MapGenerator.chunkSize + MapGenerator.BuildCellX(build) * MapGenerator.BuildScale,
            y,
            chunkOrigin.y * MapGenerator.chunkSize + MapGenerator.BuildCellZ(build) * MapGenerator.BuildScale);
    }
}
