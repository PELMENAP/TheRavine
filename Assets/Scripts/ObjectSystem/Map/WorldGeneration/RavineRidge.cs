using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    // Heights of the mountain range between the valley and the plateau, baked once per world by uplift and river incision.
    // The field repeats along x with Period; chunks, the backdrop and the water read the same grid.
    public sealed unsafe class RavineRidge : IDisposable
    {
        public const int Columns = 1280;
        public const float CellSize = 32f;
        public const float Period = Columns * CellSize;

        private static readonly int RidgeId = Shader.PropertyToID("_RavineRidge");
        private static readonly int RidgeSizeId = Shader.PropertyToID("_RavineRidgeSize");

        private NativeArray<float> heights;
        private NativeArray<float2> rowRange;
        private Texture2D texture;

        public int Rows { get; }
        public float Top { get; }
        public float* Heights => (float*)heights.GetUnsafeReadOnlyPtr();
        public float2* RowRange => (float2*)rowRange.GetUnsafeReadOnlyPtr();

        public RavineRidge(ChunkGenerationSettings settings, int seed)
        {
            Rows = RowsOf(settings.ravineRangeRun);
            heights = new NativeArray<float>(Columns * Rows, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            rowRange = new NativeArray<float2>(Rows, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);

            new RidgeBakeJob
            {
                Run = (Rows - 1) * CellSize,
                Plateau = settings.ravineWallHeight,
                CrestGap = math.clamp(settings.ravineCrestGap, 500f, 0.5f * (Rows - 1) * CellSize),
                CrestHeight = settings.ravineCrestHeight,
                Incision = settings.ravineIncision,
                Talus = settings.ravineTalus,
                Headwall = math.max(settings.ravineHeadwall, 1f),
                HeadwallSlope = math.max(settings.ravineHeadwallSlope, 1f),
                Seed = (uint)seed,
                Rows = Rows,
                Heights = heights,
                RowRange = rowRange
            }.Run();

            float top = 0f;
            for (int i = 0; i < Rows; i++) top = math.max(top, rowRange[i].y);
            Top = top;
        }

        // The run is a whole number of cells, so the last row lies exactly on the edge of the plateau.
        public static int RowsOf(float run) => math.max((int)math.round(run / CellSize), 16) + 1;

        public void Publish()
        {
            if (texture == null)
            {
                texture = new Texture2D(Columns, Rows, TextureFormat.R16, false, true)
                {
                    name = "RavineRidge",
                    filterMode = FilterMode.Bilinear,
                    wrapModeU = TextureWrapMode.Repeat,
                    wrapModeV = TextureWrapMode.Clamp
                };
                NativeArray<ushort> pixels = texture.GetPixelData<ushort>(0);
                float scale = ushort.MaxValue / math.max(Top, 1f);
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = (ushort)math.clamp(math.round(heights[i] * scale), 0f, ushort.MaxValue);
                texture.Apply(false, true);
            }

            Shader.SetGlobalTexture(RidgeId, texture);
            Shader.SetGlobalVector(RidgeSizeId, new Vector4(1f / Columns, 1f / Rows, 1f / CellSize, math.max(Top, 1f)));
        }

        public void Dispose()
        {
            if (heights.IsCreated) heights.Dispose();
            if (rowRange.IsCreated) rowRange.Dispose();
            if (texture != null) UnityEngine.Object.Destroy(texture);
            texture = null;
        }
    }

    // Strict floats: every machine of a session bakes the same range from the same seed.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Strict, DisableSafetyChecks = true)]
    public struct RidgeBakeJob : IJob
    {
        public float Run;
        public float Plateau;
        public float CrestGap;
        public float CrestHeight;
        public float Incision;
        public float Talus;
        public float Headwall;
        public float HeadwallSlope;
        public uint Seed;
        public int Rows;
        [WriteOnly] public NativeArray<float> Heights;
        [WriteOnly] public NativeArray<float2> RowRange;

        private const int CoarseSteps = 60;
        private const int FineSteps = 14;
        // Without the scatter of the flow the eight directions of the grid show as straight gullies.
        private const float FlowScatter = 0.5f;
        private const float Uplift = 0.02f;
        // The rock face runs this far before the crest line, all along the range, and closes the way up to the plateau.
        private const float HeadwallInset = 750f;
        private const float HeadwallWander = 500f;
        // The crest is drawn along the edge of the plateau and keeps this share of its bends.
        private const float CrestBend = 0.3f;
        private const int CrestSmoothing = 12;

        private float crestZ;

        public void Execute()
        {
            crestZ = Run - CrestGap;

            const float coarseCell = RavineRidge.CellSize * 2f;
            const int coarseWidth = RavineRidge.Columns / 2;
            int coarseDepth = (int)(2f * crestZ / coarseCell) + 1;
            var coarse = new NativeArray<float>(coarseWidth * coarseDepth, Allocator.Temp);
            for (int z = 1; z < coarseDepth - 1; z++)
            for (int x = 0; x < coarseWidth; x++)
            {
                float rise = 1f - math.abs(z * coarseCell - crestZ) / crestZ;
                coarse[z * coarseWidth + x] = 800f * rise + 150f * rise * Fbm(x * coarseCell, z * coarseCell, 700f, 3, 5u);
            }
            Erode(coarse, coarseWidth, coarseDepth, coarseCell, CoarseSteps);

            const int width = RavineRidge.Columns;
            int depth = (coarseDepth - 1) * 2 + 1;
            var fine = new NativeArray<float>(width * depth, Allocator.Temp);
            for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++)
            {
                int row = (z >> 1) * coarseWidth;
                int nextRow = ((z >> 1) + (z & 1)) * coarseWidth;
                int column = x >> 1;
                int nextColumn = (column + (x & 1)) % coarseWidth;
                float h = 0.25f * (coarse[row + column] + coarse[row + nextColumn] + coarse[nextRow + column] + coarse[nextRow + nextColumn]);
                if (z > 0 && z < depth - 1) h += 12f * (Hash(x, z, 77u) - 0.5f);
                fine[z * width + x] = h;
            }
            Erode(fine, width, depth, RavineRidge.CellSize, FineSteps);

            var crestRow = new NativeArray<float>(width, Allocator.Temp);
            float crest = 0f;
            float meanRow = 0f;
            for (int x = 0; x < width; x++)
            {
                float top = 0f;
                for (int z = 0; z < depth; z++)
                {
                    if (fine[z * width + x] <= top) continue;
                    top = fine[z * width + x];
                    crestRow[x] = z;
                }
                crest += top;
                meanRow += crestRow[x];
            }
            meanRow /= width;
            float scale = math.max(CrestHeight - Headwall, 0f) * width / math.max(crest, 1f);

            var ownLine = new NativeArray<float>(width, Allocator.Temp);
            var line = new NativeArray<float>(width, Allocator.Temp);
            for (int x = 0; x < width; x++)
            {
                float sum = 0f;
                float weight = 0f;
                for (int k = -CrestSmoothing; k <= CrestSmoothing; k++)
                {
                    float w = CrestSmoothing + 1 - math.abs(k);
                    sum += w * crestRow[(x + k + width) % width];
                    weight += w;
                }
                ownLine[x] = math.max(sum / weight, 1f) * RavineRidge.CellSize;
                line[x] = math.max(crestZ + CrestBend * (ownLine[x] - meanRow * RavineRidge.CellSize), 1f);
            }

            for (int z = 0; z < Rows; z++)
            {
                float2 range = new(float.MaxValue, float.MinValue);
                for (int x = 0; x < width; x++)
                {
                    // Each column is stretched so that its crest falls on the line.
                    float source = z * ownLine[x] / line[x];
                    int from = (int)source;
                    float raw = from + 1 < depth
                        ? math.lerp(fine[from * width + x], fine[(from + 1) * width + x], source - from) * scale
                        : 0f;
                    float h = Shape(x * RavineRidge.CellSize, z * RavineRidge.CellSize, raw, line[x]);
                    if (z < 2) h = 0f;
                    if (z >= Rows - 2) h = Plateau;
                    Heights[z * width + x] = h;
                    range = new float2(math.min(range.x, h), math.max(range.y, h));
                }
                RowRange[z] = range;
            }
        }

        private float Shape(float x, float z, float h, float crestLine)
        {
            float edge = 1f - math.abs(Fbm(x, z, 420f, 3, 71u)) * 2.2f;
            h += 130f * (edge - 0.6f) * math.smoothstep(300f, 3500f, h);

            float foot = z + 500f * Fbm(x, 0f, 1500f, 3, 83u) * math.smoothstep(0f, 600f, z);
            h *= 0.1f + 0.9f * math.smoothstep(0f, 2600f, foot);

            // Whatever the relief, every line across the range climbs this step.
            float face = crestLine - HeadwallInset + HeadwallWander * Fbm(x, 0f, 1800f, 4, 61u);
            h += Headwall * math.saturate((z - face) * HeadwallSlope / Headwall + 0.5f);

            // Behind the crest the ground goes over into the plateau.
            return math.max(math.lerp(h, Plateau, math.smoothstep(crestLine + 60f, Run - 2f * RavineRidge.CellSize, z)), 0f);
        }

        // Implicit stream power: the land rises, every cell is cut toward its receiver by the water of the cells above it.
        private void Erode(NativeArray<float> h, int width, int depth, float cell, int steps)
        {
            int cells = width * depth;
            var uplift = new NativeArray<float>(cells, Allocator.Temp);
            var incision = new NativeArray<float>(cells, Allocator.Temp);
            var talus = new NativeArray<float>(cells, Allocator.Temp);
            var area = new NativeArray<float>(cells, Allocator.Temp);
            var length = new NativeArray<float>(cells, Allocator.Temp);
            var receiver = new NativeArray<int>(cells, Allocator.Temp);
            var donor = new NativeArray<int>(cells, Allocator.Temp);
            var nextDonor = new NativeArray<int>(cells, Allocator.Temp);
            var order = new NativeArray<int>(cells, Allocator.Temp);

            for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++)
            {
                float wx = x * cell;
                float wz = z * cell;
                int i = z * width + x;
                float away = math.abs(wz + 900f * Fbm(wx, wz, 5200f, 3, 41u) - crestZ) / crestZ;
                uplift[i] = Uplift * CrestHeight * (0.1f + 0.9f * (1f - math.smoothstep(0.12f, 0.92f, away)))
                    * (1f + 0.3f * Fbm(wx, 0f, 6500f, 3, 29u)) * (1f + 0.45f * Fbm(wx, wz, 2200f, 4, 3u));
                incision[i] = Incision * (1f + 0.7f * Fbm(wx, wz, 1500f, 4, 17u));
                talus[i] = Talus * (1f + 0.45f * Fbm(wx, wz, 800f, 3, 53u));
            }

            for (int step = 0; step < steps; step++)
            {
                for (int i = 0; i < cells; i++)
                {
                    donor[i] = -1;
                    area[i] = cell * cell;
                    receiver[i] = i;
                }

                for (int z = 1; z < depth - 1; z++)
                for (int x = 0; x < width; x++)
                {
                    int i = z * width + x;
                    float best = 0f;
                    for (int k = 0; k < 8; k++)
                    {
                        int j = Neighbour(x, z, k, width);
                        float run = k < 4 ? cell : cell * math.SQRT2;
                        float slope = (h[i] - h[j]) / run;
                        if (slope <= best) continue;
                        slope *= 1f - FlowScatter * Hash(i, k, (uint)step + 91u);
                        if (slope <= best) continue;
                        best = slope;
                        receiver[i] = j;
                        length[i] = run;
                    }
                }

                int count = 0;
                for (int i = cells - 1; i >= 0; i--)
                {
                    if (receiver[i] == i) continue;
                    nextDonor[i] = donor[receiver[i]];
                    donor[receiver[i]] = i;
                }
                for (int i = 0; i < cells; i++)
                    if (receiver[i] == i) order[count++] = i;
                for (int q = 0; q < count; q++)
                for (int j = donor[order[q]]; j >= 0; j = nextDonor[j])
                    order[count++] = j;

                for (int q = count - 1; q >= 0; q--)
                {
                    int i = order[q];
                    if (receiver[i] != i) area[receiver[i]] += area[i];
                }

                for (int q = 0; q < count; q++)
                {
                    int i = order[q];
                    int z = i / width;
                    if (z == 0 || z == depth - 1) continue;

                    if (receiver[i] == i)
                    {
                        float low = float.MaxValue;
                        for (int k = 0; k < 8; k++) low = math.min(low, h[Neighbour(i % width, z, k, width)]);
                        h[i] = low + 0.5f;
                        continue;
                    }

                    float below = h[receiver[i]];
                    float cut = incision[i] * math.sqrt(area[i]) / length[i];
                    h[i] = math.min((h[i] + uplift[i] + cut * below) / (1f + cut), below + talus[i] * length[i]);
                }
            }
        }

        private static int Neighbour(int x, int z, int k, int width)
        {
            int dx = k switch { 0 => 1, 1 => -1, 4 => 1, 5 => 1, 6 => -1, 7 => -1, _ => 0 };
            int dz = k switch { 2 => 1, 3 => -1, 4 => 1, 5 => -1, 6 => 1, 7 => -1, _ => 0 };
            return (z + dz) * width + (x + dx + width) % width;
        }

        private float Hash(int x, int z, uint salt)
        {
            uint h = (uint)x * 0x8da6b343u ^ (uint)z * 0xd8163841u ^ salt * 0xcb1ab31fu ^ Seed * 0x9e3779b9u;
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            h ^= h >> 15;
            h *= 0x27d4eb2du;
            h ^= h >> 13;
            return (h >> 8) * (1f / 16777216f);
        }

        // Value noise in -1..1 that repeats along x with the range.
        private float Fbm(float x, float z, float wave, int octaves, uint salt)
        {
            float sum = 0f;
            float weight = 0f;
            float amplitude = 1f;
            for (int o = 0; o < octaves; o++)
            {
                int period = (int)math.round(RavineRidge.Period / wave);
                float scale = period / RavineRidge.Period;
                sum += amplitude * (ValueNoise(x * scale, z * scale, period, salt + (uint)o) * 2f - 1f);
                weight += amplitude;
                amplitude *= 0.5f;
                wave *= 0.5f;
            }
            return sum / weight;
        }

        private float ValueNoise(float u, float v, int period, uint salt)
        {
            int x = (int)math.floor(u);
            int z = (int)math.floor(v);
            float fx = u - x;
            float fz = v - z;
            fx = fx * fx * (3f - 2f * fx);
            fz = fz * fz * (3f - 2f * fz);
            int x0 = x % period;
            int x1 = (x0 + 1) % period;
            return math.lerp(math.lerp(Hash(x0, z, salt), Hash(x1, z, salt), fx),
                math.lerp(Hash(x0, z + 1, salt), Hash(x1, z + 1, salt), fx), fz);
        }
    }
}
