using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    public struct StructurePreset
    {
        public int TileStart;
        public int TileCount;
        public int2 Size;
        public byte Order;
        public bool GreedyFill;
        public int PropagationBudget;
        public int StepBudget;
        public float ChunkChance;
        public int MaxPerChunk;
        public int SiteAttempts;
        public float2 HeightRange;
        public float2 TempRange;
        public float2 MoistRange;
        public float NoiseScale;
        public float NoiseThreshold;
        public float NoiseWeight;
        public float MaxHeightSpan;
        public float Integrity;
        public int SeedStart;
        public int SeedCount;
        public bool StandsWhole;
        public bool Rocky; // holds natural stone, so the biome decides how many of its sites stand
        public AnomalyKind AnomalyKind;
        public float AnomalyStrength;
        public float AnomalyRadius;
        public float AnomalySecondary;
    }

    public struct StructureTile
    {
        public int ObjectId;
        public byte MinStack;
        public byte MaxStack;
        public bool Fill;
    }

    public struct StructureSeed
    {
        public int2 Offset;
        public int Tile;
    }

    // Presets baked for jobs. Tiles of all presets are one array; Allow holds, per tile and direction,
    // the mask of the preset's local tile indices that may stand next to it.
    public sealed class StructureTable : IDisposable
    {
        public const int MaxTiles = 64;
        public const int MaxSide = 64;
        public const int MaxCells = MaxSide * MaxSide;

        public NativeArray<StructurePreset> Presets;
        public NativeArray<StructureTile> Tiles;
        public NativeArray<ulong> Allow;
        public NativeArray<float> Weights;
        public NativeArray<StructureSeed> Seeds;
        public ObjectInfo[] TileInfos = Array.Empty<ObjectInfo>();

        public int Count => Presets.IsCreated ? Presets.Length : 0;

        public static int Opposite(int direction) => (direction + 2) & 3;

        public static StructureTable Bake(GenerationSettingsSO[] sources, Allocator allocator)
        {
            var presets = new List<StructurePreset>();
            var tiles = new List<TileRuleSO>();
            var seeds = new List<StructureSeed>();

            if (sources != null)
            {
                for (int i = 0; i < sources.Length; i++)
                {
                    GenerationSettingsSO source = sources[i];
                    if (source == null) continue;

                    int start = tiles.Count;
                    int count = CollectTiles(source, tiles);
                    if (count == 0) continue;

                    int2 size = math.clamp(new int2(source.gridSize.x, source.gridSize.y), 1, MaxSide);
                    if (size.x != source.gridSize.x || size.y != source.gridSize.y)
                        RavineLog.Warning($"[StructureTable] {source.name}: grid {source.gridSize} is clamped to {MaxSide} per side");

                    int seedStart = seeds.Count;
                    CollectSeeds(source, tiles, start, count, seeds);

                    DensityMaskAuthoring m = source.mask;
                    presets.Add(new StructurePreset
                    {
                        TileStart = start,
                        TileCount = count,
                        Size = size,
                        Order = (byte)source.collapseOrder,
                        GreedyFill = source.IsGreedyCollapse,
                        PropagationBudget = math.max(0, source.maxPropagationIterations),
                        StepBudget = math.max(1, source.maxStepIterations),
                        ChunkChance = math.saturate(source.chunkChance),
                        MaxPerChunk = math.max(1, source.maxPerChunk),
                        SiteAttempts = math.max(1, source.siteAttempts),
                        HeightRange = new float2(m.heightMin, m.heightMax),
                        TempRange = new float2(m.tempMin, m.tempMax),
                        MoistRange = new float2(m.moistMin, m.moistMax),
                        NoiseScale = m.noiseScale,
                        NoiseThreshold = m.noiseThreshold,
                        NoiseWeight = m.noiseWeight,
                        MaxHeightSpan = math.max(0f, source.maxHeightSpan),
                        Integrity = math.saturate(source.integrity),
                        StandsWhole = source.standsWhole,
                        SeedStart = seedStart,
                        SeedCount = seeds.Count - seedStart,
                        Rocky = HoldsStone(tiles, start, count),
                        AnomalyKind = source.anomalyKind,
                        AnomalyStrength = math.max(0f, source.anomalyStrength),
                        AnomalyRadius = math.max(0f, source.anomalyRadius),
                        AnomalySecondary = math.max(0f, source.anomalySecondary)
                    });
                }
            }

            var table = new StructureTable
            {
                Presets = new NativeArray<StructurePreset>(presets.Count, allocator),
                Tiles = new NativeArray<StructureTile>(tiles.Count, allocator),
                Allow = new NativeArray<ulong>(tiles.Count * 4, allocator),
                Weights = new NativeArray<float>(tiles.Count, allocator),
                Seeds = new NativeArray<StructureSeed>(seeds.Count, allocator),
                TileInfos = new ObjectInfo[tiles.Count]
            };

            for (int i = 0; i < seeds.Count; i++) table.Seeds[i] = seeds[i];

            for (int p = 0; p < presets.Count; p++)
            {
                StructurePreset preset = presets[p];
                table.Presets[p] = preset;
                for (int a = 0; a < preset.TileCount; a++)
                {
                    TileRuleSO tile = tiles[preset.TileStart + a];
                    int global = preset.TileStart + a;
                    int minStack = math.clamp(tile.minStack, 1, ObjectInfo.MaxLevels);
                    table.TileInfos[global] = tile.objectInfo;
                    table.Weights[global] = math.max(tile.weight, 0);
                    table.Tiles[global] = new StructureTile
                    {
                        ObjectId = tile.objectInfo != null ? tile.objectInfo.Id : -1,
                        MinStack = (byte)minStack,
                        MaxStack = (byte)math.clamp(tile.maxStack, minStack, ObjectInfo.MaxLevels),
                        Fill = tile.fillCell
                    };

                    for (int d = 0; d < 4; d++)
                    {
                        ulong mask = 0UL;
                        for (int b = 0; b < preset.TileCount; b++)
                        {
                            TileRuleSO other = tiles[preset.TileStart + b];
                            if (Lists(tile, (Direction)d, other) && Lists(other, (Direction)Opposite(d), tile))
                                mask |= 1UL << b;
                        }
                        table.Allow[global * 4 + d] = mask;
                    }
                }
            }

            return table;
        }

        private static int CollectTiles(GenerationSettingsSO source, List<TileRuleSO> tiles)
        {
            if (source._availableTiles == null) return 0;

            int start = tiles.Count;
            for (int i = 0; i < source._availableTiles.Count; i++)
            {
                TileRuleSO tile = source._availableTiles[i];
                if (tile == null || IndexOf(tiles, start, tiles.Count - start, tile) >= 0) continue;
                if (tiles.Count - start == MaxTiles)
                {
                    RavineLog.Warning($"[StructureTable] {source.name}: tiles beyond {MaxTiles} are ignored");
                    break;
                }
                tiles.Add(tile);
            }
            return tiles.Count - start;
        }

        private static bool HoldsStone(List<TileRuleSO> tiles, int start, int count)
        {
            for (int i = start; i < start + count; i++)
                if (tiles[i].objectInfo != null && tiles[i].objectInfo.StoneSize > 0f) return true;
            return false;
        }

        private static void CollectSeeds(GenerationSettingsSO source, List<TileRuleSO> tiles, int start, int count, List<StructureSeed> seeds)
        {
            if (source.initialPattern != null && source.initialPattern.initialPatterns != null)
            {
                foreach (TilePattern pattern in source.initialPattern.initialPatterns)
                {
                    int local = IndexOf(tiles, start, count, pattern.tile);
                    if (local >= 0)
                        seeds.Add(new StructureSeed { Offset = new int2(pattern.startOffset.x, pattern.startOffset.y), Tile = local });
                }
                return;
            }

            int initial = IndexOf(tiles, start, count, source.initialTile);
            if (initial >= 0) seeds.Add(new StructureSeed { Offset = int2.zero, Tile = initial });
        }

        private static bool Lists(TileRuleSO tile, Direction direction, TileRuleSO other)
        {
            if (tile.rules == null) return true;
            for (int i = 0; i < tile.rules.Length; i++)
            {
                TileRule rule = tile.rules[i];
                if (rule == null || rule.direction != direction) continue;
                return rule.allowedNeighbors != null && Array.IndexOf(rule.allowedNeighbors, other) >= 0;
            }
            return true;
        }

        private static int IndexOf(List<TileRuleSO> tiles, int start, int count, TileRuleSO tile)
        {
            if (tile == null) return -1;
            for (int i = 0; i < count; i++)
                if (tiles[start + i] == tile) return i;
            return -1;
        }

        public void Dispose()
        {
            if (Presets.IsCreated) Presets.Dispose();
            if (Tiles.IsCreated) Tiles.Dispose();
            if (Allow.IsCreated) Allow.Dispose();
            if (Weights.IsCreated) Weights.Dispose();
            if (Seeds.IsCreated) Seeds.Dispose();
        }
    }
}
