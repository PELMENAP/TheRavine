using System;
using System.Collections.Generic;
using System.IO;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Extensions;

namespace TheRavine.Generator.EndlessGenerators
{
    // Coarse memory of the land the viewer has been near. The backdrop draws it as it is, with rivers, crags and every change; the rest comes from FarLand.
    public sealed class ExploredRelief : IDisposable
    {
        public const int Samples = 2;
        public const float TexelSize = MapGenerator.chunkSize / (float)Samples;
        private const int ChunksX = 320;
        private const int Columns = ChunksX * Samples;
        private const int Levels = 2;
        private const int RecordsPerTick = 2;
        private const float PlateauMargin = 2000f;
        private const int UploadIntervalFrames = 30;

        private const int Magic = 0x4C505845;
        private const int Version = 1;
        private const int CellBytes = 8 + Samples * Samples * (4 + 3);
        private const int MaxCells = 1 << 20;

        private static readonly int ReliefId = Shader.PropertyToID("_ExploredRelief");
        private static readonly int GroundId = Shader.PropertyToID("_ExploredGround");
        private static readonly int AreaId = Shader.PropertyToID("_ExploredArea");

        // Per sample: relief over Surface with lakes filled; temperature, moisture and share of water in bytes.
        private struct Cell
        {
            public float4 Relief;
            public uint4 Ground;
        }

        private readonly Dictionary<long, Cell> cells = new(1024);
        private readonly MapGenerator generator;
        private readonly int chunksZ;
        private readonly int firstZ;
        private readonly int radius;
        private readonly Texture2D relief;
        private readonly Texture2D ground;
        private NativeArray<Cell> measured;

        private int centerX, centerZ;
        private bool hasCenter;
        private int scanRow;
        private int lastUpload;
        private bool pixelsDirty;
        private bool unsaved;
        private long revision;

        public ExploredRelief(MapGenerator generator)
        {
            this.generator = generator;
            radius = generator.LodRingCount * MapGenerator.WindowSide + MapGenerator.chunkScale;

            float depth = generator.Ravine.HalfWidth + math.rcp(generator.Ravine.InvRun) + PlateauMargin;
            int half = (int)math.ceil(depth * MapGenerator.InvChunkSize);
            firstZ = -half;
            chunksZ = half * 2;

            measured = new NativeArray<Cell>(1, Allocator.Persistent);
            relief = Create("ExploredRelief", TextureFormat.RGHalf);
            ground = Create("ExploredGround", TextureFormat.RGBA32);

            float spanZ = chunksZ * MapGenerator.chunkSize;
            Shader.SetGlobalTexture(ReliefId, relief);
            Shader.SetGlobalTexture(GroundId, ground);
            Shader.SetGlobalVector(AreaId, new Vector4(1f / (ChunksX * MapGenerator.chunkSize), 1f / spanZ, 0.5f, 0f));
        }

        private Texture2D Create(string name, TextureFormat format) => new(Columns, chunksZ * Samples, format, Levels, true)
        {
            name = name,
            filterMode = FilterMode.Trilinear,
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Clamp
        };

        private void Clear()
        {
            for (int level = 0; level < Levels; level++)
            {
                NativeArray<half2> r = relief.GetPixelData<half2>(level);
                for (int i = 0; i < r.Length; i++) r[i] = default;
                NativeArray<Color32> g = ground.GetPixelData<Color32>(level);
                for (int i = 0; i < g.Length; i++) g[i] = default;
            }
            pixelsDirty = true;
        }

        public void MoveTo(long center)
        {
            int x = Position2Int.GetX(center);
            centerZ = Position2Int.GetY(center);
            int shift = hasCenter ? x - centerX : ChunksX;
            centerX = x;
            hasCenter = true;
            if (math.abs(shift) >= ChunksX)
            {
                LoadAll();
                return;
            }

            // The texture is a ring along x: only the columns that came into the window change.
            for (int i = 0; i < math.abs(shift); i++)
                LoadColumn(shift > 0 ? x + ChunksX / 2 - 1 - i : x - ChunksX / 2 + i);
        }

