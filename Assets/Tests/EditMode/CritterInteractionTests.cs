using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;
using TheRavine.Extensions;

[Category("Core")]
public class CritterInteractionTests
{
    private static void Set<T>(NativeArray<T> column, int index, T value) where T : struct => column[index] = value;

    private SimulationRules _rules;
    private CritterParams _p;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.Wander = 0f;
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private CritterSystem Make(CritterTestEnvironment env, EnergyLedger ledger)
        => new CritterSystem(env, ledger, _rules.CritterSpecies, _p.Capacity, 4);

    private static int AddBody(CritterSystem system, float plant, float fruit, float carrion, float cell, float energy, int2 at = default)
    {
        if (math.all(at == 0)) at = new int2(10, 10);
        int c = CritterLifecycleTests.AddCritter(system, 0, CritterStore.CenterOf(at), energy);
        var genome = system.Store.Genome;
        int g0 = CritterStore.GenomeOffset(c);
        for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Eat)] = 10f;
        genome[g0 + CritterGenome.IdxDietPlant] = plant;
        genome[g0 + CritterGenome.IdxDietFruit] = fruit;
        genome[g0 + CritterGenome.IdxDietMeat] = 0f;
        genome[g0 + CritterGenome.IdxDietCarrion] = carrion;
        genome[g0 + CritterGenome.IdxDietCell] = cell;
        genome[g0 + CritterGenome.IdxImmune] = 0f;
        genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;
        return c;
    }

    private static void Sample(EnergyLedger ledger, CritterTestEnvironment env, CritterSystem system)
        => ledger.Sample(0f, env.RaidStorage, env.Food, env.Corpses, env.Soil, 0f, env.CellStock, system.EnergyStock);

    // A hunter (species 2) that attacks whatever is smaller, and a still smaller critter at the given cell.
    private static void FightersAt(CritterSystem system, int2 hunterCell, int2 preyCell, out int hunter, out int prey)
    {
        hunter = CritterLifecycleTests.AddCritter(system, 2, CritterStore.CenterOf(hunterCell), 50f);
        prey = CritterLifecycleTests.AddCritter(system, 0, CritterStore.CenterOf(preyCell), 20f);
        var genome = system.Store.Genome;
        foreach (int c in new[] { hunter, prey })
        {
            int g0 = CritterStore.GenomeOffset(c);
            for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
            genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;
        }
        genome[CritterStore.GenomeOffset(hunter) + CritterGenome.BiasIndex(CritterOutput.Attack)] = 10f;
    }

    [Test]
    public void AHunterAttacksAnOrthogonalAndADiagonalNeighbour()
    {
        foreach (int2 prey in new[] { new int2(11, 10), new int2(9, 10), new int2(10, 11), new int2(11, 11), new int2(9, 9) })
        {
            var env = new CritterTestEnvironment { Food = 0f };
            using var system = Make(env, new EnergyLedger());
            FightersAt(system, new int2(10, 10), prey, out _, out _);

            system.Step(0.25f, in _p);

            Assert.AreEqual(1L, system.Attacks, $"prey at {prey}");
        }
    }

    [Test]
    public void AHunterDoesNotAttackAtTwoCells()
    {
        foreach (int2 prey in new[] { new int2(12, 10), new int2(10, 12), new int2(12, 12), new int2(12, 11) })
        {
            var env = new CritterTestEnvironment { Food = 0f };
            using var system = Make(env, new EnergyLedger());
            FightersAt(system, new int2(10, 10), prey, out _, out _);

            system.Step(0.25f, in _p);

            Assert.AreEqual(0L, system.Attacks, $"prey at {prey}");
        }
    }

    [Test]
    public void TheReachIsARuleInCells()
    {
        _p.ReachCells = 2;
        var env = new CritterTestEnvironment { Food = 0f };
        using var system = Make(env, new EnergyLedger());
        FightersAt(system, new int2(10, 10), new int2(12, 11), out _, out _);
        system.Step(0.25f, in _p);
        Assert.AreEqual(1L, system.Attacks);

        _p.ReachCells = 0;
        using var other = Make(new CritterTestEnvironment { Food = 0f }, new EnergyLedger());
        FightersAt(other, new int2(10, 10), new int2(11, 10), out _, out _);
        other.Step(0.25f, in _p);
        Assert.AreEqual(0L, other.Attacks, "a reach of zero cells is the own cell only");
    }

    [Test]
    public void ATargetThatSteppedAwayInTheSameTickIsNotStruck()
    {
        var env = new CritterTestEnvironment { Food = 0f };
        using var system = Make(env, new EnergyLedger());
        FightersAt(system, new int2(10, 10), new int2(11, 10), out _, out int prey);
        int g0 = CritterStore.GenomeOffset(prey);
        Set(system.Store.Genome, g0 + CritterGenome.BiasIndex(CritterOutput.Speed), 10f);
        Set(system.Store.StepAcc, prey, 1f);
        system.Step(0.25f, in _p);

        Assert.AreEqual(new int2(12, 10), system.Store.Cell[prey], "the prey stepped away");
        Assert.AreEqual(0L, system.Attacks, "the attack was resolved against the cell it has now");
        Assert.AreEqual(2, system.Count);
    }

    [Test]
    public void AGrazerPaysTheToxinFormulaAndTheLedgerStaysClosed()
    {
        var env = new CritterTestEnvironment { Food = 0f, GrazeEnergy = 8f, GrazeDose = 2f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 0f, 0f, 0f, 1f, 20f);

        system.Step(0.25f, in _p);
        Sample(ledger, env, system);
        Assert.AreEqual(1, env.GrazeAsks, "the first tick queues the graze");
        Assert.AreEqual(0f, ledger.Residual, 1e-3f, "the grazed energy is in transit, still the tier's");

        system.Step(0.25f, in _p);
        float cost = CreatureCore.ToxinCost(env.GrazeDose, in SimulationRules.Frame);
        Assert.Greater(cost, 0f);
        Assert.AreEqual(system.Store.Drain[0] + cost, ledger.Flows.CritterDrain, 1e-4f, "metabolism plus exactly the toxin formula");
        Sample(ledger, env, system);
        Assert.AreEqual(0f, ledger.Residual, 1e-3f);
        Assert.AreEqual(0L, system.DiedToxic);
    }

    [Test]
    public void AGrazerThatCannotPayTheToxinDiesOfIt()
    {
        var env = new CritterTestEnvironment { Food = 0f, GrazeEnergy = 8f, GrazeDose = 500f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 0f, 0f, 0f, 1f, 3f);

        system.Step(0.25f, in _p);
        Sample(ledger, env, system);
        system.Step(0.25f, in _p);
        Sample(ledger, env, system);

        Assert.AreEqual(1L, system.DiedToxic);
        Assert.AreEqual(0, system.Count);
        Assert.AreEqual(0f, ledger.Residual, 1e-3f);
    }

    [Test]
    public void TheResultOfAGrazerThatIsGoneGoesToTheSoil()
    {
        var env = new CritterTestEnvironment { Food = 0f, GrazeEnergy = 8f, GrazeDose = 0f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 0f, 0f, 0f, 1f, 20f);

        system.Step(0.25f, in _p);
        Assert.AreEqual(1, env.GrazeAsks);
        system.Store.RemoveSwapBack(0);

        float soil = env.Soil;
        system.Step(0.25f, in _p);
        Assert.AreEqual(8f * CritterTestEnvironment.SoilFraction, env.Soil - soil, 1e-5f);
        Assert.AreEqual(0f, env.GrazeInTransit);
    }

    [Test]
    public void AResultFindsItsCritterAfterTheStoreReordered()
    {
        var env = new CritterTestEnvironment { Food = 0f, GrazeEnergy = 8f, GrazeDose = 0f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 0f, 0f, 0f, 1f, 20f, new int2(10, 10));
        AddBody(system, 0f, 0f, 0f, 1f, 20f, new int2(20, 20));
        long second = system.Store.Id[1];

        system.Step(0.25f, in _p);
        system.Store.RemoveSwapBack(0);
        Assert.IsTrue(system.Store.TryFind(second, out int index));
        Assert.AreEqual(0, index, "the second critter moved to the first slot");
        Assert.IsFalse(system.Store.TryFind(second + 1L, out _));
    }

    [Test]
    public void ACritterAndAnAgentPayTheSameFruitToxin()
    {
        var env = new CritterTestEnvironment { Food = 1000f, FruitOriginBlock = 5, FruitToxin = 2f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 0f, 1f, 0f, 0f, 20f);

        system.Step(0.25f, in _p);

        float cost = CreatureCore.ToxinCost(env.ToxinOf(5), in SimulationRules.Frame);
        Assert.AreEqual(system.Store.Drain[0] + cost, ledger.Flows.CritterDrain, 1e-4f);
        Assert.AreEqual(2f * SimulationRules.Frame.CritterToxinCost, cost, 1e-6f);
    }

    [Test]
    public void ARaidTakesFromTheNestAndTheLedgerStaysClosed()
    {
        var env = new CritterTestEnvironment { Food = 1000f, EatBlocked = true, RaidStorage = 100f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 1f, 0f, 0f, 0f, 5f);

        system.Step(0.25f, in _p);
        Sample(ledger, env, system);
        system.Step(0.25f, in _p);
        Sample(ledger, env, system);

        Assert.Less(env.RaidStorage, 100f, "the critter took storage");
        Assert.Greater(system.Store.Energy[0], 5f - system.Store.Drain[0]);
        Assert.AreEqual(0f, ledger.Residual, 1e-3f);
    }

    [Test]
    public void ACritterAndAForeignAgentRaidByTheSameLaw()
    {
        var registry = new ColonyRegistry();
        try
        {
            var owner = registry.Add(new float2(0f, 0f), null, 4);
            var other = registry.Add(new float2(5000f, 0f), null, 4);
            owner.Nest.Storage = 40f;
            float2 at = owner.Nest.Position;
            ref readonly var frame = ref SimulationRules.Frame;

            float critter = NestRaid.Bite(owner, -1, at, in frame);
            float agent = NestRaid.Bite(owner, other.ColonyId, at, in frame);

            Assert.AreEqual(math.min(40f, frame.NestRaidPortion), critter, 1e-6f);
            Assert.AreEqual(critter, agent, 1e-6f, "the portion does not depend on who raids");
            Assert.AreEqual(40f - critter - agent, owner.Nest.Storage, 1e-5f);
            Assert.AreEqual(critter + agent, owner.Stats.StorageStolen, 1e-5f);
            Assert.Greater(owner.Nest.FieldAt(ColonyChannel.Danger, at), 0f, "a raid marks danger where it happened");

            float before = owner.Nest.Storage;
            Assert.AreEqual(0f, NestRaid.Bite(owner, owner.ColonyId, at, in frame), "a member does not raid its own nest");
            Assert.AreEqual(before, owner.Nest.Storage);
            Assert.AreEqual(0f, NestRaid.Bite(owner, -1, at + new float2(1e5f, 0f), in frame), "outside the nest nothing is taken");
        }
        finally
        {
            registry.Dispose();
        }
    }

    private static ViralPayload Strain(ulong id)
    {
        var payload = new ViralPayload { Codons = ViralPayloadPool.Rent(), Count = 4, StrainId = id, LineageId = id + 1UL };
        for (int i = 0; i < payload.Count; i++) payload.Codons[i] = (ushort)(i + 1);
        return payload;
    }

    [Test]
    public void AStrainGoesFromFoodToCritterToCritterToCorpse()
    {
        int baseline = ViralPayloadPool.Outstanding;
        _p.ViralContact = 1f;
        var env = new CritterTestEnvironment { Food = 1000f, Corpses = 0f };
        env.EatenStrain = Strain(7UL);
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        AddBody(system, 1f, 0f, 0f, 0f, 20f);
        AddBody(system, 0f, 0f, 0f, 0f, 20f);
        var energy = system.Store.Energy;
        energy[1] = 20f;

        system.Step(0.25f, in _p);

        Assert.AreEqual(2L, system.ViralTransmissions, "food to the first, the first to the second");
        Assert.AreEqual(2, system.InfectedCount);
        Assert.Greater(system.Store.Load[0], 0f);
        Assert.Greater(system.Store.Load[1], 0f);
        Assert.AreEqual(baseline + 2, ViralPayloadPool.Outstanding, "one buffer per carrier");

        Assert.IsTrue(system.TryStrike(system.Store.Pos[0], 4f, 1000f, 0f, in _p, out _));
        Assert.IsTrue(env.CorpseCarriesStrain, "the corpse keeps the strain of the body that died");
        Assert.AreEqual(7UL, env.CorpseStrain.StrainId);
        Assert.AreEqual(4, env.CorpseStrain.Count);

        ViralPayloadPool.Release(ref env.CorpseStrain);
    }

    [TestCase(1f, 0f, 9, 2)]
    [TestCase(0f, 1f, 9, 0)]
    [TestCase(1f, 0f, 0, 0)]
    public void AStruckWoodEaterLeavesThreadAndNobodyElse(float wood, float plant, int threadId, int left)
    {
        const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(SimulationRules).GetField("critterThreadId", Flags).SetValue(_rules, threadId);
        typeof(SimulationRules).GetField("critterThreadUnits", Flags).SetValue(_rules, 2);
        typeof(SimulationRules).GetField("critterThreadChance", Flags).SetValue(_rules, 1f);
        var env = new CritterTestEnvironment();
        using var system = Make(env, new EnergyLedger());
        system.World.Sync(env, false);
        int c = AddBody(system, plant, 0f, 0f, 0f, 20f);
        Set(system.Store.Genome, CritterStore.GenomeOffset(c) + CritterGenome.IdxDietWood, wood);

        Assert.IsTrue(system.TryStrike(system.Store.Pos[c], 4f, 1000f, 0f, in _p, out _));
        Assert.AreEqual(left, env.LeftAmount);
        Assert.AreEqual(left > 0 ? threadId : 0, env.LeftObject);
    }

    [TestCase(1, true)]
    [TestCase(2, false)]
    public void AStrainReachesOnlyTheCellsAroundItsCarrier(int cellsApart, bool reached)
    {
        _p.ViralContact = 1f;
        _p.ViralContactCells = 1;
        var env = new CritterTestEnvironment { Food = 1000f, Corpses = 0f };
        env.EatenStrain = Strain(7UL);
        using var system = Make(env, new EnergyLedger());
        // Across a block border: cells 7 and 8 are in different blocks of the grid.
        AddBody(system, 1f, 0f, 0f, 0f, 20f, new int2(7, 10));
        AddBody(system, 0f, 0f, 0f, 0f, 20f, new int2(7 + cellsApart, 10));
        system.Step(0.25f, in _p);
        Assert.AreEqual(reached ? 2L : 1L, system.ViralTransmissions);
        ViralPayloadPool.Release(ref env.EatenStrain);
    }

    [Test]
    public void AStrainSeldomJumpsToAnotherSpeciesAndAdaptsWhenItDoes()
    {
        _p.ViralContact = 1f;
        _p.ViralCross = 0f;
        var env = new CritterTestEnvironment { Food = 1000f, Corpses = 0f };
        env.EatenStrain = Strain(7UL);
        using var system = Make(env, new EnergyLedger());
        AddBody(system, 1f, 0f, 0f, 0f, 20f);
        AddBody(system, 0f, 0f, 0f, 0f, 20f);
        var species = system.Store.Species;
        species[1] = 1;
        system.Step(0.25f, in _p);
        Assert.AreEqual(0f, system.Store.Load[1]);

        _p.ViralCross = 1f;
        system.Step(0.25f, in _p);
        Assert.Greater(system.Store.Load[1], 0f);
        Assert.AreEqual(1, system.Store.StrainHost[1]);
        ViralPayloadPool.Release(ref env.EatenStrain);
    }

    [Test]
    public void EveryPoolSlotIsReturnedAfterAThousandTicksWithInfectionOn()
    {
        int baseline = ViralPayloadPool.Outstanding;
        _p.ViralContact = 0.5f;
        _p.ViralGrowth = 0.05f;
        _p.ViralClearance = 0.2f;
        var env = new CritterTestEnvironment { Food = 5000f };
        var ledger = new EnergyLedger();
        using (var system = Make(env, ledger))
        {
            for (int i = 0; i < 6; i++) AddBody(system, 1f, 0f, 0f, 0f, 30f, new int2(10 + (i & 1), 10));
            // Sync _energyStock before taking the baseline sample (AddBody writes directly into Store).
            system.Step(0.25f, in _p);
            Sample(ledger, env, system);
            for (int tick = 0; tick < 1000; tick++)
            {
                if (tick % 50 == 0)
                {
                    ViralPayloadPool.Release(ref env.EatenStrain);
                    env.EatenStrain = Strain((ulong)tick + 1UL);
                }
                ledger.Flows.FoodSpawn += 5000f - env.Food;
                env.Food = 5000f;
                system.Step(0.25f, in _p);
                if (tick % 100 == 0)
                {
                    Sample(ledger, env, system);
                    Assert.LessOrEqual(math.abs(ledger.Residual), 0.05f + 1e-5f * ledger.Stock, $"energy residual at tick {tick}");
                }
            }
            ViralPayloadPool.Release(ref env.EatenStrain);
            ViralPayloadPool.Release(ref env.CorpseStrain);
            Assert.Greater(system.ViralTransmissions, 0L);
        }
        Assert.AreEqual(baseline, ViralPayloadPool.Outstanding, "no strain buffer is left behind");
    }

    [Test]
    public void ACritterSensesTheDangerOfTheNestsAtItsCell()
    {
        var env = new CritterTestEnvironment { Food = 0f, Danger = 0.7f };
        var ledger = new EnergyLedger();
        using var system = Make(env, ledger);
        int c = AddBody(system, 1f, 0f, 0f, 0f, 20f);

        system.Step(0.25f, in _p);

        float sensed = system.Store.Sense[c * CritterSense.Count + CritterSense.Danger];
        Assert.AreEqual(1f - math.exp(-0.7f), sensed, 1e-5f);

        env.Danger = 0f;
        system.Step(0.25f, in _p);
        Assert.AreEqual(0f, system.Store.Sense[c * CritterSense.Count + CritterSense.Danger], 1e-6f, "the snapshot clears when no nest covers the chunk");
    }

    [Test]
    public void AFleeingCritterAndAPanickingAgentLeaveTheSameMark()
    {
        var registry = new ColonyRegistry();
        var positions = new NativeArray<float2>(1, Allocator.Temp);
        try
        {
            var colony = registry.Add(new float2(64f, 64f), null, 4);
            var nest = colony.Nest;
            var env = new ChunkFoodCritterEnvironment(null) { Colonies = registry };
            float2 at = nest.Position;
            positions[0] = at;
            const float dt = 0.25f;

            float start = nest.FieldAt(ColonyChannel.Danger, at);
            ColonyMarks.Flight(nest, at, dt, in SimulationRules.Frame);
            float agent = nest.FieldAt(ColonyChannel.Danger, at) - start;

            env.MarkFlight(positions, 1, dt);
            float critter = nest.FieldAt(ColonyChannel.Danger, at) - start - agent;

            Assert.Greater(agent, 0f);
            Assert.AreEqual(agent, critter, 1e-6f);
            Assert.AreEqual(SimulationRules.Frame.FlightDangerMark * dt, agent, 1e-6f);
        }
        finally
        {
            positions.Dispose();
            registry.Dispose();
        }
    }

    [Test]
    [Category("Performance")]
    public void ACrittersDangerSnapshotAndTheFlightMarksAllocateNothing()
    {
        var registry = new ColonyRegistry();
        var blocks = new NativeArray<float>(CritterWorldView.Blocks, Allocator.Persistent);
        var positions = new NativeArray<float2>(8, Allocator.Persistent);
        try
        {
            var colony = registry.Add(new float2(64f, 64f), null, 4);
            var env = new ChunkFoodCritterEnvironment(null) { Colonies = registry };
            for (int i = 0; i < positions.Length; i++) positions[i] = colony.Nest.Position;
            long key = Position2Int.Pack(0, 0);

            AllocationAssert.Zero(() => env.FillDanger(key, blocks), 32, "ChunkFoodCritterEnvironment.FillDanger");
            AllocationAssert.Zero(() => env.MarkFlight(positions, positions.Length, 0.25f), 32, "ChunkFoodCritterEnvironment.MarkFlight");
        }
        finally
        {
            blocks.Dispose();
            positions.Dispose();
            registry.Dispose();
        }
    }

    [Test]
    public void ACritterSnapshotReadsTheStrongestDangerOfTheNestsThatCoverTheChunk()
    {
        var registry = new ColonyRegistry();
        var blocks = new NativeArray<float>(CritterWorldView.Blocks, Allocator.Temp);
        try
        {
            var colony = registry.Add(new float2(64f, 64f), null, 4);
            var env = new ChunkFoodCritterEnvironment(null) { Colonies = registry };
            const int block = 36;
            float2 center = new float2(((block & 7) + 0.5f) * 16f, ((block >> 3) + 0.5f) * 16f);
            colony.Nest.Mark(ColonyChannel.Danger, center, 3f);
            Assert.Greater(colony.Nest.FieldAt(ColonyChannel.Danger, center), 0f, "the field covers the block");

            Assert.IsTrue(env.FillDanger(Position2Int.Pack(0, 0), blocks));
            Assert.AreEqual(colony.Nest.FieldAt(ColonyChannel.Danger, center), blocks[block], 1e-6f);
            Assert.IsFalse(env.FillDanger(Position2Int.Pack(50, 50), blocks), "no nest covers a far chunk");
        }
        finally
        {
            blocks.Dispose();
            registry.Dispose();
        }
    }
}
