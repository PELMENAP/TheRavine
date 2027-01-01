using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Critters;
using TheRavine.Extensions;

[TestFixture(false)]
[TestFixture(true)]
[Category("Core")]
public class CritterLifecycleTests
{
    private readonly bool _deferred;
    private SimulationRules _rules;
    private CritterParams _p;
    private CritterTestEnvironment _env;
    private EnergyLedger _ledger;
    private CritterSystem _system;

    public CritterLifecycleTests(bool deferred) => _deferred = deferred;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _env = new CritterTestEnvironment { Food = 2000f };
        _ledger = new EnergyLedger();
    }

    [TearDown]
    public void TearDown()
    {
        _system?.Dispose();
        _system = null;
        TestRules.Release(_rules);
    }

    private CritterSystem Make(int maxObservers = 4)
        => _system = new CritterSystem(_env, _ledger, _rules.CritterSpecies, _p.Capacity, maxObservers) { Deferred = _deferred };

    private void Run(CritterSystem system, float dt)
    {
        system.Step(dt, in _p);
        system.CompletePending();
    }

    private void Sample()
        => _ledger.Sample(0f, 0f, _env.Food, _env.Corpses, _env.Soil, 0f, 0f, _system.EnergyStock);

    [Test]
    public void TheDeadAreRemovedAndTheCountsMatchTheStore()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        var system = Make();
        Run(system, 0.25f);

        for (int k = 0; k < 40; k++)
        {
            int c = AddCritter(system, k % 3, CritterStore.CenterOf(new int2(k, 5)), k % 2 == 0 ? 20f : 1e-4f);
            var genome = system.Store.Genome;
            // No outputs: nobody walks, attacks or breeds.
            for (int g = 0; g < CritterGenome.ControllerCount; g++) genome[CritterStore.GenomeOffset(c) + g] = 0f;
        }
        Run(system, 0.25f);

        Assert.AreEqual(20, system.Count);
        Assert.AreEqual(20, system.DiedHunger);
        var counts = new int[CritterGenome.MaxSpecies];
        for (int i = 0; i < system.Count; i++)
        {
            Assert.AreEqual(CritterState.Alive, system.Store.State[i]);
            counts[system.Store.Species[i]]++;
        }
        CollectionAssert.AreEqual(counts, system.SpeciesCounts);
        Assert.IsTrue(system.World.TryGetSlot(Position2Int.Pack(0, 0), out int slot));
        Assert.AreEqual(20, system.World.ChunkCount[slot]);
    }

    [Test]
    public void LedgerIdentityHoldsOverManyTicks()
    {
        _p.FoundersPerChunk = 6;
        _p.ReseedRate = 0.2f;
        _p.ReseedMaxPerChunk = 30;
        var system = Make();

        Run(system, 0.25f);
        Sample();

        for (int tick = 0; tick < 200; tick++)
        {
            _env.Food += 20f;
            _ledger.Flows.FoodSpawn += 20f;
            Run(system, 0.25f);
            Sample();

            float tolerance = 0.05f + 1e-5f * _ledger.Stock;
            Assert.LessOrEqual(math.abs(_ledger.Residual), tolerance, $"energy residual at tick {tick}");
            Assert.LessOrEqual(math.abs(_ledger.SoilResidual), tolerance, $"soil residual at tick {tick}");
        }
        Assert.Greater(system.Seeded, 0);
    }

    private void PullEveryLever()
    {
        _p.FoodSearchTicks = 2;
        _p.ThinkTicks = 2;
        _p.TreadSample = 4;
        _p.FarTicks = 4;
        _p.FarDistance = 100f;
    }

    private static readonly float2 InFirstChunk = new(10f, 10f);

    [Test]
    public void LedgerIdentityHoldsWithEveryLever()
    {
        PullEveryLever();
        _p.FoundersPerChunk = 6;
        _p.ReseedRate = 0.2f;
        _p.ReseedMaxPerChunk = 30;
        _env.Keys = CritterTestEnvironment.ChunkBlock(3);
        var system = Make();
        system.Observers = new FixedObservers(InFirstChunk);

        Run(system, 0.25f);
        Sample();

        for (int tick = 0; tick < 200; tick++)
        {
            _env.Food += 60f;
            _ledger.Flows.FoodSpawn += 60f;
            Run(system, 0.25f);
            Sample();

            float tolerance = 0.05f + 1e-5f * _ledger.Stock;
            Assert.LessOrEqual(math.abs(_ledger.Residual), tolerance, $"energy residual at tick {tick}");
            Assert.LessOrEqual(math.abs(_ledger.SoilResidual), tolerance, $"soil residual at tick {tick}");
        }
        Assert.Greater(system.Count, 0);
    }

    // A critter that does nothing but live, or eat when it has a bias for it.
    private int AddStill(CritterSystem system, int2 cell, float energy, float eat = 0f)
    {
        int c = AddCritter(system, 0, CritterStore.CenterOf(cell), energy);
        var genome = system.Store.Genome;
        for (int g = 0; g < CritterGenome.ControllerCount; g++) genome[CritterStore.GenomeOffset(c) + g] = 0f;
        genome[CritterStore.GenomeOffset(c) + CritterGenome.BiasIndex(CritterOutput.Eat)] = eat;
        return c;
    }

    [Test]
    public void AFarCritterLivesTheSameSecondsInFewerSteps()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.FarTicks = 4;
        _p.FarDistance = 100f;
        _env.Keys = CritterTestEnvironment.ChunkBlock(3);
        var system = Make();
        system.Observers = new FixedObservers(InFirstChunk);
        Run(system, 0.25f);

        int near = AddStill(system, new int2(5, 5), 20f);
        int far = AddStill(system, new int2(2 * 64 + 5, 2 * 64 + 5), 20f);
        int nearSteps = 0, farSteps = 0;
        const int ticks = 16;
        for (int t = 1; t <= ticks; t++)
        {
            Run(system, 0.25f);
            if (system.Store.LivedTicks[near] > 0) nearSteps++;
            if (system.Store.LivedTicks[far] > 0) farSteps++;
            Assert.AreEqual(t * 0.25f, system.Store.Age[near], 1e-4f);
            Assert.AreEqual(t * 0.25f, system.Store.Age[far] + system.Store.Owed[far], 1e-4f, "no second is lost");
        }
        Assert.AreEqual(ticks, nearSteps);
        Assert.AreEqual(ticks / 4, farSteps);
        float perSecond = (20f - system.Store.Energy[near]) / system.Store.Age[near];
        Assert.Greater(perSecond, 0f);
        Assert.AreEqual(perSecond, (20f - system.Store.Energy[far]) / system.Store.Age[far], 1e-3f * perSecond, "the same drain per second");

        system.Observers = null;
        Run(system, 0.25f);
        Assert.AreEqual(0f, system.Store.Owed[far], "without an observer source every critter catches up");
        Assert.AreEqual(system.Store.Age[near], system.Store.Age[far], 1e-4f);
    }

    [Test]
    public void ADecisionIsMadeOncePerThinkTicks()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.ThinkTicks = 2;
        var system = Make();
        Run(system, 0.25f);
        int c = AddStill(system, new int2(5, 5), 20f);
        Run(system, 0.25f);
        Assert.AreEqual(1, system.Store.Thinks[c], "a new critter thinks at once");
        Run(system, 0.25f);

        int thoughts = 0;
        for (int t = 0; t < 8; t++)
        {
            Run(system, 0.25f);
            thoughts += system.Store.Thinks[c];
        }
        Assert.AreEqual(4, thoughts);

        var flee = system.Store.Flee;
        for (int t = 0; t < 4; t++)
        {
            flee[c] = 1;
            Run(system, 0.25f);
            Assert.AreEqual(1, system.Store.Thinks[c], "a fleeing critter thinks every tick");
        }
    }

    [Test]
    public void FoodIsSearchedOncePerFoodSearchTicks()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.EnergyPerSize = 4000f;
        _p.FoodSearchTicks = 2;
        var system = Make();
        Run(system, 0.25f);
        AddStill(system, new int2(5, 5), 20f, 5f);
        Run(system, 0.25f);
        Run(system, 0.25f);

        float before = _env.Food;
        for (int t = 0; t < 8; t++) Run(system, 0.25f);
        Assert.AreEqual(4f * CritterTestEnvironment.Nutrition, before - _env.Food, 1e-3f);
    }

    [Test]
    public void SampledWalkersTreadForAllOfThem()
    {
        const int count = 4000;
        using var store = new CritterStore(count);
        for (int i = 0; i < count; i++) store.AddCell(new int2(i & 63, i >> 6), 0, 0, 1f);
        var moved = store.Moved;
        var lived = store.Lived;
        for (int i = 0; i < count; i++) { moved[i] = 1; lived[i] = 0.25f; }

        using var guts = new NativeArray<int>(count, Allocator.TempJob);
        using var breeders = new NativeArray<int>(count, Allocator.TempJob);
        using var index = new NativeArray<int>(count, Allocator.TempJob);
        using var cells = new NativeArray<int2>(count, Allocator.TempJob);
        using var speed = new NativeArray<float>(count, Allocator.TempJob);
        using var body = new NativeArray<float>(count, Allocator.TempJob);
        using var seconds = new NativeArray<float>(count, Allocator.TempJob);
        using var fled = new NativeArray<float2>(count, Allocator.TempJob);
        using var counts = new NativeArray<int>(CritterAfterFeedingJob.Slots, Allocator.TempJob);
        new CritterAfterFeedingJob
        {
            State = store.State, Intent = store.Intent, Energy = store.Energy, Genome = store.Genome, GutBlock = store.GutBlock,
            Moved = moved, Cell = store.Cell, Speed = store.Speed, Ground = store.Ground, Flee = store.Flee, Pos = store.Pos, Lived = lived,
            Guts = guts, Breeders = breeders, TreadIndex = index, TreadCell = cells, TreadSpeed = speed, TreadBody = body,
            TreadSeconds = seconds, FledAt = fled, Counts = counts,
            EnergyPerSize = 80f, TreadSample = 4, Seed = 7u, Count = count,
        }.Run();

        int walkers = counts[CritterAfterFeedingJob.TreadSlot];
        Assert.AreEqual(count / 4f, walkers, 0.15f * count / 4f);
        for (int k = 0; k < walkers; k++) Assert.AreEqual(1f, seconds[k], 1e-6f, "a sampled walker carries the weight of four");
    }

    [Test]
    public void ALongStepHoldsTheTriesOfItsTicks()
    {
        float chance = 0.5f;
        Assert.AreEqual(1f, CritterSystem.TriesOver(1, ref chance));
        Assert.AreEqual(0.5f, chance);
        Assert.AreEqual(1.75f, CritterSystem.TriesOver(3, ref chance), 1e-5f, "1 + 1/2 + 1/4 tries on average");
        Assert.AreEqual(0.875f, chance, 1e-5f);
        chance = 0f;
        Assert.AreEqual(3f, CritterSystem.TriesOver(3, ref chance));
        Assert.AreEqual(0f, chance);
    }

    [Test]
    [Category("Performance")]
    public void AChunkIsNearWithinTheDistanceOfAnyObserver()
    {
        using var near = new NearChunks();
        var source = new FixedObservers(new float2(-20f, 10f), new float2(500f, 500f));
        long[] chunks = { Position2Int.Pack(0, 0), Position2Int.Pack(1, 0), Position2Int.Pack(-1, 0), Position2Int.Pack(3, 3), Position2Int.Pack(0, 1) };
        var keys = near.Keys(chunks.Length);
        for (int i = 0; i < chunks.Length; i++) keys[i] = chunks[i];
        near.Refresh(source, chunks.Length, 100f);
        byte[] expected = { 1, 0, 1, 1, 0 };
        for (int i = 0; i < chunks.Length; i++) Assert.AreEqual(expected[i], near.Near[i], $"chunk {i}");
        AllocationAssert.Zero(() => near.Refresh(source, chunks.Length, 100f), 100, "NearChunks.Refresh");
    }

    [Test]
    public void TheLeversAreOneWhileTheirFlagIsOff()
    {
        var p = _rules.BuildCritterParams();
        Assert.AreEqual(1, p.FoodSearchTicks);
        Assert.AreEqual(1, p.ThinkTicks);
        Assert.AreEqual(1, p.TreadSample);
        Assert.AreEqual(1, p.FarTicks);
        Assert.AreEqual(1, _rules.BuildBiosphereParams().FarTicks);
    }

    [Test]
    public void SwapBackKeepsEveryColumnConsistent()
    {
        using var store = new CritterStore(16);
        for (int i = 0; i < 5; i++)
        {
            int c = store.Add(new float2(i, i * 2f), i * 0.1f, (byte)i, 10f + i);
            var speed = store.Speed;
            speed[c] = i + 0.5f;
            var age = store.Age;
            age[c] = i + 0.25f;
            var intent = store.Intent;
            intent[c] = (byte)i;
            var target = store.Target;
            target[c] = i;
            var drain = store.Drain;
            drain[c] = i * 0.01f;
            var owed = store.Owed;
            owed[c] = i * 0.5f;
            var output = store.Output;
            output[c * CritterOutput.Count + CritterOutput.Eat] = i + 0.125f;
            var sense = store.Sense;
            sense[c * CritterSense.Count + CritterSense.Energy] = i + 0.75f;
            var genome = store.Genome;
            for (int g = 0; g < CritterGenome.Count; g++) genome[CritterStore.GenomeOffset(c) + g] = i * 1000f + g;
        }

        store.RemoveSwapBack(1);

        Assert.AreEqual(4, store.Count);
        Assert.AreEqual(CritterStore.CenterOf(new int2(2, 4)), store.Pos[1]);
        Assert.AreEqual(CritterStore.HeadingOf(0.4f), store.Heading[1]);
        Assert.AreEqual(4.5f, store.Speed[1], 1e-6f);
        Assert.AreEqual(14f, store.Energy[1], 1e-6f);
        Assert.AreEqual(4.25f, store.Age[1], 1e-6f);
        Assert.AreEqual((byte)4, store.Species[1]);
        Assert.AreEqual(CritterState.Alive, store.State[1]);
        Assert.AreEqual((byte)4, store.Intent[1]);
        Assert.AreEqual(4, store.Target[1]);
        Assert.AreEqual(0.04f, store.Drain[1], 1e-6f);
        Assert.AreEqual(2f, store.Owed[1], 1e-6f);
        Assert.AreEqual(4.125f, store.Output[CritterOutput.Count + CritterOutput.Eat], 1e-6f);
        Assert.AreEqual(4.75f, store.Sense[CritterSense.Count + CritterSense.Energy], 1e-6f);
        for (int g = 0; g < CritterGenome.Count; g++)
            Assert.AreEqual(4000f + g, store.Genome[CritterStore.GenomeOffset(1) + g], $"gene {g}");
        Assert.AreEqual(CritterStore.CenterOf(new int2(1, 2)).x, store.Pos[2].x);
    }

    [Test]
    public void StoreGrowsByDoublingAndKeepsContent()
    {
        using var store = new CritterStore(16);
        for (int i = 0; i < 100; i++)
        {
            int c = store.Add(new float2(i, 0f), 0f, 0, i);
            var genome = store.Genome;
            genome[CritterStore.GenomeOffset(c) + CritterGenome.IdxSize] = i + 1f;
        }
        Assert.AreEqual(128, store.Capacity);
        for (int i = 0; i < 100; i++)
        {
            Assert.AreEqual(i, store.Energy[i]);
            Assert.AreEqual(i + 1f, store.Genome[CritterStore.GenomeOffset(i) + CritterGenome.IdxSize]);
        }
    }

    [Test]
    public void CrittersSpawnAndRenderByDefault()
    {
        var p = SimulationRules.Frame.Critters;
        Assert.IsTrue(p.Enabled);
        Assert.IsTrue(_rules.CritterViewEnabled);
        Assert.Greater(p.FoundersPerChunk, 0);
        Assert.Greater(p.ReseedRate, 0f);
        var system = Make();
        system.Step(p.TickInterval, in p);
        Assert.Greater(system.Seeded, 0);
    }

    [Test]
    [Category("Performance")]
    public void FlagOffAllocatesNothing()
    {
        typeof(SimulationRules).GetField("crittersEnabled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .SetValue(_rules, false);
        SimulationRules.Bind(_rules);
        int before = CritterStore.LiveStores;
        Assert.IsFalse(SimulationRules.Frame.Critters.Enabled);
        Assert.IsNull(new ColonyFood(new EnergyLedger()).Critters);
        Assert.AreEqual(before, CritterStore.LiveStores);
    }

    [Test]
    public void LogHeaderCarriesTheCritterColumnsAfterTheStressShares()
    {
        string[] header = SimulationLog.BuildHeader(false, false).Split(',');
        int at = System.Array.IndexOf(header, "instinct_share_calm");
        string[] expected =
        {
            "critters", "critter_born", "critter_died_hunger", "critter_died_age", "critter_killed_by_critter",
            "critter_killed_by_creature", "critter_mean_energy", "critter_diet_plant", "critter_diet_cell", "critter_diet_meat",
            "critter_species_alive",
        };
        for (int i = 0; i < expected.Length; i++) Assert.AreEqual(expected[i], header[at + 1 + i]);

        var tail = new System.Collections.Generic.List<string>();
        foreach (var species in _rules.CritterSpecies) tail.Add("critter_count_" + species.name.ToLowerInvariant());
        tail.AddRange(new[]
        {
            "wood_bites", "wood_removed", "stone_bites", "stone_removed", "fertility_mean", "flow_wood_intake", "plant_species_counts",
            "trees", "tree_sprouts", "critter_strains", "wetness_mean",
            "cell_bonded_share", "cell_body_mean", "cell_body_max",
        });
        CollectionAssert.AreEqual(tail, header[^tail.Count..]);
        Assert.Contains("stock_critters", header);
        Assert.Contains("flow_critter_seed", header);
    }

    [Test]
    public void DisposeReleasesTheStore()
    {
        int before = CritterStore.LiveStores;
        var system = Make();
        Assert.AreEqual(before + 1, CritterStore.LiveStores);
        system.Dispose();
        _system = null;
        Assert.AreEqual(before, CritterStore.LiveStores);
    }

    [Test]
    public void FoundersReturnAfterExtinction()
    {
        _p.FoundersPerChunk = 4;
        _p.ReseedRate = 10f;
        _p.ReseedMaxPerChunk = 4;
        var system = Make();

        Run(system, 0.25f);
        Assert.Greater(system.Count, 0);

        system.Store.Clear();
        for (int i = 0; i < 5 && system.Count == 0; i++) Run(system, 0.25f);
        Assert.Greater(system.Count, 0);
    }

    [Test]
    public void MutationChangesTheGenomeNeverTheTag()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.EnergyPerSize = 400f;
        _p.MutationChance = 1f;
        _p.MutationSigma = 0.5f;
        var system = Make();
        Run(system, 0.25f);

        int parent = AddCritter(system, 2, new float2(60f, 60f), 200f);
        int genes = CritterGenome.Count;
        var before = new float[genes];
        for (int g = 0; g < genes; g++) before[g] = system.Store.Genome[CritterStore.GenomeOffset(parent) + g];

        Run(system, 0.25f);
        Assert.Greater(system.Born, 0, "parent reproduced");

        bool differs = false;
        for (int c = 0; c < system.Store.Count; c++)
        {
            if (system.Store.Species[c] != 2) Assert.Fail("child tag changed");
            for (int g = 0; g < genes; g++)
                if (!Mathf.Approximately(system.Store.Genome[CritterStore.GenomeOffset(c) + g], before[g])) differs = true;
        }
        Assert.IsTrue(differs);
    }

    [Test]
    public void PredationConservesEnergy()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.AttackBase = 1f;
        var system = Make();
        Run(system, 0.25f);
        Sample();

        AddCritter(system, 2, new float2(60f, 60f), 30f);
        AddCritter(system, 0, new float2(60.5f, 60f), 20f);
        _ledger.Flows.CritterSeed += 50f;

        Run(system, 0.25f);
        Sample();

        Assert.AreEqual(1, system.KilledByCritter);
        Assert.AreEqual(1, system.Count);
        Assert.Greater(_env.Corpses + _env.Soil, 0f);
        Assert.LessOrEqual(math.abs(_ledger.Residual), 0.05f);
        Assert.LessOrEqual(math.abs(_ledger.SoilResidual), 0.05f);
    }

    [Test]
    public void StrikeDependsOnlyOnPowerAndSize()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        var system = Make();
        Run(system, 0.25f);

        float power = 1f;
        AddCritter(system, 0, new float2(30f, 30f), 20f);
        Run(system, 0.001f);
        Assert.AreEqual(1, system.Count);

        float2 spot = system.Store.Pos[0];
        bool agentHit = system.TryStrike(spot, 2f, power, 0f, in _p, out float agentEnergy);
        Assert.IsTrue(agentHit);
        Assert.AreEqual(0, system.Count);

        AddCritter(system, 0, spot, agentEnergy);
        Run(system, 0.001f);
        float2 spot2 = system.Store.Pos[0];
        bool playerHit = system.TryStrike(spot2, 2f, power, 0f, in _p, out float playerEnergy);
        Assert.AreEqual(agentHit, playerHit);
        Assert.Greater(CritterSystem.StrikeChance(in _p, 2f * power, 1f), CritterSystem.StrikeChance(in _p, power, 1f));
        Assert.Greater(playerEnergy, 0f);
    }

    [Test]
    public void AgentAndPlayerBodiesWithEqualPowerStrikeAlike()
    {
        var agent = new EntityTuning { AttackDamage = 3f, AttackRange = 2f };
        var player = new EntityTuning { AttackDamage = 3f, AttackRange = 2f };
        Assert.AreEqual(CreatureCore.CritterStrikePower(in agent, in SimulationRules.Frame),
                        CreatureCore.CritterStrikePower(in player, in SimulationRules.Frame));

        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        var system = Make();
        Run(system, 0.25f);

        float power = CreatureCore.CritterStrikePower(in agent, in SimulationRules.Frame);
        bool[] hit = new bool[2];
        for (int body = 0; body < 2; body++)
        {
            AddCritter(system, 0, new float2(30f, 30f), 20f);
            Run(system, 0.001f);
            float2 at = system.Store.Pos[0];
            hit[body] = system.TryStrike(at + new float2(0.5f, 0f), 2f, power, 0.4f, in _p, out _);
            system.Store.Clear();
        }
        Assert.AreEqual(hit[0], hit[1]);
    }

    [Test]
    public void StrikeRefusesAboveTheChance()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.StrikeBase = 0f;
        _p.StrikeSlope = 0f;
        var system = Make();
        Run(system, 0.25f);
        AddCritter(system, 0, new float2(30f, 30f), 20f);
        Assert.IsFalse(system.TryStrike(new float2(30f, 30f), 2f, 1f, 0.5f, in _p, out _));
        Assert.AreEqual(1, system.Count);
    }

    internal static int AddCritter(CritterSystem system, int species, float2 position, float energy)
    {
        var store = system.Store;
        int c = store.Add(position, 0f, (byte)species, energy);
        var template = new NativeArray<float>(CritterGenome.Count, Allocator.Temp);
        CritterGenome.WriteTemplate(in system.Species[species], template, 0);
        var genome = store.Genome;
        for (int g = 0; g < CritterGenome.Count; g++) genome[CritterStore.GenomeOffset(c) + g] = template[g];
        template.Dispose();
        return c;
    }
}
