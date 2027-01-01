using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Unity.Collections.LowLevel.Unsafe;

namespace TheRavine.Generator
{
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct SpawnLayerJob : IJob
    {
        [ReadOnly] public NativeArray<ObjectSpawnConfig> configs;
        public int firstConfig;
        public int endConfig;
        [ReadOnly] public NativeArray<float> heightRaw;
        [ReadOnly] public NativeArray<half2> climate;
        [ReadOnly] public NativeArray<ObjectInstInfo> existing;
        [ReadOnly] public int2 chunkOrigin;
        public uint seed;
        public RavineProfile ravine;
        public AltitudeSoil altitudeSoil;
        [WriteOnly] public NativeArray<ObjectInstInfo> output;
        public NativeReference<int> outputCount;
        public NativeArray<byte> gridBuffer;

        private const int Size = MapGenerator.TerrainSide;
        private const float ChunkWorld = MapGenerator.chunkSize;
        private const float InvTerrainScale = 1f / MapGenerator.TerrainScale;
        private const float InvMaxHeight = 1f / MapGenerator.maxTerrainHeight;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private float SampleDensityMask(float2 localPos, int idx, float elevation, in ObjectSpawnConfig cfg)
        {
            float hFactor = RangeFactor((heightRaw[idx] - elevation) * InvMaxHeight, cfg.heightRange.x, cfg.heightRange.y);
            float2 c = (float2)climate[idx];
            float tFactor = RangeFactor(c.x, cfg.tempRange.x, cfg.tempRange.y);
            float mFactor = RangeFactor(c.y, cfg.moistRange.x, cfg.moistRange.y);

            float baseProb = hFactor * tFactor * mFactor * altitudeSoil.ShareAt(heightRaw[idx]);
            if (baseProb < 0.001f)
                return 0f;

            float2 noisePos = ((float2)chunkOrigin * ChunkWorld + localPos) * cfg.noiseScale;
            float n = noise.snoise(noisePos) * 0.5f + 0.5f;
            float nFactor = math.smoothstep(
                cfg.noiseThreshold - 0.1f,
                cfg.noiseThreshold + 0.1f,
                n
            );

            return math.lerp(baseProb, baseProb * nFactor, cfg.noiseWeight);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float RangeFactor(float v, float min, float max)
        {
            float falloff = math.max((max - min) * 0.2f, 1e-4f);
            return math.smoothstep(min, min + falloff, v) *
                (1f - math.smoothstep(max - falloff, max, v));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryPlace(float2 localPos, ref SpatialGrid grid, ref FastRandom rng, in ObjectSpawnConfig cfg, int configIndex, out ObjectInstInfo info)
        {
            info = default;
            if (localPos.x < 0f || localPos.y < 0f || localPos.x >= ChunkWorld || localPos.y >= ChunkWorld)
                return false;

            int2 cell = math.min((int2)(localPos * InvTerrainScale), Size - 1);
            if (!grid.Check(cell, cfg.radiusCells))
                return false;

            float cellZ = chunkOrigin.y * ChunkWorld + cell.y * (float)MapGenerator.TerrainScale;
            float t = ravine.Blend(cellZ);
            if (RavineProfile.IsWall(t))
                return false;

            int idx = (cell.y << MapGenerator.TerrainRowShift) | cell.x;
            float prob = SampleDensityMask(localPos, idx, ravine.Height * t, cfg);
            if (rng.GetFloat() > prob)
                return false;

            grid.Mark(cell, cfg.radiusCells);

            float2 worldPos2D = (float2)chunkOrigin * ChunkWorld + localPos;

            info = new ObjectInstInfo(
                new Vector3(worldPos2D.x, heightRaw[idx], worldPos2D.y),
                cfg.prefabID,
                1
            );
            info.PrimaryIdx = MapGenerator.BuildAnchorOf(idx);
            info.SpawnConfig = configIndex;
            return true;
        }

        private unsafe int RestoreGrid(ref SpatialGrid grid)
        {
            int placed = 0;
            for (int i = 0; i < existing.Length; i++)
            {
                ObjectInstInfo e = existing[i];
                if ((uint)e.PrimaryIdx >= (uint)MapGenerator.BuildCells) continue;

                int primary = MapGenerator.TerrainIdxOfBuild(e.PrimaryIdx);
                int2 cell = new(primary & MapGenerator.TerrainRowMask, primary >> MapGenerator.TerrainRowShift);
                if (e.SpawnConfig >= 0 && e.SpawnConfig < firstConfig)
                {
                    grid.Mark(cell, configs[e.SpawnConfig].radiusCells);
                    placed++;
                    continue;
                }

                grid.Mark(cell, 0);
                for (int s = 0; s < e.SecondaryCount; s++)
                {
                    int sec = e.SecondaryIdxs[s];
                    if ((uint)sec >= (uint)MapGenerator.BuildCells) continue;

                    int terrain = MapGenerator.TerrainIdxOfBuild(sec);
                    grid.Mark(new int2(terrain & MapGenerator.TerrainRowMask, terrain >> MapGenerator.TerrainRowShift), 0);
                }
            }
            return placed;
        }

        public void Execute()
        {
            SpatialGrid grid = new() { cells = gridBuffer };

            unsafe
            {
                UnsafeUtility.MemClear(gridBuffer.GetUnsafePtr(), gridBuffer.Length);
            }

            int placed = RestoreGrid(ref grid);
            int capacity = output.Length;
            int written = 0;

            for (int c = firstConfig; c < endConfig; c++)
            {
                ObjectSpawnConfig cfg = configs[c];
                if (cfg.layer != (byte)SpawnLayer.Vegetation) continue;

                FastRandom rng = new((uint)(seed ^ (c << 16) ^ ((int)SpawnLayer.Vegetation << 24)));

                float area = ChunkWorld * ChunkWorld;
                int targetCount = (int)(cfg.density * area / 10000f);
                if (targetCount <= 0) continue;

                if (cfg.useClusters)
                {
                    int rows = (int)math.ceil(math.sqrt(cfg.clusterCount));
                    float rowHeight = ChunkWorld / rows;

                    for (int gy = 0; gy < rows && placed < capacity; gy++)
                    {
                        int columns = (cfg.clusterCount + rows - 1 - gy) / rows;
                        float2 cellSize = new(ChunkWorld / columns, rowHeight);
                        for (int gx = 0; gx < columns && placed < capacity; gx++)
                        {
                            float2 basePos = new float2(gx + 0.5f, gy + 0.5f) * cellSize;
                            float2 jitter = 0.8f * cellSize * new float2(rng.GetFloat() - 0.5f, rng.GetFloat() - 0.5f);
                            float2 centerPos = basePos + jitter;

                            for (int k = 0; k < cfg.clusterSize && placed < capacity; k++)
                            {
                                float angle = rng.GetFloat() * math.PI * 2f;
                                float dist = math.sqrt(rng.GetFloat()) * cfg.clusterRadius;
                                float2 memberPos = centerPos + new float2(math.cos(angle), math.sin(angle)) * dist;

                                if (TryPlace(memberPos, ref grid, ref rng, cfg, c, out ObjectInstInfo inst))
                                {
                                    output[written++] = inst;
                                    placed++;
                                }
                            }
                        }
                    }
                }
                else
                {
                    int gridDiv = (int)math.max(1, math.sqrt(targetCount));
                    float cellSize = ChunkWorld / gridDiv;

                    for (int gy = 0; gy < gridDiv && placed < capacity; gy++)
                    {
                        for (int gx = 0; gx < gridDiv && placed < capacity; gx++)
                        {
                            float2 basePos = new float2(gx + 0.5f, gy + 0.5f) * cellSize;
                            float2 jitter = 0.8f * cellSize * new float2(rng.GetFloat() - 0.5f, rng.GetFloat() - 0.5f);

                            if (TryPlace(basePos + jitter, ref grid, ref rng, cfg, c, out ObjectInstInfo inst))
                            {
                                output[written++] = inst;
                                placed++;
                            }
                        }
                    }
                }
            }

            outputCount.Value = written;
        }
    }

    public struct SpatialGrid
    {
        private const int Size = MapGenerator.TerrainSide;

        public NativeArray<byte> cells;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Check(int2 c, int r)
        {
            int2 min = math.max(c - r, 0);
            int2 max = math.min(c + r, Size - 1);

            for (int y = min.y; y <= max.y; y++)
            {
                int rowOffset = y << MapGenerator.TerrainRowShift;
                for (int x = min.x; x <= max.x; x++)
                {
                    if (cells[rowOffset + x] != 0)
                        return false;
                }
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Mark(int2 c, int r)
        {
            int2 min = math.max(c - r, 0);
            int2 max = math.min(c + r, Size - 1);

            for (int y = min.y; y <= max.y; y++)
            {
                int rowOffset = y << MapGenerator.TerrainRowShift;
                for (int x = min.x; x <= max.x; x++)
                    cells[rowOffset + x] = 1;
            }
        }
    }
}