        private void LoadAll()
        {
            Clear();
            foreach (var kv in cells)
            {
                int x = Position2Int.GetX(kv.Key);
                int row = Position2Int.GetY(kv.Key) - firstZ;
                if (x < centerX - ChunksX / 2 || x >= centerX + ChunksX / 2 || row < 0 || row >= chunksZ) continue;
                Cell cell = kv.Value;
                WritePixels(x, row, in cell);
            }
        }

        private void LoadColumn(int x)
        {
            for (int row = 0; row < chunksZ; row++)
            {
                cells.TryGetValue(Position2Int.Pack(x, firstZ + row), out Cell cell);
                WritePixels(x, row, in cell);
            }
        }

        public void Tick(int frame)
        {
            if (!hasCenter) return;

            int side = radius * 2 + 1;
            int z = centerZ - radius + scanRow;
            scanRow = (scanRow + 1) % side;
            int left = RecordsPerTick;
            for (int dx = -radius; dx <= radius && left > 0; dx++)
            {
                long key = Position2Int.Pack(centerX + dx, z);
                if (cells.ContainsKey(key) || !generator.TryGetChunk(key, out ChunkData chunk)) continue;
                Record(key, chunk);
                left--;
            }

            if (!pixelsDirty || frame - lastUpload < UploadIntervalFrames) return;
            lastUpload = frame;
            pixelsDirty = false;
            relief.Apply(false, false);
            ground.Apply(false, false);
        }

        private void Record(long key, ChunkData chunk)
        {
            int x = Position2Int.GetX(key);
            int z = Position2Int.GetY(key);
            new MeasureJob
            {
                Heights = chunk.HeightRaw,
                Climate = chunk.Climate,
                Ravine = generator.Ravine,
                Origin = new float2(x, z) * MapGenerator.chunkSize,
                WaterY = generator.waterOffset.y,
                Result = measured
            }.Run();

            Cell cell = measured[0];
            cells[key] = cell;
            unsaved = true;
            revision++;
            int row = z - firstZ;
            if (row >= 0 && row < chunksZ) WritePixels(x, row, in cell);
        }

        private void WritePixels(int x, int row, in Cell cell)
        {
            int column = x % ChunksX;
            if (column < 0) column += ChunksX;
            int px = column * Samples;
            int py = row * Samples;

            // Values are weighted by the mark of what is known, so filtering never mixes in the unknown.
            NativeArray<half2> heights = relief.GetPixelData<half2>(0);
            NativeArray<Color32> grounds = ground.GetPixelData<Color32>(0);
            for (int i = 0; i < Samples * Samples; i++)
            {
                int at = (py + i / Samples) * Columns + px + i % Samples;
                uint packed = cell.Ground[i];
                byte known = (byte)(packed >> 24);
                heights[at] = new half2(new float2(cell.Relief[i], known > 0 ? 1f : 0f));
                grounds[at] = new Color32((byte)packed, (byte)(packed >> 8), (byte)(packed >> 16), known);
            }

            for (int level = 1; level < Levels; level++)
            {
                px >>= 1;
                py >>= 1;
                int width = Columns >> level;
                int fineWidth = width * 2;
                int fine = py * 2 * fineWidth + px * 2;

                NativeArray<half2> coarseHeights = relief.GetPixelData<half2>(level);
                float2 h = (float2)heights[fine] + heights[fine + 1] + heights[fine + fineWidth] + heights[fine + fineWidth + 1];
                coarseHeights[py * width + px] = new half2(h * 0.25f);
                heights = coarseHeights;

                NativeArray<Color32> coarseGrounds = ground.GetPixelData<Color32>(level);
                coarseGrounds[py * width + px] = Average(grounds[fine], grounds[fine + 1], grounds[fine + fineWidth], grounds[fine + fineWidth + 1]);
                grounds = coarseGrounds;
            }
            pixelsDirty = true;
        }

        private static Color32 Average(Color32 a, Color32 b, Color32 c, Color32 d) => new(
            (byte)((a.r + b.r + c.r + d.r + 2) >> 2), (byte)((a.g + b.g + c.g + d.g + 2) >> 2),
            (byte)((a.b + b.b + c.b + d.b + 2) >> 2), (byte)((a.a + b.a + c.a + d.a + 2) >> 2));

        public static string PathFor(string worldId) => Path.Combine(WorldRegistry.GetWorldDirectory(worldId), "explored.bin");

