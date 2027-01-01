using System;
using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Collections;
using UnityEngine;

[Category("Core")]
public class BuildGridSystemsTests
{
    private const int Seed = 7;
    private static readonly long Key = Position2Int.Pack(0, 0);

    private string _worldId;
    private GameObject _go;
    private MapGenerator _map;
    private ObjectInfoRegistry _catalog;
    private ObjectInfo _meat;
    private SimulationRules _rules;
    private SimulationRules _oldRules;
    private ChunkData _chunk;
    private ChunkStore _store;
    private LongDictionary<ChunkData> _chunks;
    private ChunkFoodIndex _index;

    [SetUp]
    public void SetUp()
    {
        _worldId = "build_grid_systems_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, Seed);
        _go = new GameObject("build grid systems test");
        _map = _go.AddComponent<MapGenerator>();
        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = ScriptableObject.CreateInstance<ObjectInfo>();
        _meat.EditorAssignId(1);
        _meat.ConfigureFoodForTests(FoodKind.Meat);
        _catalog.objectInfos.Add(_meat);
        _catalog.Rebuild();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        _oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        SimulationRules.Bind(_rules);
        _chunk = new ChunkData();
        _chunks = _map.TestChunks;
        _chunks[Key] = _chunk;
        _index = new ChunkFoodIndex(_map, _catalog);
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(Key, out _);
        _chunk.Dispose();
        UnityEngine.Object.DestroyImmediate(_go);
        UnityEngine.Object.DestroyImmediate(_catalog);
        UnityEngine.Object.DestroyImmediate(_meat);
        SimulationRules.Bind(_oldRules);
        UnityEngine.Object.DestroyImmediate(_rules);
        ChunkData.SetFoodTable(null);
        string directory = WorldRegistry.GetWorldDirectory(_worldId);
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private static ObjectInstInfo Meat() => new ObjectInstInfo(new Vector3(21f, 0f, 1f), 1, 1);

    [Test]
    public void DroppedItemsFillTheNearestStackBeforeUsingAnEmptyCell()
    {
        var info = BlueprintFixtures.MakeObject(9);
        try
        {
            info.InventoryItemInfo.ConfigureForTests("thread", 4, true);
            _catalog.objectInfos.Add(info);
            _catalog.Rebuild();
            int centre = 10 * MapGenerator.TerrainSide + 10;
            int edge = centre - MapGenerator.TerrainSide - 1;
            _chunk.HeightRaw[centre] = SimulationRules.Frame.WaterLevel + 10f;
            Assert.IsTrue(_chunk.TryAddObject(MapGenerator.BuildAnchorOf(edge), new ObjectInstInfo(Vector3.zero, 9, 3)));
            var pos = new Unity.Mathematics.float2(10 * MapGenerator.TerrainScale);
            Assert.IsTrue(_index.TryLeaveObject(pos, 9, 3));
            Assert.IsTrue(_chunk.TryGetTerrainCellObject(edge, out var stack));
            Assert.AreEqual(4, stack.Amount);
            Assert.IsTrue(_chunk.TryGetTerrainCellObject(centre, out var dropped));
            Assert.AreEqual(2, dropped.Amount);
        }
        finally { BlueprintFixtures.Destroy(info); }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void AFoodObjectOnAnyBuildCellOfATerrainCellMakesItAFoodCell(int sub)
    {
        const int terrainCell = 10;
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.BuildOfTerrain(terrainCell, sub), Meat()));
        _chunk.Ecology = new ChunkEcology { Fertility = 0.5f };
        _chunk.Ecology.Corpses.Add(new ChunkCorpse { Cell = terrainCell, Energy = 1000f });
        _chunk.EcologyPending = true;
        _index.RestoreLoadedChunk(Key);

        _index.SumEnergy(out _, out float corpses, out _);
        Assert.AreEqual(1000f, corpses);
        Assert.IsTrue(_index.TryGetKind(Position2Int.Pack(terrainCell, 0), out FoodKind kind, out _));
        Assert.AreEqual(FoodKind.Meat, kind);
        Assert.IsFalse(_index.TryGetKind(Position2Int.Pack(terrainCell + 1, 0), out _, out _));
    }

    [Test]
    public void TerrainCellHelpersLookAtAllFourBuildCells()
    {
        const int terrainCell = 70;
        Assert.IsFalse(_chunk.TerrainCellOccupied(terrainCell));

        int last = MapGenerator.BuildOfTerrain(terrainCell, MapGenerator.BuildPerTerrain - 1);
        Assert.IsTrue(_chunk.TryAddObject(last, Meat()));

        Assert.IsTrue(_chunk.TerrainCellOccupied(terrainCell));
        Assert.IsFalse(_chunk.TerrainCellOccupied(terrainCell + 1));
        Assert.IsTrue(_chunk.TryGetTerrainCellObject(terrainCell, out ObjectInstInfo found, out int buildIdx));
        Assert.AreEqual(1, found.PrefabID);
        Assert.AreEqual(last, buildIdx);

        Assert.IsTrue(_chunk.RemoveTerrainCellObject(terrainCell));
        Assert.IsFalse(_chunk.TerrainCellOccupied(terrainCell));
        Assert.IsFalse(_chunk.RemoveTerrainCellObject(terrainCell));
    }

