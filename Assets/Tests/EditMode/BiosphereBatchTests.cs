using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

public class BiosphereBatchTests
{
    private const int Side = 8;
    private const int Chunks = Side * Side;

    private SimulationRules _rules;
    private SimulationRules _oldRules;
    private GameObject _go;
    private MapGenerator _map;
    private ObjectInfoRegistry _catalog;
    private ObjectInfo _meat;
    private ObjectInfo _plant;
    private LongDictionary<ChunkData> _loaded;
    private readonly ChunkData[] _data = new ChunkData[Chunks];
    private ChunkFoodIndex _index;
    private string _worldId;
    private ChunkStore _store;

    private static readonly FieldInfo Active = typeof(SimulationRules).GetField("_active", BindingFlags.Static | BindingFlags.NonPublic);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    [SetUp]
    public void SetUp()
    {
        _worldId = "biosphere_batch_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, 7);
        _go = new GameObject("biosphere batch test");
        _map = _go.AddComponent<MapGenerator>();
        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = ScriptableObject.CreateInstance<ObjectInfo>();
        _meat.EditorAssignId(1);
        typeof(ObjectInfo).GetField("isFood", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_meat, true);
        typeof(ObjectInfo).GetField("foodKind", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_meat, FoodKind.Meat);
        _plant = ScriptableObject.CreateInstance<ObjectInfo>();
        _plant.EditorAssignId(2);
        typeof(ObjectInfo).GetField("isFood", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_plant, true);
        typeof(ObjectInfo).GetField("foodKind", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_plant, FoodKind.Plant);
        _catalog.objectInfos.Add(_meat);
        _catalog.objectInfos.Add(_plant);
        _catalog.Rebuild();

        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        _oldRules = (SimulationRules)Active.GetValue(null);
        var substances = _rules.BiosphereSubstances;
        for (int i = 0; i < substances.Length; i++)
        {
            substances[i].exchange = 0f;
            substances[i].reference = 0f;
        }
        SetField(_rules, "biosphereSubstances", substances);
        SetField(_rules, "biosphereMaxCellsPerChunk", 64);
        SimulationRules.Bind(_rules);

        _loaded = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_map);
        float water = SimulationRules.Frame.WaterLevel;
        for (int c = 0; c < Chunks; c++)
        {
            int cx = c % Side, cz = c / Side;
            var data = new ChunkData();
            for (int i = 0; i < data.HeightRaw.Length; i++)
            {
                float z = ((cz << 6) + i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
                data.HeightRaw[i] = _map.Ravine.Elevation(z) + water + 1f;
            }
            _data[c] = data;
            _loaded[Position2Int.Pack(cx, cz)] = data;
        }
        _index = new ChunkFoodIndex(_map, _catalog);
    }

    [TearDown]
    public void TearDown()
    {
        for (int c = 0; c < Chunks; c++)
        {
            if (_loaded.TryRemove(Position2Int.Pack(c % Side, c / Side), out _))
                _data[c].Dispose();
        }
        UnityEngine.Object.DestroyImmediate(_go);
        UnityEngine.Object.DestroyImmediate(_catalog);
        UnityEngine.Object.DestroyImmediate(_meat);
        UnityEngine.Object.DestroyImmediate(_plant);
        SimulationRules.Bind(_oldRules);
        UnityEngine.Object.DestroyImmediate(_rules);
        ChunkData.SetFoodTable(null);
        string directory = WorldRegistry.GetWorldDirectory(_worldId);
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private static void Pour(BiosphereSystem system)
    {
        int channels = system.Table.Channels;
        for (int i = 0; i < system.ChunkCount; i++)
        {
            var field = system.Chunks[i].Field;
            var cur = field.Current;
            for (int c = 0; c < field.CellCount; c++)
                for (int s = 0; s < system.Table.Substances; s++)
                    cur[c * channels + s] += 0.5f + ((c * 31 + s * 7 + i) % 11) * 0.25f;
        }
    }

    [Test]
    public void BatchedJobGivesTheSameFieldAsTheStaticChemistryPath()
    {
        const int copies = 3;
        const float dt = 0.5f;
        var p = _rules.BuildBiosphereParams();
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        using var founder = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Persistent);

        using var programs = new CellPrograms();
        programs.BindFounders(founder);
        var chunks = new ChunkBiosphere[copies];
        var slots = new NativeArray<ChunkSlot>(copies, Allocator.Persistent);
        int length = p.FieldSide * p.FieldSide * view.Channels;
        var current = new NativeArray<float>(length, Allocator.Persistent);
        var spare = new NativeArray<float>(length, Allocator.Persistent);
        try
        {
            for (int k = 0; k < copies; k++)
            {
                chunks[k] = new ChunkBiosphere(k, in p, in view, programs);
                var cur = chunks[k].Field.Current;
                for (int i = 0; i < length; i++)
                {
                    float v = ((i * 7919) % 1000) / 100f;
                    cur[i] = v;
                    if (k == 0) current[i] = v;
                }
                var slot = default(ChunkSlot);
                chunks[k].Bind(ref slot);
                chunks[k].WriteTick(ref slot, 0f, 1u);
                slots[k] = slot;
            }

            ChemistryKernels.Step(in view, current, spare, p.FieldSide, dt, p.ReactionMinExtent, true);
            BiosphereStepJob.ScheduleAll(slots, copies, in view, in p, founder, programs, dt, default).Complete();

            for (int k = 0; k < copies; k++)
            {
                Assert.AreEqual(1, slots[k].Flip, "the job records the flip in its slot");
                chunks[k].Field.SetFlipped(slots[k].Flip != 0);
                var result = chunks[k].Field.Current;
                for (int i = 0; i < length; i++)
                    Assert.AreEqual(spare[i], result[i], 1e-6f * math.max(1f, math.abs(spare[i])), $"chunk {k} value {i}");
            }
        }
        finally
        {
            for (int k = 0; k < copies; k++) chunks[k]?.Dispose();
            slots.Dispose();
            current.Dispose();
            spare.Dispose();
        }
    }