        internal void Stage(string directory, int seed, TheRavine.Base.WorldRegistry registry)
        {
            if (!unsaved) return;
            long captured = revision;
            Save(Path.Combine(directory, "explored.bin"), seed, true);
            registry.AfterCheckpoint(() => { if (captured == revision) unsaved = false; });
        }

        public void Save(string path, int seed, bool staging = false)
        {
            if (!unsaved) return;

            using var stream = new MemoryStream(16 + cells.Count * CellBytes);
            using var writer = new BinaryWriter(stream);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(ChunkStore.TerrainFormat);
            writer.Write(seed);
            foreach (var kv in cells)
            {
                writer.Write(kv.Key);
                for (int i = 0; i < Samples * Samples; i++)
                {
                    writer.Write(kv.Value.Relief[i]);
                    uint packed = kv.Value.Ground[i];
                    writer.Write((byte)packed);
                    writer.Write((byte)(packed >> 8));
                    writer.Write((byte)(packed >> 16));
                }
            }

            try
            {
                writer.Flush();
                AtomicFile.WriteAllBytes(path, stream.GetBuffer(), (int)stream.Length);
                if (!staging) unsaved = false;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (staging) throw;
                RavineLog.Warning($"[ExploredRelief] Save failed: {e.Message}");
            }
        }

        // A file of another terrain is dropped: the land is seen anew.
        public void Load(string path, int seed)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 16L + (long)MaxCells * CellBytes) return;

                using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
                if (info.Length < 16 || reader.ReadInt32() != Magic || reader.ReadInt32() != Version ||
                    reader.ReadInt32() != ChunkStore.TerrainFormat || reader.ReadInt32() != seed) return;

                long count = (info.Length - 16) / CellBytes;
                for (long n = 0; n < count; n++)
                {
                    long key = reader.ReadInt64();
                    var cell = new Cell();
                    for (int i = 0; i < Samples * Samples; i++)
                    {
                        cell.Relief[i] = reader.ReadSingle();
                        cell.Ground[i] = reader.ReadByte() | (uint)reader.ReadByte() << 8 | (uint)reader.ReadByte() << 16 | 0xFF000000u;
                    }
                    if (math.all(math.isfinite(cell.Relief) & (math.abs(cell.Relief) < 1e4f))) cells[key] = cell;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                RavineLog.Warning($"[ExploredRelief] Load failed: {e.Message}");
            }
        }

        public void Dispose()
        {
            if (measured.IsCreated) measured.Dispose();
            if (relief != null) UnityEngine.Object.Destroy(relief);
            if (ground != null) UnityEngine.Object.Destroy(ground);
        }

        [BurstCompile(FloatPrecision.Low, FloatMode.Fast, DisableSafetyChecks = true)]
        private struct MeasureJob : IJob
        {
            [ReadOnly] public NativeArray<float> Heights;
            [ReadOnly] public NativeArray<half2> Climate;
            public RavineProfile Ravine;
            public float2 Origin;
            public float WaterY;
            [WriteOnly] public NativeArray<Cell> Result;

            public void Execute()
            {
                const int side = MapGenerator.TerrainSide / Samples;
                var cell = new Cell();
                for (int i = 0; i < Samples * Samples; i++)
                {
                    int2 first = new int2(i % Samples, i / Samples) * side;
                    float relief = 0f;
                    float wet = 0f;
                    float2 climate = 0f;
                    for (int z = first.y; z < first.y + side; z++)
                    {
                        float worldZ = Origin.y + z * MapGenerator.TerrainScale;
                        float water = WaterY + Ravine.WaterBase(worldZ);
                        for (int x = first.x; x < first.x + side; x++)
                        {
                            int idx = (z << MapGenerator.TerrainRowShift) | x;
                            float height = Heights[idx];
                            relief += math.max(height, water) - Ravine.Surface(Origin.x + x * MapGenerator.TerrainScale, worldZ);
                            wet += math.select(0f, 1f, height < water);
                            climate += (float2)Climate[idx];
                        }
                    }

                    const float share = 1f / (side * side);
                    uint3 bytes = (uint3)math.round(math.saturate(new float3(climate, wet) * share) * 255f);
                    cell.Relief[i] = relief * share;
                    cell.Ground[i] = bytes.x | bytes.y << 8 | bytes.z << 16 | 0xFF000000u;
                }
                Result[0] = cell;
            }
        }
    }
}
