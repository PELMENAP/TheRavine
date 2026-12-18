using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

public class SoilGroundTests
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

    private static readonly FieldInfo Active = typeof(SimulationRules).GetField("_active", BindingFlags.Static | BindingFlags.NonPublic);

    [SetUp]
    public void SetUp()
    {
        _worldId = "soil_ground_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, Seed);
        _go = new GameObject("soil ground test");
        _map = _go.AddComponent<MapGenerator>();
        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = ScriptableObject.CreateInstance<ObjectInfo>();
        _meat.EditorAssignId(1);
        typeof(ObjectInfo).GetField("isFood", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_meat, true);
        typeof(ObjectInfo).GetField("foodKind", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_meat, FoodKind.Meat);
        _catalog.objectInfos.Add(_meat);
        _catalog.Rebuild();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        _oldRules = (SimulationRules)Active.GetValue(null);
        SetRule("soilReturnFraction", 1f);
        _chunk = new ChunkData();
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_map);
        _chunks[Key] = _chunk;
        _index = new ChunkFoodIndex(_map, _catalog);
    }

    [Test]
    public void LifeDiscoversLoadedChunksBeforeAnyFoodLookup()
    {
        long[] keys = Array.Empty<long>();
        Assert.AreEqual(1, _index.CopyChunkKeys(ref keys));
        Assert.AreEqual(Key, keys[0]);
        _chunks.TryRemove(Key, out _);
        Assert.AreEqual(0, _index.CopyChunkKeys(ref keys));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LifeSeedsOnlyDryTerrainBeforeAnyFoodLookup(bool dry)
    {
        float height = SimulationRules.Frame.WaterLevel + (dry ? 1f : -1f);
        for (int i = 0; i < _chunk.HeightRaw.Length; i++)
        {
            float z = (i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
            _chunk.HeightRaw[i] = _map.Ravine.Elevation(z) + height;
        }

        var ledger = new EnergyLedger();
        using var cells = new BiosphereSystem(_rules);
        cells.Tick(_rules.EcologyTickInterval, _index, ledger, 16);
        Assert.AreEqual(dry, cells.CellCount > 0);

        var p = _rules.BuildCritterParams();
        using var critters = new CritterSystem(new ChunkFoodCritterEnvironment(_index), ledger,
            _rules.CritterSpecies, p.Capacity, _rules.CritterMaxObservers);
        critters.Step(p.TickInterval, in p);
        Assert.AreEqual(dry, critters.Seeded > 0);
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

    private void SetRule(string field, float value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private void Tick(float dt = 0.5f)
        => _index.TickEcology(dt, 0.0, false, out _, out _, out _, out _, out _);

    private static readonly float2 Walk = new float2(3f, 0f);

    [Test]
    public void RepeatedFootTrafficRaisesCompaction()
    {
        float2 at = new float2(10f, 10f);
        int sub = SoilGrid.OfWorld(at.x, at.y);

        _index.Tread(at, Walk, 100f, 1f);
        float once = _chunk.Compaction[sub];
        Assert.AreEqual(SimulationRules.Frame.CompactionPerSecond, once, 1e-6f);

        for (int i = 0; i < 4; i++) _index.Tread(at, Walk, 100f, 1f);
        Assert.Greater(_chunk.Compaction[sub], once * 4.5f);

        for (int i = 0; i < 100; i++) _index.Tread(at, Walk, 100f, 1f);
        Assert.AreEqual(1f, _chunk.Compaction[sub]);

        Assert.AreEqual(0f, _chunk.Compaction[SoilGrid.OfWorld(10f + 5 * 8f, 10f)]);
        Assert.AreEqual(0f, _chunk.Compaction[SoilGrid.OfWorld(10f, 10f + 5 * 8f)]);
    }

    [Test]
    public void StandingStillAddsNothingAndHeavierBodiesCompactFaster()
    {
        float2 a = new float2(10f, 10f), b = new float2(50f, 10f);
        _index.Tread(a, float2.zero, 100f, 1f);
        Assert.AreEqual(0f, _chunk.Compaction[SoilGrid.OfWorld(a.x, a.y)]);

        _index.Tread(a, Walk, 100f, 1f);
        _index.Tread(b, Walk, 400f, 1f);
        Assert.Greater(_chunk.Compaction[SoilGrid.OfWorld(b.x, b.y)], _chunk.Compaction[SoilGrid.OfWorld(a.x, a.y)]);
    }

    [Test]
    public void CompactionChangesGroundSpeedThroughRulesFrame()
    {
        float2 at = new float2(10f, 10f);
        Assert.AreEqual(1f, _index.GroundSpeedAt(at));

        float last = 1f;
        for (int i = 0; i < 30; i++)
        {
            float speed = _index.Tread(at, Walk, 100f, 1f);
            Assert.GreaterOrEqual(speed, last);
            last = speed;
        }
        Assert.AreEqual(SimulationRules.Frame.CompactionSpeedMul, last, 1e-5f);
        Assert.AreEqual(last, _index.GroundSpeedAt(at));

        SetRule("compactionSpeedMul", 2f);
        Assert.AreEqual(2f, _index.GroundSpeedAt(at), 1e-5f);
        SetRule("compactionSpeedMul", 0.5f);
        Assert.AreEqual(0.5f, _index.GroundSpeedAt(at), 1e-5f);
        Assert.AreEqual(1f, _index.GroundSpeedAt(new float2(5000f, 5000f)));
    }

    [Test]
    public void UnloadedGroundIsNeutral()
    {
        float2 far = new float2(9000f, 9000f);
        Assert.AreEqual(1f, _index.Tread(far, Walk, 100f, 1f));
        Assert.AreEqual(1f, _index.Tread(new float2(float.NaN, 0f), Walk, 100f, 1f));
    }

    [Test]
    public void TreadOnTheHotPathAllocatesNothing()
    {
        float2 at = new float2(10f, 10f);
        float sink = 0f;
        AllocationAssert.Zero(() =>
        {
            sink += _index.Tread(at, Walk, 100f, 0.01f);
            sink += _index.GroundSpeedAt(at);
        }, 2000, "ChunkFoodIndex.Tread");
        Assert.Greater(sink, 0f);
    }

    [Test]
    public void EcologyTickRelaxesCompactionByItsHalfLife()
    {
        _index.RestoreLoadedChunk(Key);
        int sub = SoilGrid.OfWorld(10f, 10f);
        _chunk.AddCompaction(sub, 0.8f);

        Tick(SimulationRules.Frame.CompactionHalfLife);
        Assert.AreEqual(0.4f, _chunk.Compaction[sub], 1e-4f);
        Tick(SimulationRules.Frame.CompactionHalfLife);
        Assert.AreEqual(0.2f, _chunk.Compaction[sub], 1e-4f);
    }

    [Test]
    public void CompactionDirtiesTheChunkOnlyWhenTheStoredLevelChanges()
    {
        _chunk.AddCompaction(3, 0.5f);
        Assert.IsTrue(_chunk.NeedsSave);
        _chunk.EcologyDirty = false;
        Assert.IsFalse(_chunk.NeedsSave);

        _chunk.AddCompaction(3, 0.0001f);
        Assert.IsFalse(_chunk.NeedsSave);
        _chunk.AddCompaction(3, 0.05f);
        Assert.IsTrue(_chunk.NeedsSave);
    }

    [Test]
    public void SoilReturnedAtAPositionEnrichesOnlyThatSubCell()
    {
        _index.RestoreLoadedChunk(Key);
        Tick();

        Assert.AreEqual(12f, _index.ReturnToSoil(30f, 70f, 12f));
        Assert.IsTrue(_index.TryGetGround(Key, out ChunkData chunk, out float[] humus));
        Assert.AreSame(_chunk, chunk);

        int sub = SoilGrid.OfWorld(30f, 70f);
        Assert.AreEqual(12f, humus[sub]);
        float others = 0f;
        for (int i = 0; i < humus.Length; i++) if (i != sub) others += humus[i];
        Assert.AreEqual(0f, others);

        _index.TryGetSoil(Key, out _, out _, out float soil);
        Assert.AreEqual(12f, soil);
        _index.SumEnergy(out _, out _, out float total);
        Assert.AreEqual(12f, total);

        Assert.AreEqual(8f, _index.ReturnToSoil(30f, 70f, 8f));
        Assert.AreEqual(20f, humus[sub]);
        Assert.AreEqual(20f, _index.DrawSoil(Key, 20f));
        Assert.AreEqual(0f, humus[sub]);
    }

    [Test]
    public void DrawingSoilTakesProportionallyFromEverySubCell()
    {
        _index.RestoreLoadedChunk(Key);
        Tick();
        _index.ReturnToSoil(2f, 2f, 30f);
        _index.ReturnToSoil(100f, 100f, 10f);

        Assert.AreEqual(20f, _index.DrawSoil(Key, 20f), 1e-4f);
        _index.TryGetGround(Key, out _, out float[] humus);
        Assert.AreEqual(15f, humus[SoilGrid.OfWorld(2f, 2f)], 1e-4f);
        Assert.AreEqual(5f, humus[SoilGrid.OfWorld(100f, 100f)], 1e-4f);
    }

    [Test]
    public void ACorpseSpoilsIntoItsOwnSubCell()
    {
        const int cell = 10;
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.BuildAnchorOf(cell), new ObjectInstInfo(new Vector3(21f, 0f, 1f), 1, 1)));
        _chunk.Ecology = new ChunkEcology { Fertility = 0.5f };
        _chunk.Ecology.Corpses.Add(new ChunkCorpse { Cell = cell, Energy = 1000f });
        _chunk.EcologyPending = true;
        _index.RestoreLoadedChunk(Key);

        _index.SumEnergy(out _, out float corpses, out _);
        Assert.AreEqual(1000f, corpses);

        Tick(SimulationRules.Frame.CorpseSpoilTau);
        Assert.IsTrue(_index.TryGetGround(Key, out _, out float[] humus));
        int sub = SoilGrid.OfLocalCell(cell & 63, cell >> 6);
        Assert.Greater(humus[sub], 100f);
        float others = 0f;
        for (int i = 0; i < humus.Length; i++) if (i != sub) others += humus[i];
        Assert.AreEqual(0f, others);
    }

    [Test]
    public void HumusAndCompactionSurviveASaveAndRestore()
    {
        _index.RestoreLoadedChunk(Key);
        Tick();
        _index.ReturnToSoil(30f, 70f, 12f);
        _chunk.AddCompaction(SoilGrid.OfWorld(30f, 70f), 1f);
        _index.CaptureChunk(Key, _chunk);
        Assert.IsTrue(_store.TrySave(Key, _chunk));

        var restored = new ChunkData();
        try
        {
            Assert.IsTrue(_store.TryRestore(Key, restored));
            int sub = SoilGrid.OfWorld(30f, 70f);
            Assert.AreEqual(12f, restored.Ecology.Humus[sub]);
            Assert.AreEqual(12f, restored.Ecology.SoilEnergy);
            Assert.AreEqual(1f, restored.Compaction[sub]);
        }
        finally
        {
            restored.Dispose();
        }
    }

    [Test]
    public void FeedUploadsEachGridOnlyWhenItChanged()
    {
        _index.RestoreLoadedChunk(Key);
        Tick();
        int cellUpdates = 0, gridUpdates = 0;
        int cells = GrassSoilBuffer.CellUploads, grid = GrassSoilBuffer.GridUploads;
        var feed = new SoilShaderFeed((data, soil, origin, cellsDirty, gridDirty) =>
        {
            if (cellsDirty) cellUpdates++;
            if (gridDirty) gridUpdates++;
            GrassSoilBuffer.Publish(data, soil, origin, cellsDirty, gridDirty);
        });
        void CheckUploads(int expectedCells, int expectedGrid)
        {
            Assert.AreEqual(expectedCells, cellUpdates);
            Assert.AreEqual(expectedGrid, gridUpdates);
            Assert.AreEqual(cells + (GraphicsDeviceAvailability.CanCompute ? expectedCells : 0), GrassSoilBuffer.CellUploads);
            Assert.AreEqual(grid + (GraphicsDeviceAvailability.CanCompute ? expectedGrid : 0), GrassSoilBuffer.GridUploads);
        }
        try
        {
            feed.Publish(_index, 0, 0);
            CheckUploads(1, 1);
            feed.Publish(_index, 0, 0);
            CheckUploads(1, 1);

            _chunk.AddCompaction(5, 0.5f);
            feed.Publish(_index, 0, 0);
            CheckUploads(1, 2);

            _index.ReturnToSoil(30f, 70f, 12f);
            feed.Publish(_index, 0, 0);
            CheckUploads(2, 3);

            feed.Publish(_index, 0, 0);
            CheckUploads(2, 3);

            feed.Publish(_index, 1, 0);
            CheckUploads(3, 4);
        }
        finally
        {
            feed.Dispose();
            GrassSoilBuffer.Release();
        }
    }

    [Test]
    public void FeedPublishesBothFieldsWithoutAllocating()
    {
        _index.RestoreLoadedChunk(Key);
        Tick();
        var feed = new SoilShaderFeed(GrassSoilBuffer.Publish);
        try
        {
            AllocationAssert.Zero(() =>
            {
                _chunk.AddCompaction(5, 0.001f);
                _index.ReturnToSoil(30f, 70f, 0.01f);
                feed.Publish(_index, 0, 0);
            }, 300, "SoilShaderFeed.Publish with changing fields");
        }
        finally
        {
            feed.Dispose();
            GrassSoilBuffer.Release();
        }
    }

    [Test]
    public void SubCellAddressingMatchesWorldAndCellCoordinates()
    {
        Assert.AreEqual(0, SoilGrid.OfWorld(0f, 0f));
        Assert.AreEqual(0, SoilGrid.OfWorld(7.9f, 7.9f));
        Assert.AreEqual(1, SoilGrid.OfWorld(8f, 0f));
        Assert.AreEqual(SoilGrid.Side, SoilGrid.OfWorld(0f, 8f));
        Assert.AreEqual(SoilGrid.Cells - 1, SoilGrid.OfWorld(127.9f, 127.9f));
        Assert.AreEqual(SoilGrid.OfWorld(-0.1f, -0.1f), SoilGrid.Cells - 1);
        for (int idx = 0; idx < ChunkData.TerrainCells; idx += 37)
            Assert.AreEqual(SoilGrid.OfLocalCell(idx & 63, idx >> 6), SoilGrid.OfCellIndex(idx));
        Assert.AreEqual(Position2Int.Pack(-1, 0), SoilGrid.ChunkOfWorld(-0.1f, 0f));
        Assert.AreEqual(Position2Int.Pack(1, 2), SoilGrid.ChunkOfWorld(128f, 256f));
    }
}
