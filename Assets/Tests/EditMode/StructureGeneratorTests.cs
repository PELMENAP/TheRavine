using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Generator;

[Category("Core")]
public class StructureGeneratorTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<Object> _owned = new();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in _owned) Object.DestroyImmediate(o);
        _owned.Clear();
    }

    private TileRuleSO Tile(int weight = 10, ObjectInfo info = null)
    {
        var tile = ScriptableObject.CreateInstance<TileRuleSO>();
        tile.weight = weight;
        tile.objectInfo = info;
        tile.rules = new TileRule[0];
        _owned.Add(tile);
        return tile;
    }

    private static void Rule(TileRuleSO tile, Direction direction, params TileRuleSO[] allowed)
    {
        var rules = new List<TileRule>(tile.rules) { new TileRule { direction = direction, allowedNeighbors = allowed } };
        tile.rules = rules.ToArray();
    }

    private GenerationSettingsSO Preset(int width, int height, params TileRuleSO[] tiles)
    {
        var preset = ScriptableObject.CreateInstance<GenerationSettingsSO>();
        preset.gridSize = new Vector2Int(width, height);
        preset._availableTiles = new List<TileRuleSO>(tiles);
        preset.chunkChance = 1f;
        preset.maxHeightSpan = 100f;
        _owned.Add(preset);
        return preset;
    }

    private ObjectInfo Info(ushort id, bool buildGrid)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        typeof(ObjectInfo).GetField("buildGrid", Flags).SetValue(info, buildGrid);
        typeof(ObjectInfo).GetField("additionalOccupiedCells", Flags).SetValue(info, new Vector2Int[0]);
        _owned.Add(info);
        return info;
    }

    private static int[] Collapse(StructureTable table, uint seed, out int contradictions)
    {
        StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
        try
        {
            var rng = new FastRandom(seed);
            int cells = collapse.Run(table.Presets[0], table.Allow, table.Weights, table.Seeds, ref rng);
            var result = new int[cells];
            for (int i = 0; i < cells; i++) result[i] = collapse.Result[i];
            contradictions = collapse.Contradictions;
            return result;
        }
        finally
        {
            collapse.Dispose();
        }
    }

    private static bool Allows(StructureTable table, int a, int direction, int b) =>
        (table.Allow[(table.Presets[0].TileStart + a) * 4 + direction] & (1UL << b)) != 0;

    [Test]
    public void PairIsAllowedOnlyWhenBothSidesAllowIt()
    {
        TileRuleSO a = Tile(), b = Tile();
        Rule(a, Direction.Right, a);

        using StructureTable table = StructureTable.Bake(new[] { Preset(4, 4, a, b) }, Allocator.Temp);

        Assert.IsTrue(Allows(table, 0, (int)Direction.Right, 0));
        Assert.IsFalse(Allows(table, 0, (int)Direction.Right, 1));
        Assert.IsFalse(Allows(table, 1, (int)Direction.Left, 0), "b allows anything on its left, but a refuses b on its right");
        Assert.IsTrue(Allows(table, 1, (int)Direction.Left, 1));
        Assert.IsTrue(Allows(table, 0, (int)Direction.Up, 1), "a direction without a rule allows any tile");
    }

    [Test]
    public void AdjacentPlacedTilesAlwaysAllowEachOther()
    {
        TileRuleSO wall = Tile(30), gap = Tile(10), tower = Tile(5), rubble = Tile(20);
        Rule(wall, Direction.Up, wall, gap);
        Rule(wall, Direction.Right, wall, tower, rubble);
        Rule(tower, Direction.Right, wall);
        Rule(tower, Direction.Up, rubble);
        Rule(rubble, Direction.Left, rubble, gap);
        Rule(gap, Direction.Down, gap, wall, rubble);

        foreach (GenerationSettingsSO.CollapseOrder order in new[] { GenerationSettingsSO.CollapseOrder.Random, GenerationSettingsSO.CollapseOrder.LeastOptions })
        foreach (int budget in new[] { 0, 3, 200 })
        {
            GenerationSettingsSO preset = Preset(12, 9, wall, gap, tower, rubble);
            preset.collapseOrder = order;
            preset.maxPropagationIterations = budget;
            preset.maxStepIterations = 7;
            using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);

            for (uint seed = 1; seed <= 60; seed++)
            {
                int[] grid = Collapse(table, seed, out _);
                for (int y = 0; y < 9; y++)
                for (int x = 0; x < 12; x++)
                {
                    int a = grid[y * 12 + x];
                    Assert.AreNotEqual(StructureCollapse.Undecided, a);
                    if (a < 0) continue;
                    if (x + 1 < 12 && grid[y * 12 + x + 1] >= 0)
                        Assert.IsTrue(Allows(table, a, (int)Direction.Right, grid[y * 12 + x + 1]), $"seed {seed}, order {order}, budget {budget}");
                    if (y + 1 < 9 && grid[(y + 1) * 12 + x] >= 0)
                        Assert.IsTrue(Allows(table, a, (int)Direction.Up, grid[(y + 1) * 12 + x]), $"seed {seed}, order {order}, budget {budget}");
                }
            }
        }
    }

    [Test]
    public void InitialTileStandsAtTheCentre()
    {
        TileRuleSO a = Tile(100), b = Tile(1);
        GenerationSettingsSO preset = Preset(5, 3, a, b);
        preset.initialTile = b;
        using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);

        for (uint seed = 1; seed <= 10; seed++)
            Assert.AreEqual(1, Collapse(table, seed, out _)[1 * 5 + 2]);
    }

    [Test]
    public void ZeroWeightTileIsPlacedOnlyByTheInitialTile()
    {
        TileRuleSO seedOnly = Tile(0), common = Tile(10);
        GenerationSettingsSO preset = Preset(9, 9, common, seedOnly);
        preset.initialTile = seedOnly;
        using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);

        for (uint seed = 1; seed <= 40; seed++)
        {
            int[] grid = Collapse(table, seed, out _);
            int seeds = 0;
            for (int i = 0; i < grid.Length; i++) if (grid[i] == 1) seeds++;
            Assert.AreEqual(1, seeds, $"seed {seed}");
            Assert.AreEqual(1, grid[4 * 9 + 4], $"seed {seed}");
        }
    }

    [Test]
    public void GreedyFillDecidesWhetherOpenCellsGetTiles()
    {
        TileRuleSO a = Tile();
        GenerationSettingsSO preset = Preset(8, 8, a);
        preset.maxStepIterations = 1;

        preset.IsGreedyCollapse = false;
        using (StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp))
            Assert.AreEqual(2, CountPlaced(Collapse(table, 3, out _)), "the first cell and one step");

        preset.IsGreedyCollapse = true;
        using (StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp))
            Assert.AreEqual(64, CountPlaced(Collapse(table, 3, out _)));
    }

    [Test]
    public void CellWithoutOptionsStaysEmpty()
    {
        TileRuleSO lonely = Tile();
        foreach (Direction d in new[] { Direction.Up, Direction.Right, Direction.Down, Direction.Left })
            Rule(lonely, d);
        GenerationSettingsSO preset = Preset(3, 1, lonely);
        preset.initialTile = lonely;
        using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);

        int[] grid = Collapse(table, 1, out int contradictions);

        CollectionAssert.AreEqual(new[] { StructureCollapse.Empty, 0, StructureCollapse.Empty }, grid);
        Assert.AreEqual(2, contradictions);
    }

    [Test]
    public void StampStacksBuildGridBlocksOverTheWholeTerrainCell()
    {
        using var chunk = new ChunkData();
        ObjectInfo block = Info(5, true);
        int terrainIdx = (3 << MapGenerator.TerrainRowShift) | 4;
        var placement = new StructurePlacement { TerrainIdx = terrainIdx, Tile = 0, Stack = 3 };
        var tile = new StructureTile { ObjectId = 5, MinStack = 1, MaxStack = 3, Fill = true };

        int placed = StructureStamp.Apply(chunk, new int2(-2, 1), in placement, block, in tile, 1f);

        Assert.AreEqual(MapGenerator.BuildPerTerrain * 3, placed);
        for (int sub = 0; sub < MapGenerator.BuildPerTerrain; sub++)
        {
            int build = MapGenerator.BuildOfTerrain(terrainIdx, sub);
            Assert.IsTrue(chunk.HasLevelAt(build, 0));
            Assert.IsTrue(chunk.HasLevelAt(build, 2));
            Assert.IsFalse(chunk.HasLevelAt(build, 3));
        }
    }

    [Test]
    public void StampPutsANaturalObjectOnTheTerrainCell()
    {
        using var chunk = new ChunkData();
        ObjectInfo stone = Info(9, false);
        int terrainIdx = (10 << MapGenerator.TerrainRowShift) | 20;
        chunk.HeightRaw[terrainIdx] = 3.3f;
        var placement = new StructurePlacement { TerrainIdx = terrainIdx, Tile = 0, Stack = 4 };
        var tile = new StructureTile { ObjectId = 9, MinStack = 1, MaxStack = 4, Fill = true };

        Assert.AreEqual(1, StructureStamp.Apply(chunk, new int2(0, 0), in placement, stone, in tile, 1f));
        Assert.AreEqual(1, chunk.Objects.Length);
        Assert.AreEqual(3.3f, chunk.Objects[0].Position.y, 1e-5f, "natural objects keep the raw terrain height");
        Assert.AreEqual(3.3f, chunk.HeightRaw[terrainIdx], 1e-5f);
        for (int sub = 0; sub < MapGenerator.BuildPerTerrain; sub++)
            Assert.IsTrue(chunk.HasLevelAt(MapGenerator.BuildOfTerrain(terrainIdx, sub), 0));
    }

    [Test]
    public void SpawnJobPlacesTilesInsideTheChunkAndSkipsEmptyTiles()
    {
        ObjectInfo stone = Info(9, false);
        TileRuleSO rock = Tile(10, stone), air = Tile(10);
        GenerationSettingsSO preset = Preset(6, 6, rock, air);
        preset.maxPerChunk = 3;

        using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
        StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
        var heights = new NativeArray<float>(ChunkData.TerrainCells, Allocator.Temp);
        var climate = new NativeArray<half2>(ChunkData.TerrainCells, Allocator.Temp);
        var output = new NativeArray<StructurePlacement>(512, Allocator.Temp);
        var count = new NativeReference<int>(0, Allocator.Temp);
        for (int i = 0; i < climate.Length; i++)
        {
            heights[i] = 0.5f * MapGenerator.maxTerrainHeight;
            climate[i] = new half2(new float2(0.5f, 0.5f));
        }

        try
        {
            new StructureSpawnJob
            {
                presets = table.Presets, tiles = table.Tiles, allow = table.Allow, weights = table.Weights, seeds = table.Seeds,
                heightRaw = heights, climate = climate, chunkOrigin = new int2(3, -7), seed = 12345u, ravine = default,
                collapse = collapse, output = output, outputCount = count
            }.Execute();

            Assert.Greater(count.Value, 0);
            Assert.LessOrEqual(count.Value, 3 * 36);
            for (int i = 0; i < count.Value; i++)
            {
                Assert.AreEqual(0, output[i].Tile, "the empty tile places nothing");
                Assert.That(output[i].TerrainIdx, Is.InRange(0, ChunkData.TerrainCells - 1));
            }
        }
        finally
        {
            collapse.Dispose();
            heights.Dispose();
            climate.Dispose();
            output.Dispose();
            count.Dispose();
        }
    }

    [Test]
    public void AWholeBuildingKeepsOffOtherStructuresAndLevelsItsGround()
    {
        ObjectInfo stone = Info(9, false), post = Info(5, true);
        GenerationSettingsSO field = Preset(20, 20, Tile(10, stone));
        TileRuleSO pillar = Tile(0, post);
        pillar.fillCell = false;
        GenerationSettingsSO hub = Preset(5, 5, pillar, Tile(10));
        hub.initialTile = pillar;
        hub.standsWhole = true;
        hub.siteAttempts = 32;

        using StructureTable table = StructureTable.Bake(new[] { field, hub }, Allocator.Temp);
        StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
        var heights = new NativeArray<float>(ChunkData.TerrainCells, Allocator.Temp);
        var climate = new NativeArray<half2>(ChunkData.TerrainCells, Allocator.Temp);
        var output = new NativeArray<StructurePlacement>(1024, Allocator.Temp);
        var count = new NativeReference<int>(0, Allocator.Temp);
        for (int i = 0; i < climate.Length; i++)
        {
            heights[i] = 0.5f * MapGenerator.maxTerrainHeight + 0.02f * (i & MapGenerator.TerrainRowMask);
            climate[i] = new half2(new float2(0.5f, 0.5f));
        }

        try
        {
            int hubs = 0;
            for (uint seed = 1; seed <= 20; seed++)
            {
                new StructureSpawnJob
                {
                    presets = table.Presets, tiles = table.Tiles, allow = table.Allow, weights = table.Weights, seeds = table.Seeds,
                    heightRaw = heights, climate = climate, chunkOrigin = int2.zero, seed = seed * 7919u, ravine = default, levelHeight = 1f,
                    collapse = collapse, output = output, outputCount = count
                }.Execute();

                var taken = new HashSet<int>();
                var whole = new List<StructurePlacement>();
                for (int i = 0; i < count.Value; i++)
                {
                    if (output[i].Leveled) whole.Add(output[i]);
                    else taken.Add(output[i].TerrainIdx);
                }
                if (whole.Count == 0) continue;

                hubs++;
                Assert.AreEqual(25, whole.Count, "every cell of the grid, the empty ones too");
                using var chunk = new ChunkData();
                foreach (StructurePlacement cell in whole)
                {
                    Assert.AreEqual(whole[0].Floor, cell.Floor);
                    Assert.AreEqual(math.round(cell.Floor), cell.Floor, 1e-3f, "a whole level");
                    foreach (int other in taken)
                    {
                        int dx = (other & MapGenerator.TerrainRowMask) - (cell.TerrainIdx & MapGenerator.TerrainRowMask);
                        int dy = (other >> MapGenerator.TerrainRowShift) - (cell.TerrainIdx >> MapGenerator.TerrainRowShift);
                        Assert.IsTrue(math.abs(dx) > 1 || math.abs(dy) > 1, "a cell of the field inside or beside the building");
                    }
                    StructureStamp.Apply(chunk, int2.zero, in cell, table.TileInfos[cell.Tile], table.Tiles[cell.Tile], 1f);
                    Assert.AreEqual(cell.Floor, chunk.HeightRaw[cell.TerrainIdx], 1e-4f);
                }
                Assert.AreEqual(1, chunk.Objects.Length);
                Assert.AreEqual(whole[0].Floor, chunk.Objects[0].Position.y, 1e-3f);
            }
            Assert.Greater(hubs, 0, "no building in any seed");
        }
        finally
        {
            collapse.Dispose();
            heights.Dispose();
            climate.Dispose();
            output.Dispose();
            count.Dispose();
        }
    }

    private static int CountPlaced(int[] grid)
    {
        int n = 0;
        foreach (int t in grid) if (t >= 0) n++;
        return n;
    }
}
