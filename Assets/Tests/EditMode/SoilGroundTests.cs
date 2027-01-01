using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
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
        _meat.ConfigureFoodForTests(FoodKind.Meat);
        _catalog.objectInfos.Add(_meat);
        _catalog.Rebuild();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        TestRules.LeversOff(_rules);
        TestRules.StrainsOff(_rules);
        _oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        SetRule("soilReturnFraction", 1f);
        _chunk = new ChunkData();
        _chunks = _map.TestChunks;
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
    [Category("Performance")]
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
    public void RestartUsesCurrentSoilAndRulesAfterStandingStill()
    {
        using var motion = new MotionSystem(1);
        motion.Inject(_map);
        using var agent = new EntityModel { ManagerIndex = 0 };
        var motor = AttachMotor(agent, motion, 0, 100f);
        var agents = new List<EntityModel> { agent };
        var command = new GroundMoveCommand(agent);
        int sub = SoilGrid.OfWorld(100f, 100f);

        SetRule("compactionSpeedMul", 1.5f);
        Assert.IsTrue(motion.Start(motor, motor.transform, new MotionState { Velocity = Walk }));
        EntityManager.StampAndTreadAgents(agents, motion, _index, null, 1f);
        Assert.Greater(agent.GroundSpeedMul, 1f);
        motor.Stop();
        _chunk.AddCompaction(sub, 1f);
        SetRule("compactionSpeedMul", 0.6f);
        int version = _chunk.CompactionVersion;
        EntityManager.StampAndTreadAgents(agents, motion, _index, null, 1f);
        Assert.AreEqual(version, _chunk.CompactionVersion);
        Assert.AreEqual(0.6f, agent.CurrentGroundSpeed, 1e-6f);
        Assert.AreEqual(agent.SpeedMulOn(0.6f), agent.SpeedMul, 1e-6f);
        Assert.AreEqual(0.6f, _index.Tread(agent.Position2D, float2.zero, 100f, 1f), 1e-6f);

        var decision = new BrainDecision(0, 1, 0, default, SimulationClock.Time, 10f, float2.zero);
        command.Begin(in decision, default);
        Assert.IsTrue(motor.IsMoving);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var states = (NativeList<MotionState>)typeof(MotionSystem).GetField("_states", flags).GetValue(motion);
        Assert.AreEqual(3f * agent.SpeedMulOn(0.6f), states[motor.MotionIndex].Speed, 1e-6f);
        Assert.AreEqual(version, _chunk.CompactionVersion);
    }

    [Test]
    [Category("Performance")]
    public void ContactPassVisitsMovingRowsInOrderWithManyIdleCreatures()
    {
        const int count = 256;
        using var motion = new MotionSystem(count);
        using var trample = new GrassTrampleField(null, new GrassTrampleSettings { stampCapacity = 4096 });
        trample.Recenter(Position2Int.Pack(1, 1));
        motion.Inject(_map);
        var agents = new List<EntityModel>(count);
        for (int i = 0; i < count; i++) agents.Add(new EntityModel { ManagerIndex = i });

        // Start in an order different from manager row order, including a different bit-mask word.
        foreach (int i in new[] { count - 1, 5, 65 })
        {
            var motor = AttachMotor(agents[i], motion, i, 100f + i);
            Assert.IsTrue(motion.Start(motor, motor.transform, new MotionState { Velocity = Walk }));
        }
        SetRule("compactionSpeedMul", 2f);
        int sub = SoilGrid.OfWorld(100f, 100f);
        float2 reference = new float2(20f, 20f);
        int referenceSub = SoilGrid.OfWorld(reference.x, reference.y);

        EntityManager.StampAndTreadAgents(agents, motion, _index, trample, 1f);
        foreach (int i in new[] { 5, 65, count - 1 })
            Assert.AreEqual(_index.Tread(reference, Walk, 100f + i, 1f), agents[i].GroundSpeedMul, 1e-6f);
        Assert.AreEqual(_chunk.Compaction[referenceSub], _chunk.Compaction[sub], 1e-6f);
        Assert.AreEqual(3, trample.StampCount);

        motion.RemoveSwapBack(5, count - 1);
        agents[5] = agents[count - 1];
        agents[5].ManagerIndex = 5;
        agents.RemoveAt(count - 1);
        EntityManager.StampAndTreadAgents(agents, motion, _index, trample, 1f);
        Assert.AreEqual(_index.Tread(reference, Walk, 100f + count - 1, 1f), agents[5].GroundSpeedMul, 1e-6f);
        Assert.AreEqual(_index.Tread(reference, Walk, 165f, 1f), agents[65].GroundSpeedMul, 1e-6f);
        Assert.AreEqual(5, trample.StampCount);
        AllocationAssert.Zero(() => EntityManager.StampAndTreadAgents(agents, motion, _index, trample, 0.01f), 200,
            "ground contact with mostly idle agents");
    }

    private SurfaceMotor AttachMotor(EntityModel agent, MotionSystem motion, int slot, float energy)
    {
        var body = new GameObject("ground test motor");
        body.transform.SetParent(_go.transform);
        var motor = body.AddComponent<SurfaceMotor>();
        typeof(SurfaceMotor).GetField("_tr", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(motor, body.transform);
        motor.BindMotion(motion);
        motor.BindSlot(slot);
        motion.SetPosition(slot, new float3(100f, 0f, 100f));
        typeof(EntityModel).GetProperty(nameof(EntityModel.Motor)).SetValue(agent, motor);
        typeof(EntityModel).GetField("_foodIndex", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(agent, _index);
        var stats = new StatsComponent();
        stats.FillComponent(100f, energy);
        typeof(EntityModel).GetProperty(nameof(EntityModel.Stats)).SetValue(agent, stats);
        return motor;
    }

    private sealed class GroundMoveCommand : EntityCommand
    {
        public GroundMoveCommand(EntityModel agent) : base(agent) { }

        protected override EntityCommandStatus OnBegin()
        {
            StartMove(new Vector3(110f, 0f, 100f), 3f, 5f, 1f);
            return EntityCommandStatus.Running;
        }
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
    [Category("Performance")]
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

    [Test]
    [Category("Performance")]
    public void CritterAndAgentTreadByTheSameLaw()
    {
        var walk = new float2(3f, 0f);
        float2 agentAt = new float2(10f, 10f);
        float2 critterAt = new float2(10f + 40f, 10f);
        int agentSub = SoilGrid.OfWorld(agentAt.x, agentAt.y);
        int critterSub = SoilGrid.OfWorld(critterAt.x, critterAt.y);
        int2 critterCell = new int2((int)(critterAt.x / MapGenerator.TerrainScale), (int)(critterAt.y / MapGenerator.TerrainScale));

        var cells = new Unity.Collections.NativeArray<int2>(1, Unity.Collections.Allocator.Persistent);
        var speed = new Unity.Collections.NativeArray<float>(1, Unity.Collections.Allocator.Persistent);
        var maxEnergy = new Unity.Collections.NativeArray<float>(1, Unity.Collections.Allocator.Persistent);
        var seconds = new Unity.Collections.NativeArray<float>(1, Unity.Collections.Allocator.Persistent);
        var ground = new Unity.Collections.NativeArray<float>(1, Unity.Collections.Allocator.Persistent);
        try
        {
            cells[0] = critterCell;
            seconds[0] = 1f;
            speed[0] = math.length(walk);
            maxEnergy[0] = 100f;
            for (int i = 0; i < 6; i++)
            {
                float agentGround = _index.Tread(agentAt, walk, 100f, 1f);
                _index.TreadBatch(cells, speed, maxEnergy, seconds, 1, ground);
                Assert.AreEqual(_chunk.Compaction[agentSub], _chunk.Compaction[critterSub], 1e-6f, $"step {i}");
                Assert.AreEqual(agentGround, ground[0], 1e-6f, $"ground {i}");
            }
            Assert.Greater(_chunk.Compaction[critterSub], 0f);
            Assert.Greater(ground[0], 1f);

            cells[0] = new int2(5000, 5000);
            _index.TreadBatch(cells, speed, maxEnergy, seconds, 1, ground);
            Assert.AreEqual(1f, ground[0]);

            cells[0] = critterCell;
            seconds[0] = 0.01f;
            AllocationAssert.Zero(() => _index.TreadBatch(cells, speed, maxEnergy, seconds, 1, ground), 500, "ChunkFoodIndex.TreadBatch");
        }
        finally
        {
            cells.Dispose(); speed.Dispose(); maxEnergy.Dispose(); seconds.Dispose(); ground.Dispose();
        }
    }

    private sealed class DungEnvironment : ICritterEnvironment
    {
        private readonly ChunkFoodCritterEnvironment _real;
        public long[] Keys;
        public DungEnvironment(ChunkFoodIndex index, params long[] keys) { _real = new ChunkFoodCritterEnvironment(index); Keys = keys; }

        public int CopyChunkKeys(ref long[] buffer)
        {
            if (buffer.Length < Keys.Length) buffer = new long[Keys.Length];
            for (int i = 0; i < Keys.Length; i++) buffer[i] = Keys[i];
            return Keys.Length;
        }
        public bool FillLandMask(long chunkKey, Unity.Collections.NativeArray<byte> mask, Unity.Collections.NativeArray<float> heights)
            => _real.FillLandMask(chunkKey, mask, heights);
        public void FillFoodBlocks(long chunkKey, Unity.Collections.NativeArray<byte> plant) { for (int i = 0; i < plant.Length; i++) plant[i] = 4; }
        public int CopyFruitCells(ref long[] buffer) => 0;
        public bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin)
        {
            energy = 10f;
            wasFruit = false;
            origin = FruitOrigin.None;
            return plant;
        }
        public bool TryEatCarrion(float2 position, out float energy) => _real.TryEatCarrion(position, out energy);
        public bool TryPlantSeed(float2 position, int block, float energy) => _real.TryPlantSeed(position, block, energy);
        public float ReturnSeedToSoil(float2 position, float amount) => _real.ReturnSeedToSoil(position, amount);
        public void FreeOrigin(int block) => _real.FreeOrigin(block);
        public bool TryGnaw(float2 position, bool stone, out float share, out bool removed, int bites)
            => _real.TryGnaw(position, stone, out share, out removed, bites);
        public void FillGnawBlocks(long chunkKey, Unity.Collections.NativeArray<byte> wood, Unity.Collections.NativeArray<byte> stone)
            => _real.FillGnawBlocks(chunkKey, wood, stone);
        public bool FillReachRows(long chunkKey, Unity.Collections.NativeArray<ulong> food, Unity.Collections.NativeArray<ulong> wood,
            Unity.Collections.NativeArray<ulong> stone) => false;
        public int CopyNests(ref Unity.Collections.NativeArray<float3> nests) => 0;
        public bool TryAddCorpse(float2 position, float energy) => false;
        public bool TryAddCorpse(float2 position, float energy, ref ViralPayload payload, bool hasPayload) => false;
        public bool TryTakeEatenPayload(out ViralPayload payload) { payload = default; return false; }
        public float ToxinOf(int block) => _real.ToxinOf(block);
        public bool TryQueueGraze(float2 position, long critter) => false;
        public int TakeGrazeResults(ref GrazeResult[] buffer) => 0;
        public float GrazeInTransit => 0f;
        public float TryRaidNest(float2 position, int bites) => 0f;
        public bool FillDanger(long chunkKey, Unity.Collections.NativeArray<float> blocks) => false;
        public void MarkFlight(Unity.Collections.NativeArray<float2> positions, int count, float dt) { }
        public float ReturnToSoil(float2 position, float amount) => _real.ReturnToSoil(position, amount);
        public void TreadBatch(Unity.Collections.NativeArray<int2> cells, Unity.Collections.NativeArray<float> speed,
            Unity.Collections.NativeArray<float> maxEnergy, Unity.Collections.NativeArray<float> seconds, int count, Unity.Collections.NativeArray<float> groundSpeed)
            => _real.TreadBatch(cells, speed, maxEnergy, seconds, count, groundSpeed);
        public float ReturnToSoilBatch(Unity.Collections.NativeArray<int2> cells, Unity.Collections.NativeArray<float> amount, int count)
            => _real.ReturnToSoilBatch(cells, amount, count);
    }

    private void MakeDry(ChunkData chunk, int chunkZ)
    {
        float height = SimulationRules.Frame.WaterLevel + 1f;
        for (int i = 0; i < chunk.HeightRaw.Length; i++)
        {
            float z = (chunkZ * MapGenerator.TerrainSide + i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
            chunk.HeightRaw[i] = _map.Ravine.Elevation(z) + height;
        }
    }

    [Test]
    public void CritterDungReturnsToTheChunkItStandsIn()
    {
        long keyB = Position2Int.Pack(1, 0);
        var chunkB = new ChunkData();
        _chunks[keyB] = chunkB;
        try
        {
            MakeDry(_chunk, 0);
            MakeDry(chunkB, 0);
            _index.RestoreLoadedChunk(Key);
            _index.RestoreLoadedChunk(keyB);
            Tick();

            var p = _rules.BuildCritterParams();
            p.Enabled = true;
            p.FoundersPerChunk = 0;
            p.ReseedRate = 0f;
            p.Wander = 0f;
            var ledger = new EnergyLedger();
            using var system = new CritterSystem(new DungEnvironment(_index, Key, keyB), ledger, _rules.CritterSpecies, p.Capacity, 4);

            int2 cellA = new int2(63, 10);
            int c = CritterLifecycleTests.AddCritter(system, 0, CritterStore.CenterOf(cellA), 1f);
            var genome = system.Store.Genome;
            int g0 = CritterStore.GenomeOffset(c);
            for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
            genome[g0 + CritterGenome.BiasIndex(CritterOutput.Eat)] = 10f;
            genome[g0 + CritterGenome.BiasIndex(CritterOutput.Speed)] = 10f;
            genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;

            float2 inA = CritterStore.CenterOf(cellA);
            float2 inB = CritterStore.CenterOf(new int2(64, 10));

            system.Step(0.25f, in p);
            Assert.AreEqual(cellA, system.Store.Cell[0], "the first tick must not leave chunk A");
            float humusA = _index.HumusAt(inA);
            Assert.Greater(humusA, 0f, "the dung of the first bite lands in chunk A");
            Assert.AreEqual(0f, _index.HumusAt(inB));

            var acc = system.Store.StepAcc;
            acc[0] = 1f;
            system.Step(0.25f, in p);
            Assert.AreEqual(new int2(64, 10), system.Store.Cell[0], "the second tick steps into chunk B");
            Assert.Greater(_index.HumusAt(inB), 0f, "the dung of the second bite lands in chunk B");
            Assert.AreEqual(humusA, _index.HumusAt(inA), 1e-5f);
        }
        finally
        {
            _chunks.TryRemove(keyB, out _);
            chunkB.Dispose();
        }
    }
}