    [Test]
    public void BuildAndTerrainIndicesAgree()
    {
        for (int terrainIdx = 0; terrainIdx < ChunkData.TerrainCells; terrainIdx += 37)
        for (int sub = 0; sub < MapGenerator.BuildPerTerrain; sub++)
            Assert.AreEqual(terrainIdx, MapGenerator.TerrainIdxOfBuild(MapGenerator.BuildOfTerrain(terrainIdx, sub)));

        Assert.AreEqual(MapGenerator.BuildIdx(2 * 5, 2 * 3), MapGenerator.BuildAnchorOf(3 * MapGenerator.TerrainSide + 5));
    }

    [Test]
    public void ARandomTickReadsTheAnchorBuildCellOnly()
    {
        var occupancy = new NativeArray<int>(ChunkData.BuildCells, Allocator.Persistent);
        var objects = new NativeList<ObjectInstInfo>(1, Allocator.Persistent);
        var accept = new NativeArray<byte>(8, Allocator.Persistent);
        var sources = new NativeArray<ChunkTickSource>(1, Allocator.Persistent);
        var output = new NativeArray<RandomTickEvent>(1024, Allocator.Persistent);
        var counter = new NativeArray<int>(1, Allocator.Persistent);
        try
        {
            objects.Add(new ObjectInstInfo(Vector3.zero, 5, 1));
            accept[5] = 1;
            sources[0] = ChunkTickSource.Create(occupancy, objects, 0, 0, 1);

            var job = new RandomTickJob
            {
                Sources = sources,
                AcceptById = accept,
                Output = output,
                Counter = counter,
                CellsPerChunkPerTick = 16f,
                FarCellDivisor = 8f,
                TerrainCells = ChunkData.TerrainCells,
                Seed = 12345u
            };

            for (int t = 0; t < ChunkData.TerrainCells; t++)
                for (int sub = 1; sub < MapGenerator.BuildPerTerrain; sub++)
                    occupancy[MapGenerator.BuildOfTerrain(t, sub)] = 1;
            job.Execute(0);
            Assert.AreEqual(0, counter[0]);

            for (int t = 0; t < ChunkData.TerrainCells; t++) occupancy[MapGenerator.BuildAnchorOf(t)] = 1;
            job.Execute(0);
            Assert.AreEqual(16, counter[0]);
        }
        finally
        {
            occupancy.Dispose();
            objects.Dispose();
            accept.Dispose();
            sources.Dispose();
            output.Dispose();
            counter.Dispose();
        }
    }

    [Test]
    public void ALocalFootprintListsTheOtherBuildCellsOfTheTerrainCell()
    {
        System.Span<int> idxs = stackalloc int[ObjectInstInfo.MaxSecondary];

        int count = Footprint.ResolveLocalIdxs(_meat, 3, 4, idxs);

        Assert.AreEqual(MapGenerator.BuildPerTerrain - 1, count);
        int terrainIdx = 4 * MapGenerator.TerrainSide + 3;
        for (int i = 0; i < count; i++)
        {
            Assert.AreEqual(terrainIdx, MapGenerator.TerrainIdxOfBuild(idxs[i]));
            Assert.AreNotEqual(MapGenerator.BuildAnchorOf(terrainIdx), idxs[i]);
        }
    }

    [Test]
    public void AFootprintLeavingTheChunkHasNoLocalCells()
    {
        var info = BlueprintFixtures.MakeObject(9, 1, true, new[] { Vector2Int.right }, false);
        try
        {
            System.Span<int> idxs = stackalloc int[ObjectInstInfo.MaxSecondary];
            Assert.AreEqual(-1, Footprint.ResolveLocalIdxs(info, MapGenerator.TerrainSide - 1, 0, idxs));
            Assert.AreEqual(2 * MapGenerator.BuildPerTerrain - 1, Footprint.ResolveLocalIdxs(info, MapGenerator.TerrainSide - 2, 0, idxs));
        }
        finally
        {
            BlueprintFixtures.Destroy(info);
        }
    }

    [Test]
    public void ANaturalFuelItemKeepsItsFootprintAndStillCountsAsFuel()
    {
        var info = BlueprintFixtures.MakeObject(9, 1, true, null, false);
        info.EditorAssignCanBurn(true);
        try
        {
            var item = new ObjectInstInfo(Vector3.zero, 9, 1) { SecondaryCount = (byte)Footprint.Count(info) };
            Assert.IsTrue(ObjectSensor.IsFuel(info, in item));
            item.SecondaryCount++;
            Assert.IsFalse(ObjectSensor.IsFuel(info, in item));
        }
        finally
        {
            BlueprintFixtures.Destroy(info);
        }
    }
}
