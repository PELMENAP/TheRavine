using System.Runtime.CompilerServices;
using Unity.Mathematics;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public partial class MapGenerator
    {
        public const float MaxWalkableSlope = 70f;

        public void BindWaterLevel(float level) => WaterLevel = level;

        public float WaterSurfaceY(float z) => waterOffset.y + Ravine.WaterBase(z);

        public bool RippleAreaDry(float x, float z, float size) =>
            endless != null && endless.Length > 1 && endless[1] is EndlessGenerators.EndlessLiquids water
            && water.WindowDry(x, z, size);

        // A whole chunk on either side also covers displaced vertices and coarse border interpolation.
        public bool TerrainAbove(float x, float z, float size, float crest)
        {
            int x0 = (int)math.floor((x - TerrainScale) * InvChunkSize);
            int z0 = (int)math.floor((z - TerrainScale) * InvChunkSize);
            int x1 = (int)math.floor((x + size + TerrainScale) * InvChunkSize);
            int z1 = (int)math.floor((z + size + TerrainScale) * InvChunkSize);
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                if (!mapData.TryGetValue(Position2Int.Pack(cx, cz), out ChunkData data) ||
                    !(data.TerrainRange().x > crest)) return false;
            }
            return true;
        }

        public bool TryGetWaterSurface(float x, float z, out float surface)
        {
            surface = WaterSurfaceY(z);
            return endless != null && Settings.endlessFlag[1]
                && TrySampleHeightBilinear(x, z, out float ground) && ground < surface;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float AboveWater(in RavineProfile ravine, float height, float z, float waterLevel)
            => height - ravine.WaterBase(z) - waterLevel;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float WaterModifier(float aboveWater, float inWaterMul)
            => aboveWater < 0f ? inWaterMul : 1f;

        public bool IsHeightIsLiveAble(long position) =>
            AboveWater(Ravine, GetRealPosition(position).y, Position2Int.GetY(position), WaterLevel) > 0f;

        public bool IsWaterHeight(long position) =>
            AboveWater(Ravine, GetRealPosition(position).y, Position2Int.GetY(position), WaterLevel) < 0f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float GetSpeedModifier(float x, float z, float2 moveDirection)
            => SpeedFromNormal(SampleNormal(x, z), moveDirection);

        public static float SpeedFromNormal(float3 normal, float2 moveDirection)
        {
            float slopeAngle = math.degrees(math.acos(math.clamp(normal.y, -1f, 1f)));
            float2 uphill    = math.normalizesafe(new float2(-normal.x, -normal.z));
            float uphillDot  = math.dot(math.normalize(moveDirection), uphill);

            if (uphillDot > 0f && slopeAngle > MaxWalkableSlope) return 0f;

            float modifier = 1f - slopeAngle / MaxWalkableSlope;
            if (uphillDot < 0f)
                modifier = math.lerp(modifier, 1f, -uphillDot * 0.25f);

            return math.saturate(modifier);
        }

        public float3 SampleNormal(float wx, float wz)
            => NormalFromHeights(
                SampleHeightBilinear(wx - TerrainScale, wz),
                SampleHeightBilinear(wx + TerrainScale, wz),
                SampleHeightBilinear(wx, wz - TerrainScale),
                SampleHeightBilinear(wx, wz + TerrainScale));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 NormalFromHeights(float hL, float hR, float hD, float hU)
            => math.normalize(new float3(hL - hR, TerrainScale * 2f, hD - hU));

        private struct ChunkObstacles : IObstacleLookup
        {
            public LongDictionary<ChunkData> Chunks;

            public bool TryGetObstacles(long chunkKey, out ObstacleChunk chunk)
            {
                if (Chunks.TryGetValue(chunkKey, out ChunkData data))
                {
                    chunk = data.ObstacleView();
                    return true;
                }
                chunk = default;
                return false;
            }
        }

        public bool ResolveObstacles(float2 origin, ref float2 position, float radius, float feetY, float headY, float stepUp, out float2 normal)
        {
            if (Collision == null)
            {
                normal = float2.zero;
                return false;
            }

            ObstacleSet set = Collision.Set;
            var lookup = new ChunkObstacles { Chunks = mapData };
            return ObstacleQuery.ResolveSwept(ref lookup, in set, origin, ref position, radius, feetY, headY, stepUp, out normal);
        }

        public bool SupportObstacles(float2 position, float radius, float feetY, float stepUp, out float top)
        {
            if (Collision == null)
            {
                top = 0f;
                return false;
            }

            ObstacleSet set = Collision.Set;
            var lookup = new ChunkObstacles { Chunks = mapData };
            return ObstacleQuery.Support(ref lookup, in set, position, radius, feetY, stepUp, out top);
        }

        public float SampleHeightBilinear(float wx, float wz)
        {
            TrySampleHeightBilinear(wx, wz, out float height);
            return height;
        }

        public bool TrySampleHeightBilinear(float wx, float wz, out float height)
        {
            float gx = wx * InvTerrainScale;
            float gz = wz * InvTerrainScale;
            float fx = math.floor(gx);
            float fz = math.floor(gz);
            int x0 = (int)fx;
            int z0 = (int)fz;

            if (!TryCellHeight(x0, z0, out float h00))
            {
                height = 0f;
                return false;
            }

            float h10 = TryCellHeight(x0 + 1, z0,     out float a) ? a : h00;
            float h01 = TryCellHeight(x0,     z0 + 1, out float b) ? b : h00;
            float h11 = TryCellHeight(x0 + 1, z0 + 1, out float c) ? c : h00;

            float tx = gx - fx;
            float tz = gz - fz;

            height = math.lerp(math.lerp(h00, h10, tx), math.lerp(h01, h11, tx), tz);
            return true;
        }

        public bool TrySampleTerrainSurface(float2 position, out float height, out float2 gradient)
        {
            float2 grid = position * InvTerrainScale;
            float2 cell = math.floor(grid);
            float2 fraction = grid - cell;
            int x = (int)cell.x;
            int z = (int)cell.y;
            bool upper = fraction.y >= fraction.x;

            if (!TryCellHeight(x, z, out float bottomLeft) ||
                !TryCellHeight(x + 1, z + 1, out float topRight) ||
                !TryCellHeight(upper ? x : x + 1, upper ? z + 1 : z, out float corner))
            {
                height = 0f;
                gradient = float2.zero;
                return false;
            }

            float2 rise = upper
                ? new float2(topRight - corner, corner - bottomLeft)
                : new float2(corner - bottomLeft, topRight - corner);
            height = bottomLeft + math.dot(fraction, rise);
            gradient = rise * InvTerrainScale;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryCellHeight(int cellX, int cellZ, out float height)
        {
            long key = CellToChunkTerrain(cellX, cellZ);
            if (key != sampleKey)
            {
                if (!mapData.TryGetValue(key, out ChunkData cd))
                {
                    height = 0f;
                    return false;
                }
                sampleKey = key;
                sampleChunk = cd;
            }

            height = sampleChunk.HeightRaw[CellToLocalIdxTerrain(cellX, cellZ)];
            return true;
        }

        public bool SetTerrainHeight(long worldPos, float height)
        {
            long chunk = WorldToChunk(worldPos);
            if (!mapData.TryGetValue(chunk, out ChunkData cd)) return false;
            return SetTerrainHeight(chunk, cd, WorldToLocalIdxTerrain(worldPos), height);
        }

        private bool SetTerrainHeight(long chunk, ChunkData cd, int idx, float height)
        {
            if (!cd.SetHeight(idx, height)) return false;

            InvalidateTerrainHorizon();
            MarkChunkDirty(chunk);
            if (endless != null)
            {
                for (int i = 0; i < endless.Length; i++)
                    endless[i]?.OnTerrainChanged(chunk);
            }
            return true;
        }

        // Conservative opaque-terrain sampler for horizon occlusion.
        // Uses minimum height across the rendered LOD cell footprint so coarse terrain never over-occludes.
        public struct ConservativeTerrainSampler : TheRavine.Base.IConservativeArcSampler
        {
            private readonly MapGenerator map;
            private long cachedKey;
            private ChunkData cachedChunk;

            public ConservativeTerrainSampler(MapGenerator map)
            {
                this.map = map;
                cachedKey = long.MinValue;
                cachedChunk = null;
            }

            public bool TrySampleOpaqueHeight(float worldX, float worldZ, out float minConservativeHeight)
            {
                minConservativeHeight = 0f;
                if (map == null) return false;

                int cx = (int)math.round(worldX * InvTerrainScale);
                int cz = (int)math.round(worldZ * InvTerrainScale);
                if (!TryReadCell(cx, cz, out _, out int lod)) return false;

                if (lod == 0)
                {
                    float minH = float.PositiveInfinity;
                    for (int z = cz - 1; z <= cz + 1; z++)
                    for (int x = cx - 1; x <= cx + 1; x++)
                    {
                        if (!TryReadCell(x, z, out float h, out int nLod)) return false;
                        if (nLod == 0)
                        {
                            minH = math.min(minH, h);
                        }
                        else
                        {
                            if (!TryReadCoarseCellMin(x, z, nLod, out float coarseMin)) return false;
                            minH = math.min(minH, coarseMin);
                        }
                    }

                    minConservativeHeight = minH;
                    return math.isfinite(minH);
                }

                return TryReadCoarseCellMin(cx, cz, lod, out minConservativeHeight);
            }

            public bool TrySampleOpaqueSpan(float x0, float z0, float x1, float z1, out float minConservativeHeight)
            {
                minConservativeHeight = 0f;
                if (map == null) return false;

                float dx = x1 - x0;
                float dz = z1 - z0;
                float len = math.sqrt(dx * dx + dz * dz);
                if (len <= 1e-4f) return TrySampleOpaqueHeight(x0, z0, out minConservativeHeight);

                float invLen = 1f / len;
                float ux = dx * invLen;
                float uz = dz * invLen;
                float t = 0f;
                float minH = float.PositiveInfinity;
                int maxIter = 128;

                while (maxIter-- > 0)
                {
                    float wx = x0 + ux * t;
                    float wz = z0 + uz * t;
                    int cx = (int)math.round(wx * InvTerrainScale);
                    int cz = (int)math.round(wz * InvTerrainScale);
                    if (!TryReadCell(cx, cz, out _, out int lod)) return false;

                    float h;
                    float stepWorld;
                    if (lod == 0)
                    {
                        if (!TrySampleOpaqueHeight(wx, wz, out h)) return false;
                        stepWorld = TerrainScale;
                    }
                    else
                    {
                        int stride = StrideForLod(lod);
                        if (stride <= 0 || !TryReadCoarseCellMin(cx, cz, lod, out h)) return false;
                        stepWorld = stride * TerrainScale;
                    }

                    minH = math.min(minH, h);
                    if (t >= len)
                    {
                        minConservativeHeight = minH;
                        return math.isfinite(minH);
                    }
                    t = math.min(len, t + stepWorld);
                }

                return false;
            }

            private int StrideForLod(int lod)
            {
                if (lod <= 0) return 1;
                int[] steps = map.Settings != null ? map.Settings.lodSteps : null;
                if (steps == null || lod - 1 >= steps.Length) return 0;
                int step = math.clamp(steps[lod - 1], 1, TerrainSide);
                return math.min(math.ceilpow2(step), TerrainSide);
            }

            private bool TryReadCoarseCellMin(int cellX, int cellZ, int lod, out float minH)
            {
                minH = float.PositiveInfinity;
                int stride = StrideForLod(lod);
                if (stride <= 0) return false;

                int mask = stride - 1;
                int x0 = cellX & ~mask;
                int z0 = cellZ & ~mask;
                int x1 = x0 + stride;
                int z1 = z0 + stride;

                if (!TryReadCell(x0, z0, out float h00, out _)) return false;
                if (!TryReadCell(x1, z0, out float h10, out _)) return false;
                if (!TryReadCell(x0, z1, out float h01, out _)) return false;
                if (!TryReadCell(x1, z1, out float h11, out _)) return false;
                if (!TryReadCell(cellX, cellZ, out float hc, out _)) return false;

                minH = math.min(math.min(math.min(h00, h10), math.min(h01, h11)), hc);
                return math.isfinite(minH);
            }

            private bool TryReadCell(int cellX, int cellZ, out float height, out int detailLevel)
            {
                long key = CellToChunkTerrain(cellX, cellZ);
                if (key != cachedKey)
                {
                    if (!map.mapData.TryGetValue(key, out ChunkData cd) || cd.DetailLevel == ChunkData.NotGenerated ||
                        !cd.HeightRaw.IsCreated)
                    {
                        height = 0f;
                        detailLevel = ChunkData.NotGenerated;
                        return false;
                    }
                    cachedKey = key;
                    cachedChunk = cd;
                }

                height = cachedChunk.HeightRaw[CellToLocalIdxTerrain(cellX, cellZ)];
                detailLevel = cachedChunk.DetailLevel;
                return true;
            }
        }
    }
}