    [Test]
    public void AWaitedTickGivesTheFieldTheSameSteps()
    {
        const float dt = 0.5f;
        var p = _rules.BuildBiosphereParams();
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        using var founder = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Persistent);
        using var programs = new CellPrograms();
        programs.BindFounders(founder);
        using var chunk = new ChunkBiosphere(0, in p, in view, programs);
        int length = p.FieldSide * p.FieldSide * view.Channels;
        using var a = new NativeArray<float>(length, Allocator.Persistent);
        using var b = new NativeArray<float>(length, Allocator.Persistent);
        using var slots = new NativeArray<ChunkSlot>(1, Allocator.Persistent);
        var first = a;
        var second = b;
        var cur = chunk.Field.Current;
        for (int i = 0; i < length; i++) cur[i] = first[i] = ((i * 7919) % 1000) / 100f;

        var slot = default(ChunkSlot);
        chunk.Bind(ref slot);
        chunk.Wait(ref slot, dt);
        Assert.AreEqual(0, slot.Ticks);
        Assert.IsTrue(chunk.Waited);
        chunk.WriteTick(ref slot, 0f, 1u);
        Assert.AreEqual(2, slot.Ticks);
        Assert.IsFalse(chunk.Waited);
        Assert.AreEqual(0f, chunk.Owed);
        var row = slots;
        row[0] = slot;
        BiosphereStepJob.ScheduleAll(slots, 1, in view, in p, founder, programs, dt, default).Complete();

