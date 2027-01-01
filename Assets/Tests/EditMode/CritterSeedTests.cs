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
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class CritterSeedTests
{
    private static readonly long Key = Position2Int.Pack(0, 0);

    private SimulationRules _rules;
    private SimulationRules _oldRules;
    private string _worldId;
    private ChunkStore _store;
    private ObjectInfoRegistry _catalog;
    private ObjectInfo _meat;
    private ObjectInfo _plant;
    private GameObject _go;
    private MapGenerator _map;
    private ChunkData _chunk;
    private LongDictionary<ChunkData> _loaded;
    private ChunkFoodIndex _index;
    private CritterParams _p;

    [SetUp]
    public void SetUp()
    {
        _worldId = "critter_seed_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, 7);
        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = MakeFood(1, FoodKind.Meat);
        _plant = MakeFood(2, FoodKind.Plant);
        _catalog.objectInfos.Add(_meat);
        _catalog.objectInfos.Add(_plant);
        _catalog.Rebuild();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        TestRules.LeversOff(_rules);
        TestRules.StrainsOff(_rules);
        _oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        SimulationRules.Bind(_rules);

        _go = new GameObject("critter seed test");
        _map = _go.AddComponent<MapGenerator>();
        _loaded = _map.TestChunks;
        _chunk = new ChunkData();
        float water = SimulationRules.Frame.WaterLevel;
        for (int i = 0; i < _chunk.HeightRaw.Length; i++)
        {
            float z = (i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
            _chunk.HeightRaw[i] = _map.Ravine.Elevation(z) + water + 1f;
        }
        _loaded[Key] = _chunk;
        _index = new ChunkFoodIndex(_map, _catalog);

        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.Wander = 0f;
    }

    [TearDown]
    public void TearDown()
    {
        if (_loaded.TryRemove(Key, out _)) _chunk.Dispose();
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

    private static ObjectInfo MakeFood(ushort id, FoodKind kind)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        info.ConfigureFoodForTests(kind);
        return info;
    }

    private sealed class RecordingSink : ISeedSink
    {
        public int Count;
        public int Species = -1;
        public float Energy;
        public float2 At;
        public readonly CellGene[] Genes = new CellGene[CellProgram.GenomeSize];

        public bool TryPlantSeed(float2 position, CellGene[] genes, int offset, int species, float energy)
        {
            Count++;
            Species = species;
            Energy = energy;
            At = position;
            Array.Copy(genes, offset, Genes, 0, CellProgram.GenomeSize);
            return true;
        }
    }

    private static NativeArray<CellGene> Genome(Allocator allocator)
    {
        var genes = new NativeArray<CellGene>(CellProgram.GenomeSize, allocator);
        for (int g = 0; g < genes.Length; g++)
        {
            var gene = default(CellGene);
            gene.threshold = 0.1f * (g + 1);
            gene.rate = 0.25f * (g + 2);
            genes[g] = gene;
        }
        return genes;
    }

    private bool GrowFruit(out float2 at, out float nutrition)
    {
        using var genes = Genome(Allocator.Temp);
        at = default;
        if (!_index.TryAddFruit(Key, 100, 2, int.MaxValue, out nutrition, genes, 0, 3, true)) return false;
        long[] cells = new long[4];
        Assert.AreEqual(1, _index.CopyFruitCells(ref cells));
        at = ChunkFoodIndex.CellCenter(cells[0]);
        return true;
    }

    [Test]
    public void BiologicalBirdsPayForFlightAndDoNotRespawn()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(SimulationRules).GetField("birdEcology", flags).SetValue(_rules, true);
        typeof(SimulationRules).GetField("birdFounders", flags).SetValue(_rules, 1);
        typeof(SimulationRules).GetField("birdLifespan", flags).SetValue(_rules, 2f);
        SimulationRules.Bind(_rules);
        var ledger = new EnergyLedger();
        var food = new ColonyFood(ledger);
        food.Bind(_index, 0f);
        food.TickBirds(1f, in SimulationRules.Frame);
        Assert.AreEqual(1, ledger.Birds);
        Assert.Greater(ledger.Flows.BirdDrain, 0f);
        Assert.AreEqual(ledger.Flows.BirdSeed - ledger.Flows.BirdDrain, ledger.StockBirds, 1e-5f);
        food.TickBirds(1f, in SimulationRules.Frame);
        food.TickBirds(1f, in SimulationRules.Frame);
        Assert.AreEqual(0, ledger.Birds);
        Assert.AreEqual(1f, ledger.Flows.BirdDied);
        food.Dispose();
    }

    [Test]
    public void DroppedSeedKeepsTheGenomeOfTheProducingCell()
    {
        var sink = new RecordingSink();
        _index.Seeds = sink;
        Assert.IsTrue(GrowFruit(out float2 at, out float nutrition));
        Assert.AreEqual(1, _index.Origins.Live);

        Assert.IsTrue(_index.TryEatNear(at, true, true, out float eaten, out bool wasFruit, out int origin));
        Assert.IsTrue(wasFruit);
        Assert.GreaterOrEqual(origin, 0);
        Assert.AreEqual(nutrition, eaten, 1e-5f);

        var gut = SeedGut.Empty;
        var flows = default(EnergyFlows);
        float seed = CreatureCore.TakeSeed(ref gut, _index, origin, eaten, in SimulationRules.Frame, ref flows);
        Assert.AreEqual(eaten * SimulationRules.Frame.CellSeedShare, seed, 1e-5f);
        Assert.IsTrue(gut.Held);
        Assert.AreEqual(seed, flows.GutHold, 1e-6f);

        Assert.IsFalse(CreatureCore.SeedDue(ref gut, SimulationRules.Frame.CellSeedGutSeconds - 1f));
        Assert.IsTrue(CreatureCore.SeedDue(ref gut, 1f));
        CreatureCore.DropSeed(ref gut, at, _index, true, ref flows);

        Assert.AreEqual(1, sink.Count);
        Assert.AreEqual(3, sink.Species);
        Assert.AreEqual(seed, sink.Energy, 1e-6f);
        using var expected = Genome(Allocator.Temp);
        for (int g = 0; g < CellProgram.GenomeSize; g++)
        {
            Assert.AreEqual(expected[g].threshold, sink.Genes[g].threshold, $"threshold {g}");
            Assert.AreEqual(expected[g].rate, sink.Genes[g].rate, $"rate {g}");
        }
        Assert.IsFalse(gut.Held);
        Assert.AreEqual(0, _index.Origins.Live, "the block is freed once the seed is dropped");
        Assert.AreEqual(0f, flows.GutRelease);
    }

    [Test]
    public void MutatedFruitSurvivesItsSourceAndReplantsWithItsOwnProgram()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(SimulationRules).GetField("biosphereFoundersPerChunk", flags).SetValue(_rules, 0);
        typeof(SimulationRules).GetField("biosphereReseedRate", flags).SetValue(_rules, 0f);
        SimulationRules.Bind(_rules);
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules);
        system.Tick(0.01f, _index, ledger, 16);
        var p = _rules.BuildBiosphereParams();
        p.MutationChance = 1f;
        p.DivideEnergy = 7f;
        p.UptakeRate = 0f;
        var view = system.Table.View;
        var expected = new CellGene[CellProgram.GenomeSize];
        var gut = SeedGut.Empty;
        var flows = default(EnergyFlows);
        float2 at;
        using (var source = new ChunkBiosphere(Key, in p, in view))
        using (var founder = Genome(Allocator.Persistent))
        {
            var genes = founder;
            genes[0] = new CellGene { sensor = GeneSensor.Always, action = GeneAction.SetType, arg = 2, rate = 1f };
            genes[1] = new CellGene { sensor = GeneSensor.Always, action = GeneAction.Divide };
            source.FillLand(1);
            source.QueueSeed(100, 9f);
            source.Schedule(in view, in p, founder, 0.1f, 0f, 23u, default).Complete();
            Assert.AreEqual(2, source.CellCount);
            source.Energy[1] = 9f;
            source.FruitTimer[1] = 25f;
            source.Schedule(in view, in p, founder, 0.1f, 0f, 31u, default).Complete();
            Assert.AreEqual(1, source.FruitCount);
            for (int g = 0; g < expected.Length; g++) expected[g] = source.GeneAt(1, g);
            Assert.AreNotEqual(genes[0].rate, expected[0].rate);
            Assert.IsTrue(_index.TryAddFruit(Key, source.Fruit[0].Pos, 2, 16, out _, source.FruitGenes, 0, source.Fruit[0].Species, true));
            long[] cells = new long[4];
            Assert.AreEqual(1, _index.CopyFruitCells(ref cells));
            at = ChunkFoodIndex.CellCenter(cells[0]);
            Assert.IsTrue(_index.TryEatNear(at, true, true, out float eaten, out _, out int origin));
            CreatureCore.TakeSeed(ref gut, _index, origin, eaten, in SimulationRules.Frame, ref flows);
            Assert.IsTrue(gut.Held);
        }

        CreatureCore.DropSeed(ref gut, at, _index, true, ref flows);
        Assert.AreEqual(0, _index.Origins.Live);
        system.Tick(0.01f, _index, ledger, 16);
        Assert.AreEqual(1, system.CellCount);
        var target = system.Chunks[0];
        Assert.AreEqual(2, target.Type[0]);
        for (int g = 0; g < expected.Length; g++) Assert.AreEqual(expected[g], target.GeneAt(0, g));

        Assert.IsTrue(system.TryPlantSeed(at, expected, 0, 0, 1f));
        ledger.Flows = default;
        system.Tick(0.01f, _index, ledger, 16);
        Assert.AreEqual(1f, target.Sums[CellTally.Rejected]);
        Assert.AreEqual(SimulationRules.Frame.SoilReturnFraction, ledger.Flows.GutRelease, 1e-5f);
        Assert.AreEqual(ledger.Flows.GutRelease, ledger.Flows.SoilReturn);

        int revision = system.Revision;
        _map.RemoveChunk(Key);
        system.Tick(0.01f, _index, ledger, 16);
        Assert.AreEqual(0, system.ChunkCount);
        Assert.AreEqual(0, system.CellCount);
        Assert.Greater(system.Revision, revision);
    }

    [Test]
    public void ARefusedOrOrphanedSeedReturnsItsEnergyToTheSoil()
    {
        _index.RestoreLoadedChunk(Key);
        Assert.IsTrue(GrowFruit(out float2 at, out _));
        Assert.IsTrue(_index.TryEatNear(at, true, true, out float eaten, out _, out int origin));

        var gut = SeedGut.Empty;
        var flows = default(EnergyFlows);
        float seed = CreatureCore.TakeSeed(ref gut, _index, origin, eaten, in SimulationRules.Frame, ref flows);
        float before = _index.HumusAt(at);

        CreatureCore.DropSeed(ref gut, at, _index, false, ref flows);

        float returned = _index.HumusAt(at) - before;
        Assert.AreEqual(seed * SimulationRules.Frame.SoilReturnFraction, returned, 1e-5f);
        Assert.AreEqual(returned, flows.GutRelease, 1e-6f);
        Assert.AreEqual(returned, flows.SoilReturn, 1e-6f);
        Assert.AreEqual(0, _index.Origins.Live);
    }

    [Test]
    public void ABodyWithAFullGutEatsTheWholeFruit()
    {
        var gut = new SeedGut { Block = 7, Timer = 5f, Energy = 1f };
        var flows = default(EnergyFlows);
        var site = new CritterTestEnvironment();
        float seed = CreatureCore.TakeSeed(ref gut, site, 3, 10f, in SimulationRules.Frame, ref flows);
        Assert.AreEqual(0f, seed);
        Assert.AreEqual(7, gut.Block, "the held seed stays");
        Assert.AreEqual(1, site.Freed, "the new fruit's origin block is freed, not leaked");
        Assert.AreEqual(0f, flows.GutHold);
    }

    private static int AddEater(CritterSystem system, float2 at, float dietFruit, float dietCarrion)
    {
        int c = CritterLifecycleTests.AddCritter(system, 0, at, 1f);
        var genome = system.Store.Genome;
        int g0 = CritterStore.GenomeOffset(c);
        for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Eat)] = 10f;
        genome[g0 + CritterGenome.IdxDietPlant] = 0f;
        genome[g0 + CritterGenome.IdxDietFruit] = dietFruit;
        genome[g0 + CritterGenome.IdxDietMeat] = 0f;
        genome[g0 + CritterGenome.IdxDietCarrion] = dietCarrion;
        genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;
        return c;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FruitEnergyIsConservedThroughDropAndDeath(bool plantAccepts)
    {
        var env = new CritterTestEnvironment { Food = 1000f, FruitOriginBlock = 5, PlantAccepts = plantAccepts };
        var ledger = new EnergyLedger();
        using var system = new CritterSystem(env, ledger, _rules.CritterSpecies, _p.Capacity, 4);
        AddEater(system, CritterStore.CenterOf(new int2(10, 10)), 1f, 0f);

        void Sample() => ledger.Sample(0f, 0f, env.Food, env.Corpses, env.Soil, 0f, 0f, system.EnergyStock);

        system.Step(0.25f, in _p);
        Sample();
        system.Step(0.25f, in _p);
        Sample();
        Assert.AreEqual(0f, ledger.Residual, 1e-3f, "eating a fruit");

        float share = SimulationRules.Frame.CellSeedShare;
        Assert.AreEqual(CritterTestEnvironment.Nutrition * share, system.Store.GutEnergy[0], 1e-4f);
        Assert.AreEqual(5, system.Store.GutBlock[0]);
        Assert.AreEqual(CritterTestEnvironment.Nutrition * share, ledger.Window.GutHold, 1e-4f);

        ledger.Flows.FoodSpawn -= env.Food;
        env.Food = 0f;
        system.Step(SimulationRules.Frame.CellSeedGutSeconds + 1f, in _p);
        Sample();
        Assert.AreEqual(0f, ledger.Residual, 1e-3f, "dropping the seed");
        Assert.AreEqual(-1, system.Store.GutBlock[0]);
        Assert.AreEqual(plantAccepts ? 1 : 0, env.Planted);
        if (!plantAccepts) Assert.Greater(ledger.Last.GutRelease, 0f);
    }

    [Test]
    public void ACrittersDeathReleasesItsSeed()
    {
        var env = new CritterTestEnvironment { Food = 1000f, FruitOriginBlock = 5 };
        var ledger = new EnergyLedger();
        using var system = new CritterSystem(env, ledger, _rules.CritterSpecies, _p.Capacity, 4);
        AddEater(system, CritterStore.CenterOf(new int2(10, 10)), 1f, 0f);

        void Sample() => ledger.Sample(0f, 0f, env.Food, env.Corpses, env.Soil, 0f, 0f, system.EnergyStock);

        system.Step(0.25f, in _p);
        Sample();
        env.Food = 0f;
        system.Step(0.25f, in _p);
        Sample();
        Assert.GreaterOrEqual(system.Store.GutBlock[0], 0);

        float energy = system.Store.GutEnergy[0];
        Assert.IsTrue(system.TryStrike(system.Store.Pos[0], 4f, 1000f, 0f, in _p, out _));
        Sample();
        Assert.AreEqual(0f, ledger.Residual, 1e-3f, "the carrier is struck down");
        Assert.AreEqual(1, env.Freed, "the origin block is freed with the carrier");
        Assert.AreEqual(energy * CritterTestEnvironment.SoilFraction, ledger.Last.GutRelease, 1e-4f);
    }

    [Test]
    public void ACritterAndAnAgentCarrySeedsByTheSameFormula()
    {
        var env = new CritterTestEnvironment { Food = 1000f, FruitOriginBlock = 5 };
        var ledger = new EnergyLedger();
        using var system = new CritterSystem(env, ledger, _rules.CritterSpecies, _p.Capacity, 4);
        AddEater(system, CritterStore.CenterOf(new int2(10, 10)), 1f, 0f);
        system.Step(0.25f, in _p);

        var agentGut = SeedGut.Empty;
        var flows = default(EnergyFlows);
        var agentSite = new CritterTestEnvironment();
        float agentSeed = CreatureCore.TakeSeed(ref agentGut, agentSite, 5, CritterTestEnvironment.Nutrition, in SimulationRules.Frame, ref flows);

        Assert.Greater(agentSeed, 0f);
        Assert.AreEqual(agentSeed, system.Store.GutEnergy[0], 1e-6f);
        Assert.AreEqual(agentGut.Timer, system.Store.GutTimer[0], 0.5f);
        Assert.AreEqual(agentGut.Block, system.Store.GutBlock[0]);
    }

    [Test]
    public void CarrionTheCrittersTakeIsGoneForTheAgents()
    {
        _index.RestoreLoadedChunk(Key);
        var payload = default(ViralPayload);
        float2 at = new float2(20f, 20f);
        Assert.IsTrue(_index.TryAddCorpse(at, 4f, ref payload, false));
        Assert.IsTrue(_index.TryFindNearestFood(at.x, at.y, 6f, out long cell, out _, 0), "an agent sees the corpse");

        float eaten = 0f;
        for (int bite = 0; bite < 20 && _index.TryEatCarrion(at, out float e); bite++) eaten += e;

        Assert.Greater(eaten, 0f);
        Assert.IsFalse(_index.TryClaim(cell, null, 0d, out FoodClaim claim), "nothing is left for an agent to claim");
    }

    [Test]
    public void ACarrionEaterTakesFromTheCorpsesAndTheLedgerStaysClosed()
    {
        var env = new CritterTestEnvironment { Corpses = 50f, Food = 0f };
        var ledger = new EnergyLedger();
        using var system = new CritterSystem(env, ledger, _rules.CritterSpecies, _p.Capacity, 4);
        AddEater(system, CritterStore.CenterOf(new int2(10, 10)), 0f, 1f);

        void Sample() => ledger.Sample(0f, 0f, env.Food, env.Corpses, env.Soil, 0f, 0f, system.EnergyStock);

        system.Step(0.25f, in _p);
        Sample();
        float before = env.Corpses;
        system.Step(0.25f, in _p);
        Sample();

        Assert.Less(env.Corpses, before, "the critter ate carrion");
        Assert.Greater(system.Store.Energy[0], 1f, "and gained from it");
        Assert.AreEqual(0f, ledger.Residual, 1e-3f);
    }
}
