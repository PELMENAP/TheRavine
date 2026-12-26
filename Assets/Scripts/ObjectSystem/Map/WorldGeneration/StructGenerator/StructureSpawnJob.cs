using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    public struct StructurePlacement
    {
        public int TerrainIdx;
        public int Tile;
        public byte Stack;
        public bool Leveled; // the ground of the cell is brought to Floor, also under an empty tile
        public float Floor;
    }

    // Chooses the sites of every preset in one chunk, collapses each and lists the tiles to place.
    // The chunk hash seeds it, so a chunk regenerated after eviction gets the same structures.
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct StructureSpawnJob : IJob
    {
        [ReadOnly] public NativeArray<StructurePreset> presets;
        [ReadOnly] public NativeArray<StructureTile> tiles;
        [ReadOnly] public NativeArray<ulong> allow;
        [ReadOnly] public NativeArray<float> weights;
        [ReadOnly] public NativeArray<StructureSeed> seeds;
        [ReadOnly] public NativeArray<float> heightRaw;
        [ReadOnly] public NativeArray<half2> climate;
        [ReadOnly] public NativeArray<ushort> biomeMap;
        [ReadOnly] public NativeArray<float> biomeRocks;
        public int2 chunkOrigin;
        public uint seed;
        public RavineProfile ravine;
        public float levelHeight;
        public StructureCollapse collapse;
        public NativeArray<StructurePlacement> output;
        public NativeReference<int> outputCount;

        private const int Side = MapGenerator.TerrainSide;
        private const float ChunkWorld = MapGenerator.chunkSize;
        private const float InvMaxHeight = 1f / MapGenerator.maxTerrainHeight;

        public void Execute()
        {
            int written = 0;
            for (int p = 0; p < presets.Length && written < output.Length; p++)
            {
                StructurePreset preset = presets[p];
                if (preset.Size.x > Side || preset.Size.y > Side) continue;

                var rng = new FastRandom(seed ^ ((uint)(p + 1) * 0x9E3779B9u) ^ 0x5BD1E995u);
                if (rng.GetFloat() >= preset.ChunkChance) continue;

                int sites = 0;
                for (int attempt = 0; attempt < preset.SiteAttempts && sites < preset.MaxPerChunk; attempt++)
                {
                    int2 origin = new(rng.Next(Side - preset.Size.x + 1), rng.Next(Side - preset.Size.y + 1));
                    if (!SiteFits(origin, preset, out float middle)) continue;
                    if (preset.StandsWhole && !SiteIsFree(origin, preset.Size, written)) continue;
                    if (rng.GetFloat() > MaskAt(origin + (preset.Size >> 1), preset)) continue;

                    // A site the biome refuses is spent, otherwise spare attempts would fill the count again.
                    if (preset.Rocky && rng.GetFloat() >= RocksAt(origin + (preset.Size >> 1)))
                    {
                        sites++;
                        continue;
                    }

                    float floor = LevelSpace.SnapY(middle, 0, levelHeight);
                    int cells = collapse.Run(preset, allow, weights, seeds, ref rng);
                    sites++;

                    for (int c = 0; c < cells && written < output.Length; c++)
                    {
                        int tile = collapse.Result[c];
                        if (tile < 0 || rng.GetFloat() >= preset.Integrity) continue;

                        int global = preset.TileStart + tile;
                        StructureTile data = tiles[global];
                        if (data.ObjectId < 0 && !preset.StandsWhole) continue;

                        int2 cell = origin + new int2(c % preset.Size.x, c / preset.Size.x);
                        output[written++] = new StructurePlacement
                        {
                            TerrainIdx = (cell.y << MapGenerator.TerrainRowShift) | cell.x,
                            Tile = global,
                            Stack = (byte)rng.Range(data.MinStack, data.MaxStack + 1),
                            Leveled = preset.StandsWhole,
                            Floor = floor
                        };
                    }
                }
            }

            outputCount.Value = written;
        }

        // Room for every cell in the output and no cell of an earlier structure inside the grid or beside it.
        private bool SiteIsFree(int2 origin, int2 size, int written)
        {
            if (written + size.x * size.y > output.Length) return false;
            for (int i = 0; i < written; i++)
            {
                int idx = output[i].TerrainIdx;
                int2 cell = new int2(idx & MapGenerator.TerrainRowMask, idx >> MapGenerator.TerrainRowShift) - origin;
                if (math.all(cell >= -1) && math.all(cell <= size)) return false;
            }
            return true;
        }

        private bool SiteFits(int2 origin, in StructurePreset preset, out float middle)
        {
            middle = 0f;
            float low = float.MaxValue, high = float.MinValue;
            for (int y = origin.y; y < origin.y + preset.Size.y; y++)
            {
                float z = chunkOrigin.y * ChunkWorld + y * (float)MapGenerator.TerrainScale;
                if (RavineProfile.IsWall(ravine.Blend(z))) return false;

                int row = y << MapGenerator.TerrainRowShift;
                for (int x = origin.x; x < origin.x + preset.Size.x; x++)
                {
                    float h = heightRaw[row | x];
                    low = math.min(low, h);
                    high = math.max(high, h);
                }
            }
            middle = 0.5f * (low + high);
            return high - low <= preset.MaxHeightSpan;
        }

        private float RocksAt(int2 cell)
        {
            if (biomeRocks.Length == 0) return 1f;
            return biomeRocks[math.clamp(biomeMap[(cell.y << MapGenerator.TerrainRowShift) | cell.x], 0, biomeRocks.Length - 1)];
        }

        private float MaskAt(int2 cell, in StructurePreset preset)
        {
            int idx = (cell.y << MapGenerator.TerrainRowShift) | cell.x;
            float z = chunkOrigin.y * ChunkWorld + cell.y * (float)MapGenerator.TerrainScale;
            float elevation = ravine.Height * ravine.Blend(z);

            float2 c = (float2)climate[idx];
            float prob = SpawnLayerJob.RangeFactor((heightRaw[idx] - elevation) * InvMaxHeight, preset.HeightRange.x, preset.HeightRange.y)
                       * SpawnLayerJob.RangeFactor(c.x, preset.TempRange.x, preset.TempRange.y)
                       * SpawnLayerJob.RangeFactor(c.y, preset.MoistRange.x, preset.MoistRange.y);
            if (prob < 0.001f || preset.NoiseWeight <= 0f) return prob;

            float2 world = (float2)chunkOrigin * ChunkWorld + (float2)cell * MapGenerator.TerrainScale;
            float n = noise.snoise(world * preset.NoiseScale) * 0.5f + 0.5f;
            float nFactor = math.smoothstep(preset.NoiseThreshold - 0.1f, preset.NoiseThreshold + 0.1f, n);
            return math.lerp(prob, prob * nFactor, preset.NoiseWeight);
        }
    }
}
