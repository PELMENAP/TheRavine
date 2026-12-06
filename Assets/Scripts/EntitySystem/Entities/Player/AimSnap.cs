using System.Runtime.CompilerServices;
using Unity.Mathematics;

using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntityControl
{
    public static class AimSnap
    {
        public const long NoCell = long.MinValue;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Resolve(float2 target, long previousCell, float hysteresis, bool terrainAligned = false)
        {
            float invScale = terrainAligned ? MapGenerator.InvTerrainScale : MapGenerator.InvBuildScale;
            int shift = terrainAligned ? MapGenerator.TerrainShift : MapGenerator.BuildShift;
            float2 grid = target * invScale;
            float margin = 0.5f + (terrainAligned ? hysteresis : hysteresis * MapGenerator.TerrainScale * MapGenerator.InvBuildScale);

            if (previousCell != NoCell)
            {
                Position2Int.Unpack(previousCell, out int px, out int pz);
                float2 prevCenter = new float2((px >> shift) + 0.5f, (pz >> shift) + 0.5f);
                float2 delta = math.abs(grid - prevCenter);
                if (delta.x < margin && delta.y < margin)
                    return previousCell;
            }

            int2 cell = (int2)math.floor(grid);
            return Position2Int.Pack(cell.x << shift, cell.y << shift);
        }

        public static bool TerrainAligned(ObjectInfo info) => info != null && !info.BuildGrid;
    }
}