        ChemistryKernels.Step(in view, first, second, p.FieldSide, dt, p.ReactionMinExtent, true);
        ChemistryKernels.Step(in view, second, first, p.FieldSide, dt, p.ReactionMinExtent, true);
        Assert.AreEqual(0, slots[0].Flip, "two steps end in the buffer they began in");
        for (int i = 0; i < length; i++) Assert.AreEqual(first[i], cur[i], 1e-5f * math.max(1f, math.abs(first[i])), $"value {i}");
    }

    [Test]
    public void FarChunksTakeTurnsAndKeepTheEnergyBalanceAndTheElementMass()
    {
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true, Observers = new FixedObservers(new float2(10f, 10f)) };
        int farTicks = _rules.BuildBiosphereParams().FarTicks;
        Assert.Greater(farTicks, 1, "the lever is on by default");
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        Pour(system);
        float4 mass0 = system.SampleElementMass();

        for (int tick = 0; tick < 50; tick++)
        {
            float before = system.EnergyStock;
            ledger.Flows = default;
            system.Tick(0.5f, _index, ledger, 16);
            system.CompletePending();

            int waited = 0;
            for (int i = 0; i < system.ChunkCount; i++)
            {
                if (!system.Chunks[i].Waited) continue;
                waited++;
                Assert.Less(system.Chunks[i].OwedTicks, farTicks);
                Assert.AreNotEqual(Position2Int.Pack(0, 0), system.Chunks[i].Key, "the chunk of the observer never waits");
            }
            Assert.Greater(waited, 0);

            ref var f = ref ledger.Flows;
            float expected = before + f.CellSeed + f.CellSoilIntake + f.CellYield
                           - f.CellBasal - f.CellDivision - f.CellFruitCost - (f.SoilReturn - f.CellEmigrantReturn + f.CellDeath) - f.CellEmigrate;
            Assert.AreEqual(expected, system.EnergyStock, 1e-3f * math.max(1f, expected) + 0.05f, $"energy at tick {tick}");
        }
        float4 mass = system.SampleElementMass();
        for (int e = 0; e < 4; e++) Assert.AreEqual(mass0[e], mass[e], 1e-3f * math.max(1f, mass0[e]), $"element {e}");
        Assert.Greater(system.CellCount, 0);
    }

    [Test]
    public void DeferredTicksOver64ChunksKeepTheEnergyBalanceAndTheElementMass()
    {
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true, ComputeMass = true };
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        Assert.AreEqual(Chunks, system.ChunkCount);

        Pour(system);
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        float4 mass0 = system.ElementMass;
        Assert.Greater(mass0.x + mass0.y + mass0.z + mass0.w, 1f, "the poured substances are in the element mass");

        for (int tick = 0; tick < 50; tick++)
        {
            float before = system.EnergyStock;
            ledger.Flows = default;
            system.Tick(0.5f, _index, ledger, 16);
            Assert.IsTrue(system.IsPending, "Deferred leaves the chain open");
            system.CompletePending();

            ref var f = ref ledger.Flows;
            float expected = before + f.CellSeed + f.CellSoilIntake + f.CellYield
                           - f.CellBasal - f.CellDivision - f.CellFruitCost - (f.SoilReturn - f.CellEmigrantReturn + f.CellDeath) - f.CellEmigrate;
            Assert.AreEqual(expected, system.EnergyStock, 1e-3f * math.max(1f, expected) + 0.05f, $"energy at tick {tick}");

            float4 mass = system.ElementMass;
            for (int e = 0; e < 4; e++)
                Assert.AreEqual(mass0[e], mass[e], 1e-3f * math.max(1f, mass0[e]), $"element {e} at tick {tick}");
        }
        Assert.Greater(system.CellCount, 0);
    }

    [Test]
    public void TickAndCompletePendingAllocateNothingAfterWarmUp()
    {
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true };
        for (int k = 0; k < 4; k++)
        {
            system.Tick(0.5f, _index, ledger, 16);
            system.CompletePending();
        }

        AllocationAssert.Zero(() =>
        {
            system.Tick(0.5f, _index, ledger, 16);
            system.CompletePending();
        }, 16, "BiosphereSystem.Tick + CompletePending");
    }

    [Test]
    public void TurningOffBiospherePreservesActiveCritters()
    {
        SetField(_rules, "biosphereEnabled", true);
        SetField(_rules, "crittersEnabled", true);
        SimulationRules.Bind(_rules);
        SimulationClock.Reset();
        var food = new ColonyFood(new EnergyLedger());
        try
        {
            food.Bind(_index, 0f);
            SimulationClock.SetTime(0.05);
            food.Tick();
            var critters = food.Critters;
            Assert.IsNotNull(critters);
            Assert.AreSame(critters, _index.Critters);

            double nextEcology = _rules.EcologyTickInterval + 0.05;
            SimulationClock.SetTime(nextEcology);
            food.Tick();
            Assert.IsNotNull(food.Biosphere);
            Assert.AreSame(critters, food.Critters);

            SetField(_rules, "biosphereEnabled", false);
            SimulationRules.Bind(_rules);
            SimulationClock.SetTime(nextEcology + _rules.EcologyTickInterval + 0.05);
            food.Tick();

            Assert.IsNull(food.Biosphere);
            Assert.AreSame(critters, food.Critters);
            Assert.AreSame(critters, _index.Critters);
        }
        finally
        {
            food.Dispose();
            SimulationClock.Reset();
        }
    }

    [Test]
    public void DeferredFruitSearchCellsUsesScheduledTickRuleValue()
    {
        SetField(_rules, "biosphereFruitSearchCells", 0);
        SetField(_rules, "biosphereFoundersPerChunk", 0);
        SetField(_rules, "biosphereReseedRate", 0f);
        SimulationRules.Bind(_rules);

        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true };
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();

        ChunkBiosphere chunk = system.Chunks[0];
        chunk.Counters[CellTally.Count] = 0;
        int localIdx = 0;
        long chunkKey = chunk.Key;
        Assert.IsTrue(_index.TryAddFruit(chunkKey, localIdx, 0, 16, out _));
        int foodBefore = _index.FoodCount;

        system.Tick(0.5f, _index, ledger, 16);
        Assert.IsTrue(system.IsPending);

        var handleField = typeof(BiosphereSystem).GetField("_handle", BindingFlags.Instance | BindingFlags.NonPublic);
        ((JobHandle)handleField.GetValue(system)).Complete();
        handleField.SetValue(system, default(JobHandle));
        chunk.Fruit[0] = new FruitRequest { Pos = localIdx, Energy = 1f };
        chunk.Counters[CellTally.Fruits] = 1;
        SetField(_rules, "biosphereFruitSearchCells", 3);
        SimulationRules.Bind(_rules);

        system.CompletePending();
        Assert.AreEqual(foodBefore, _index.FoodCount);
    }

    [Test]
    public void DeadCellsReturnEnergyToLocalSoilSubCellWithExactConservation()
    {
        SetField(_rules, "biosphereFoundersPerChunk", 0);
        SetField(_rules, "biosphereReseedRate", 0f);
        SimulationRules.Bind(_rules);

        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);

        ChunkBiosphere chunk = system.Chunks[0];
        Assert.IsTrue(_index.TryAddFruit(chunk.Key, 0, 0, 16, out _));
        _index.TickEcology(0.5f, 0.5, false, out _, out _, out _, out _, out _);
        Assert.IsTrue(_index.TryGetGround(chunk.Key, out _, out float[] humus));

        int cornerCell = 0;
        int centerSub = SoilGrid.OfLocalCell(MapGenerator.TerrainSide / 2, MapGenerator.TerrainSide / 2);
        Assert.AreNotEqual(0, centerSub);
        float beforeCorner = humus[0];
        float beforeCenter = humus[centerSub];

        Assert.IsTrue(chunk.QueueSeed(cornerCell, 2f, 0));
        system.Tick(0.5f, _index, ledger, 16);
        Assert.AreEqual(1, chunk.CellCount);
        float energyAtDeath = chunk.Energy[0];
        Assert.Greater(energyAtDeath, 0f);

        ledger.Flows = default;
        system.RequestKill(1u << 0);
        system.Tick(0.5f, _index, ledger, 16);

        float expectedStored = energyAtDeath * SimulationRules.Frame.SoilReturnFraction;
        Assert.AreEqual(0, chunk.CellCount);
        Assert.AreEqual(1, chunk.Deaths);
        Assert.AreEqual(expectedStored, ledger.Flows.SoilReturn, 1e-5f);
        Assert.AreEqual(energyAtDeath, ledger.Flows.SoilReturn + ledger.Flows.CellDeath, 1e-5f);
        Assert.AreEqual(beforeCorner + expectedStored, humus[0], 1e-5f);
        Assert.AreEqual(beforeCenter, humus[centerSub], 1e-5f);
    }

    [Test]
    public void TryAddFruitCrossesChunkBorderWhenHomeCellAndChunkAreBlocked()
    {
        long keyA = Position2Int.Pack(0, 0);
        long keyB = Position2Int.Pack(1, 0);
        int edgeIdx = MapGenerator.TerrainSide - 1;
        Assert.IsTrue(_index.TryAddFruit(keyA, edgeIdx, 0, 16, out _));
        Assert.IsTrue(_index.TryAddFruit(keyA, edgeIdx - 1, 0, 16, out _));
        Assert.IsTrue(_index.TryAddFruit(keyA, edgeIdx + MapGenerator.TerrainSide, 0, 16, out _));
        Assert.IsTrue(_index.TryAddFruit(keyA, edgeIdx - 1 + MapGenerator.TerrainSide, 0, 16, out _));

        Assert.IsTrue(_index.TryAddFruit(keyA, edgeIdx, 1, 16, out float nutrition));
        Assert.GreaterOrEqual(nutrition, 0f);
        Assert.AreEqual(5, _index.FruitCount);
        Assert.AreEqual(5, _index.FoodCount);
        long placedInEast = Position2Int.Pack(MapGenerator.TerrainSide, 0);
        Assert.IsTrue(_index.TryGetKind(placedInEast, out FoodKind kind, out _) && kind == FoodKind.Plant);
    }

    [Test]
    public void ExplicitLoggingSamplesSpeciesAndUniformMassWithoutAPanel()
    {
        Assert.IsFalse(ColonyDebugSettings.Active.SimulationLogEnabled);
        Assert.IsFalse(_rules.BiosphereViewPanel);
        var debug = ScriptableObject.CreateInstance<ColonyDebugSettings>();
        typeof(ColonyDebugSettings).GetField("simulationLogEnabled", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(debug, true);
        ColonyDebugSettings.Bind(debug);
        try
        {
            SetField(_rules, "biosphereFoundersPerChunk", 0);
        SetField(_rules, "biosphereReseedRate", 0f);
        var substances = _rules.BiosphereSubstances;
        substances[5].reference = 1f;
        SetField(_rules, "biosphereSubstances", substances);
        SimulationRules.Bind(_rules);
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true };
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        system.Chunks[0].QueueSeed(0, 3f);
        system.RequestElementMass();
        system.Tick(0.5f, _index, ledger, 16);
        using var registry = new ColonyRegistry();
        registry.Add(float2.zero, null, 8);
        using var writer = new StringWriter();
        using var log = new SimulationLog(writer);
        log.Sample(10.0, registry, 0, ledger, null, null, biosphere: system, foodIndex: _index);
        Assert.IsFalse(system.IsPending);
        Assert.IsFalse(system.Chunks[1].Field.HasSpatialBuffers);
        string[] lines = writer.ToString().Split('\n');
        string[] header = lines[0].TrimEnd('\r').Split(',');
        string[] world = lines[1].TrimEnd('\r').Split(',');
        Assert.AreEqual(header.Length, world.Length);
        float Value(string name) => float.Parse(world[Array.IndexOf(header, name)], System.Globalization.CultureInfo.InvariantCulture);
        Assert.AreEqual(1f, Value("cell_count"));
        Assert.AreEqual(1f, Value("cell_species_alive"));
        Assert.AreEqual(1f, Value("cell_species_dominant_share"));
        float vectors = Chunks * system.Chunks[0].Field.CellCount;
        Assert.AreEqual(vectors * 2f, Value("chem_mass_c"), 0.1f);
        Assert.AreEqual(vectors * 5f, Value("chem_mass_h"), 0.1f);
        Assert.AreEqual(vectors * 2f, Value("chem_mass_o"), 0.1f);
        Assert.AreEqual(vectors, Value("chem_mass_n"), 0.1f);
        }
        finally
        {
            ColonyDebugSettings.Release();
            UnityEngine.Object.DestroyImmediate(debug);
        }
    }

    [Test]
    public void DeferredSlotsRefreshAfterExpansionAndChunkRemoval()
    {
        SetField(_rules, "biosphereFoundersPerChunk", 0);
        SetField(_rules, "biosphereReseedRate", 0f);
        SimulationRules.Bind(_rules);
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true };
        system.RequestElementMass();
        system.Tick(0.5f, _index, ledger, 16);
        Assert.IsTrue(system.IsPending);
        Assert.AreEqual(float4.zero, system.SampleElementMass());
        var first = system.Chunks[0];
        var last = system.Chunks[Chunks - 1];
        Assert.IsFalse(first.Field.HasSpatialBuffers);
        Assert.IsFalse(last.Field.HasSpatialBuffers);
        system.Tick(0.5f, _index, ledger, 16);
        Assert.IsTrue(system.IsPending);
        var field = last.Field.Current;
        Assert.IsFalse(system.IsPending, "a writable view must wait for the compact slot");
        field[0] = 2f;
        first.QueueSeed(0, 3f);
        system.Tick(0.5f, _index, ledger, 16);
        Assert.IsTrue(system.IsPending);
        Assert.IsTrue(first.Field.HasSpatialBuffers);
        _map.RemoveChunk(first.Key);
        system.Tick(0.5f, _index, ledger, 16);
        Assert.IsTrue(system.IsPending);
        system.CompletePending();
        Assert.AreEqual(Chunks - 1, system.ChunkCount);
        Assert.IsFalse(first.Field.IsCreated);
        Assert.AreSame(last, system.Chunks[0]);
        Assert.AreEqual(2f, last.Field.SubstanceTotal(0), 1e-4f);
        Assert.Greater(last.Field.Current[system.Table.Channels], 0f);
        Assert.AreEqual(0, system.CellCount);
        Assert.IsTrue(last.QueueSeed(0, 3f));
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        Assert.AreEqual(1, system.CellCount);
        Assert.Greater(last.Content[0], 0f);
    }

    [Test]
    public void SyncChunksPicksUpAddedAndRemovedChunksImmediately()
    {
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        Assert.AreEqual(Chunks, system.ChunkCount);

        long removedKey = Position2Int.Pack(0, 0);
        _map.RemoveChunk(removedKey);
        system.Tick(0.5f, _index, ledger, 16);
        Assert.AreEqual(Chunks - 1, system.ChunkCount);

        long addedKey = Position2Int.Pack(Side + 2, Side + 2);
        var extra = new ChunkData();
        float water = SimulationRules.Frame.WaterLevel;
        for (int i = 0; i < extra.HeightRaw.Length; i++)
        {
            float z = (((Side + 2) << 6) + i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
            extra.HeightRaw[i] = _map.Ravine.Elevation(z) + water + 1f;
        }
        try
        {
            _loaded[addedKey] = extra;
            var verField = typeof(MapGenerator).GetField("chunkSetVersion", BindingFlags.Instance | BindingFlags.NonPublic);
            verField.SetValue(_map, (int)verField.GetValue(_map) + 1);
            system.Tick(0.5f, _index, ledger, 16);
            Assert.AreEqual(Chunks, system.ChunkCount);
        }
        finally
        {
            _loaded.TryRemove(addedKey, out _);
            extra.Dispose();
        }
    }

    private static ChunkBiosphere ChunkAt(BiosphereSystem system, int x, int z)
    {
        long key = Position2Int.Pack(x, z);
        for (int i = 0; i < system.ChunkCount; i++) if (system.Chunks[i].Key == key) return system.Chunks[i];
        return null;
    }

    private static CellGene Gene(GeneSensor sensor, GeneAction action, float threshold, float rate = 0f)
        => new CellGene { sensor = sensor, compare = GeneCompare.Above, action = action, threshold = threshold, rate = rate };

    // One species with the given genome, no founders and no reseeding: the test places every cell.
    private void Quiet(params CellGene[] genome)
    {
        SetField(_rules, "biosphereFoundersPerChunk", 0);
        SetField(_rules, "biosphereReseedRate", 0f);
        var species = _rules.BiosphereSpecies;
        species[0].genome = genome;
        SetField(_rules, "cellSpecies", species);
        SimulationRules.Bind(_rules);
    }

    private static float ExpectedStock(float before, in EnergyFlows f)
        => before + f.CellSeed + f.CellSoilIntake + f.CellYield
         - f.CellBasal - f.CellDivision - f.CellFruitCost - (f.SoilReturn - f.CellEmigrantReturn + f.CellDeath) - f.CellEmigrate;

    private static int WorldX(ChunkBiosphere chunk, int cell) => (Position2Int.GetX(chunk.Key) << 6) + (chunk.Pos[cell] & 63);
    private static int WorldZ(ChunkBiosphere chunk, int cell) => (Position2Int.GetY(chunk.Key) << 6) + (chunk.Pos[cell] >> 6);

    [Test]
    public void ACellAtAChunkEdgeFoundsAMutatedCellInTheEmptyNeighbourChunkAfterTwoTicks()
    {
        SetField(_rules, "cellMutationChance", 1f);
        SetField(_rules, "cellMutationSigma", 0.2f);
        Quiet(Gene(GeneSensor.Timer, GeneAction.Divide, 0.3f));
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        var west = ChunkAt(system, 3, 3);
        var east = ChunkAt(system, 4, 3);
        west.FillLand(0);
        east.FillLand(1);
        int edge = 10 * 64 + 63;
        west.Land[edge] = 1;
        west.QueueSeed(edge, 8f);
        float before = system.EnergyStock;
        ledger.Flows = default;

        system.Tick(0.5f, _index, ledger, 16);
        Assert.AreEqual(1, west.CellCount, "the child left the chunk");
        Assert.AreEqual(0, east.CellCount, "and lands on the next tick");
        Assert.AreEqual(1, system.Emigrated);
        system.Tick(0.5f, _index, ledger, 16);

        Assert.AreEqual(1, east.CellCount);
        Assert.AreEqual(2, system.CellCount);
        Assert.AreEqual(0, east.Pos[0] & 63, "the first column of the east chunk");
        Assert.That(east.Pos[0] >> 6, Is.InRange(9, 11));
        Assert.AreEqual(0, system.EmigrantRefused);
        Assert.AreEqual(GeneAction.Divide, east.GeneAt(0, 0).action);
        Assert.AreNotEqual(west.GeneAt(0, 0).threshold, east.GeneAt(0, 0).threshold, "the child carries a mutated copy");
        Assert.AreEqual(ExpectedStock(before, in ledger.Flows), system.EnergyStock, 1e-3f * math.max(1f, system.EnergyStock));
    }

    [Test]
    public void AnEmigrantThatTheTargetRefusesReturnsItsEnergyToTheSoilAndTheLedgerBalances()
    {
        Quiet(Gene(GeneSensor.Timer, GeneAction.Divide, 0.3f));
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        var west = ChunkAt(system, 3, 3);
        var east = ChunkAt(system, 4, 3);
        west.FillLand(0);
        east.FillLand(0);
        int edge = 10 * 64 + 63;
        west.Land[edge] = 1;
        west.QueueSeed(edge, 8f);
        float before = system.EnergyStock;
        ledger.Flows = default;

        system.Tick(0.5f, _index, ledger, 16);
        system.Tick(0.5f, _index, ledger, 16);

        ref var f = ref ledger.Flows;
        Assert.AreEqual(0, east.CellCount);
        Assert.AreEqual(1, system.CellCount);
        Assert.AreEqual(1, system.EmigrantRefused);
        Assert.Greater(f.CellEmigrate, 0f);
        Assert.AreEqual(f.CellEmigrate * SimulationRules.Frame.SoilReturnFraction, f.CellEmigrantReturn, 1e-4f);
        Assert.AreEqual(ExpectedStock(before, in f), system.EnergyStock, 1e-3f * math.max(1f, system.EnergyStock));
    }

    [Test]
    public void ASporeLandsAtTheRuleDistanceAndPaysItsCost()
    {
        SetField(_rules, "biosphereSporeMaxCells", 100f);
        Quiet(Gene(GeneSensor.Timer, GeneAction.Spore, 0.3f, 1f));
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        for (int i = 0; i < system.ChunkCount; i++) system.Chunks[i].FillLand(1);
        var home = ChunkAt(system, 3, 3);
        home.QueueSeed(32 * 64 + 32, 5f);
        float before = system.EnergyStock;
        ledger.Flows = default;

        system.Tick(0.5f, _index, ledger, 16);
        Assert.AreEqual(1, system.Spores);
        Assert.AreEqual(0, system.Emigrated, "a spore is not a border crossing");
        Assert.AreEqual(SimulationRules.Frame.Biosphere.SporeCost, ledger.Flows.CellDivision, 1e-5f);
        system.Tick(0.5f, _index, ledger, 16);

        Assert.AreEqual(2, system.CellCount);
        int homeX = 3 * 64 + 32, homeZ = 3 * 64 + 32;
        float found = -1f;
        for (int i = 0; i < system.ChunkCount; i++)
        {
            var chunk = system.Chunks[i];
            for (int c = 0; c < chunk.CellCount; c++)
            {
                int x = WorldX(chunk, c), z = WorldZ(chunk, c);
                if (x == homeX && z == homeZ) continue;
                found = math.sqrt((x - homeX) * (x - homeX) + (z - homeZ) * (z - homeZ));
            }
        }
        Assert.That(found, Is.InRange(99f, 101f), "rate × biosphereSporeMaxCells, up to the rounding to a cell");
        Assert.AreEqual(ExpectedStock(before, in ledger.Flows), system.EnergyStock, 1e-3f * math.max(1f, system.EnergyStock));
    }

    [Test]
    public void ASporeToAnUnloadedChunkReturnsItsEnergyToTheSoil()
    {
        SetField(_rules, "biosphereSporeMaxCells", 4000f);
        Quiet(Gene(GeneSensor.Timer, GeneAction.Spore, 0.3f, 1f));
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        var home = ChunkAt(system, 3, 3);
        home.FillLand(1);
        home.QueueSeed(32 * 64 + 32, 5f);
        float before = system.EnergyStock;
        ledger.Flows = default;

        system.Tick(0.5f, _index, ledger, 16);
        system.Tick(0.5f, _index, ledger, 16);

        ref var f = ref ledger.Flows;
        Assert.AreEqual(1, system.CellCount, "no chunk 4000 cells away is loaded");
        Assert.AreEqual(1, system.Spores);
        Assert.AreEqual(1, system.EmigrantRefused);
        Assert.Greater(f.CellEmigrate, 0f);
        Assert.AreEqual(f.CellEmigrate * SimulationRules.Frame.SoilReturnFraction, f.CellEmigrantReturn, 1e-4f);
        Assert.AreEqual(ExpectedStock(before, in f), system.EnergyStock, 1e-3f * math.max(1f, system.EnergyStock));
    }

    private (int cells, int divisions, float stock) RunScaled(float scale, int ticks)
    {
        SetField(_rules, "biosphereTimeScale", scale);
        Quiet(Gene(GeneSensor.Timer, GeneAction.Divide, 0.9f));
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        ChunkAt(system, 3, 3).FillLand(1);
        ChunkAt(system, 3, 3).QueueSeed(32 * 64 + 32, 8f);
        for (int t = 0; t < ticks; t++) system.Tick(0.5f, _index, ledger, 16);
        return (system.CellCount, system.Divisions, system.EnergyStock);
    }

    [Test]
    public void OneTickAtTimeScaleTwoEqualsTwoTicksAtTimeScaleOne()
    {
        var slow = RunScaled(1f, 2);
        var fast = RunScaled(2f, 1);

        Assert.AreEqual(2, slow.cells);
        Assert.AreEqual(slow.cells, fast.cells);
        Assert.AreEqual(1, slow.divisions);
        Assert.AreEqual(slow.divisions, fast.divisions);
        Assert.AreEqual(slow.stock, fast.stock, 1e-3f * slow.stock);
    }

    [Test]
    public void TheTimeScaleIsARuleBetweenTheBounds()
    {
        SetField(_rules, "biosphereTimeScale", 100f);
        Assert.AreEqual(8f, _rules.BuildBiosphereParams().TimeScale);
        SetField(_rules, "biosphereTimeScale", 0f);
        Assert.AreEqual(0.1f, _rules.BuildBiosphereParams().TimeScale);
    }

    [Test]
    public void ContestedChunksAreCountedInTheLogColumns()
    {
        var debug = ScriptableObject.CreateInstance<ColonyDebugSettings>();
        typeof(ColonyDebugSettings).GetField("simulationLogEnabled", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(debug, true);
        ColonyDebugSettings.Bind(debug);
        try
        {
            var species = _rules.BiosphereSpecies;
        species[0].genome = new CellGene[0];
        species[1].genome = new CellGene[0];
        SetField(_rules, "cellSpecies", species);
        SetField(_rules, "biosphereFoundersPerChunk", 0);
        SetField(_rules, "biosphereReseedRate", 0f);
        SimulationRules.Bind(_rules);
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.5f, _index, ledger, 16);
        ChunkAt(system, 1, 1).FillLand(1);
        ChunkAt(system, 2, 2).FillLand(1);
        ChunkAt(system, 1, 1).QueueSeed(100, 3f, 0);
        ChunkAt(system, 1, 1).QueueSeed(200, 3f, 1);
        ChunkAt(system, 2, 2).QueueSeed(100, 3f, 0);
        ChunkAt(system, 2, 2).QueueSeed(200, 3f, 0);
        system.Tick(0.5f, _index, ledger, 16);

        Assert.AreEqual(1, system.ChunksContested);

        using var registry = new ColonyRegistry();
        registry.Add(float2.zero, null, 8);
        using var writer = new StringWriter();
        using var log = new SimulationLog(writer);
        log.Sample(10.0, registry, 0, ledger, null, null, biosphere: system, foodIndex: _index);
        string[] lines = writer.ToString().Split('\n');
        string[] header = lines[0].TrimEnd('\r').Split(',');
        string[] world = lines[1].TrimEnd('\r').Split(',');
        Assert.AreEqual(header.Length, world.Length);
        string Value(string name) => world[Array.IndexOf(header, name)];
        Assert.AreEqual("1", Value("cell_chunks_contested"));
        Assert.AreEqual("0", Value("cell_emigrated"));
        Assert.AreEqual("0", Value("cell_emigrant_refused"));
        Assert.AreEqual("0", Value("cell_spores"));
        }
        finally
        {
            ColonyDebugSettings.Release();
            UnityEngine.Object.DestroyImmediate(debug);
        }
    }
}
