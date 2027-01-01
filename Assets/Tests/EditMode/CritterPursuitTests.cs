using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Critters;

// Speed gene and its price, several steps per tick, the forward bearing and committed movement legs.
[Category("Core")]
public class CritterPursuitTests
{
    private static void Set<T>(NativeArray<T> column, int index, T value) where T : struct => column[index] = value;

    private const float Dt = 0.25f;

    private SimulationRules _rules;
    private CritterParams _p;
    private CritterTestEnvironment _env;
    private CritterSystem _system;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.Wander = 0f;
        _env = new CritterTestEnvironment { Food = 0f, Keys = CritterTestEnvironment.ChunkBlock(8) };
    }

    [TearDown]
    public void TearDown()
    {
        _system?.Dispose();
        _system = null;
        TestRules.Release(_rules);
    }

    private CritterSystem Make() => _system = new CritterSystem(_env, new EnergyLedger(), _rules.CritterSpecies, 4096, 4);

    // A critter with a zero controller; the outputs are set through biases.
    private static int Add(CritterSystem system, int2 cell, byte heading, float size = 1f, float speed = 1f,
        float speedBias = 0f, float commitBias = 0f, float turnBias = 0f)
    {
        int c = CritterLifecycleTests.AddCritter(system, 0, CritterStore.CenterOf(cell), 1e6f);
        var genome = system.Store.Genome;
        int g0 = CritterStore.GenomeOffset(c);
        for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Speed)] = speedBias;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Commit)] = commitBias;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Turn)] = turnBias;
        genome[g0 + CritterGenome.IdxSize] = size;
        genome[g0 + CritterGenome.IdxSpeed] = speed;
        genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;
        Set(system.Store.Heading, c, heading);
        return c;
    }

    private static void SetCommit(CritterSystem system, int c, float bias)
        => Set(system.Store.Genome, CritterStore.GenomeOffset(c) + CritterGenome.BiasIndex(CritterOutput.Commit), bias);

    [Test]
    public void AHigherSpeedGeneGivesAHigherTopSpeedAndAHigherDrain()
    {
        var system = Make();
        int slow = Add(system, new int2(10, 200), 0, speed: 1f, speedBias: 10f);
        int fast = Add(system, new int2(10, 210), 0, speed: 1.5f, speedBias: 10f);

        system.Step(Dt, in _p);

        var store = system.Store;
        Assert.AreEqual(_p.MaxSpeed, store.Speed[slow], 1e-3f);
        Assert.AreEqual(_p.MaxSpeed * 1.5f, store.Speed[fast], 1e-3f);
        Assert.Greater(store.Drain[fast], store.Drain[slow]);

        float ratio = store.Speed[fast] / _p.MaxSpeed;
        float basal = _p.BasalDrain * (1f + _p.SpeedUpkeep * 0.5f);
        float move = _p.MoveCost * store.Speed[fast] * math.pow(ratio, _p.SpeedCostExponent - 1f);
        float expectedFast = (basal + move) * Dt;
        float expectedSlow = (_p.BasalDrain + _p.MoveCost * store.Speed[slow]) * Dt;
        Assert.AreEqual(expectedFast, store.Drain[fast], expectedFast * 0.01f);
        Assert.AreEqual(expectedSlow, store.Drain[slow], expectedSlow * 0.01f);
    }

    [Test]
    public void AGeneBelowOneNeverRaisesTheBasalDrain()
    {
        var system = Make();
        int idle = Add(system, new int2(10, 200), 0, speed: 0.5f, speedBias: -10f);
        int plain = Add(system, new int2(10, 210), 0, speed: 1f, speedBias: -10f);

        system.Step(Dt, in _p);

        Assert.AreEqual(system.Store.Drain[plain], system.Store.Drain[idle], 1e-7f);
        Assert.AreEqual(_p.BasalDrain * Dt, system.Store.Drain[plain], 1e-6f);
    }

    [Test]
    public void ALargerBodyHasALowerTopSpeed()
    {
        var system = Make();
        int small = Add(system, new int2(10, 200), 0, size: 1f, speedBias: 10f);
        int large = Add(system, new int2(10, 210), 0, size: 2f, speedBias: 10f);

        system.Step(Dt, in _p);

        Assert.Greater(system.Store.Speed[small], system.Store.Speed[large]);
        Assert.AreEqual(math.pow(2f, -_p.SizeSpeedExponent), system.Store.Speed[large] / system.Store.Speed[small], 1e-4f);
    }

    [Test]
    public void ATemplateWithoutASpeedWritesOneAndTheGeneStaysInItsRange()
    {
        var rule = new SimulationRules.CritterSpeciesRule { size = 1f, maxAge = 100f, litterEnergy = 10f, speed = 0f };
        var block = new NativeArray<float>(CritterGenome.Count, Allocator.Temp);
        try
        {
            CritterGenome.WriteTemplate(in rule, block, 0);
            Assert.AreEqual(1f, block[CritterGenome.IdxSpeed]);

            rule.speed = 1.3f;
            CritterGenome.WriteTemplate(in rule, block, 0);
            Assert.AreEqual(1.3f, block[CritterGenome.IdxSpeed]);

            rule.speed = 9f;
            CritterGenome.WriteTemplate(in rule, block, 0);
            Assert.AreEqual(CritterGenome.SpeedMax, block[CritterGenome.IdxSpeed]);

            var child = new NativeArray<float>(CritterGenome.Count, Allocator.Temp);
            try
            {
                var rng = new Random(7u);
                block[CritterGenome.IdxMutationScale] = 1f;
                for (int k = 0; k < 200; k++)
                {
                    CritterGenome.Mutate(block, 0, child, 0, 1f, 1f, ref rng);
                    Assert.GreaterOrEqual(child[CritterGenome.IdxSpeed], CritterGenome.SpeedMin);
                    Assert.LessOrEqual(child[CritterGenome.IdxSpeed], CritterGenome.SpeedMax);
                }
            }
            finally { child.Dispose(); }
        }
        finally { block.Dispose(); }
    }

    [Test]
    public void TheSeededTemplatesSetTheirSpeedAndAPredatorTurnsTowardPrey()
    {
        var species = _rules.CritterSpecies;
        for (int s = 0; s < species.Length; s++) Assert.Greater(species[s].speed, 0f, species[s].name);

        var rule = species[2];
        rule.controller = new float[CritterGenome.ControllerCount];
        var block = new NativeArray<float>(CritterGenome.Count, Allocator.Temp);
        try
        {
            CritterGenome.WriteTemplate(in rule, block, 0, 2f);
            Assert.Greater(block[CritterGenome.WeightIndex(CritterOutput.Turn, CritterSense.SmallerLat)], 0f);

            rule.dietMeat = 0f;
            CritterGenome.WriteTemplate(in rule, block, 0, 2f);
            Assert.AreEqual(0f, block[CritterGenome.WeightIndex(CritterOutput.Turn, CritterSense.SmallerLat)], "a grazer is not wired to prey");
        }
        finally { block.Dispose(); }
    }

    [Test]
    public void ACritterStepsTwoCellsInOneTickAndKeepsOccupancyExact()
    {
        var system = Make();
        int c = Add(system, new int2(10, 200), 0, speedBias: 10f);
        Set(system.Store.StepAcc, c, 2f);

        system.Step(Dt, in _p);

        var store = system.Store;
        Assert.AreEqual(new int2(12, 200), store.Cell[c]);
        Assert.AreEqual(new int2(10, 200), store.Prev[c]);
        Assert.AreEqual(1, store.Moved[c]);
        AssertOccupancy(system);

        var view = system.World.View;
        Assert.IsTrue(view.TryLocateCell(new int2(10, 200), out int slot, out int idx, out _));
        Assert.AreEqual(0, system.World.Occupancy[slot * CritterWorldView.LandCells + idx]);
        Assert.IsTrue(view.TryLocateCell(new int2(12, 200), out slot, out idx, out _));
        Assert.AreEqual(1, system.World.Occupancy[slot * CritterWorldView.LandCells + idx]);
    }

    [Test]
    public void TheStepsPerTickAreCappedByTheRule()
    {
        _p.MaxStepsPerTick = 3;
        var system = Make();
        int c = Add(system, new int2(10, 200), 0, speedBias: 10f);
        Set(system.Store.StepAcc, c, 5f);
        system.Step(Dt, in _p);
        Assert.AreEqual(13, system.Store.Cell[c].x, "three steps, the accumulator was capped at three");

        _p.MaxStepsPerTick = 1;
        int d = Add(system, new int2(10, 210), 0, speedBias: 10f);
        Set(system.Store.StepAcc, d, 5f);
        system.Step(Dt, in _p);
        Assert.AreEqual(11, system.Store.Cell[d].x);
    }

    [Test]
    public void AStepIntoWaterEndsTheStepsOfTheTick()
    {
        _env.WaterFromX = 40;
        var system = Make();
        int c = Add(system, new int2(38, 200), 0, speedBias: 10f);
        Set(system.Store.StepAcc, c, 2f);

        system.Step(Dt, in _p);

        Assert.AreEqual(new int2(39, 200), system.Store.Cell[c], "the second step meets the shore");
        Assert.AreNotEqual(0, system.Store.Heading[c], "a refused step turns the critter");
        AssertOccupancy(system);
    }

    private static void AssertOccupancy(CritterSystem system)
    {
        int total = 0;
        int cells = system.World.SlotCount * CritterWorldView.LandCells;
        for (int k = 0; k < cells; k++) total += system.World.Occupancy[k];
        Assert.AreEqual(system.Count, total);
    }

    private float SenseOf(CritterSystem system, int critter, int sensor)
        => system.Store.Sense[critter * CritterSense.Count + sensor];

    [Test]
    public void TheForwardBearingIsPlusOneAheadAndMinusOneBehind()
    {
        var system = Make();
        int hunter = Add(system, new int2(20, 200), 0, size: 1.6f);
        Add(system, new int2(23, 200), 0, size: 1f);
        int fled = Add(system, new int2(20, 300), 0, size: 1f);
        Add(system, new int2(17, 300), 0, size: 2f);

        system.Step(Dt, in _p);

        Assert.AreEqual(1f, SenseOf(system, hunter, CritterSense.SmallerFwd), 1e-3f);
        Assert.Greater(SenseOf(system, hunter, CritterSense.SmallerNear), 0f);
        Assert.AreEqual(0f, SenseOf(system, hunter, CritterSense.BiggerFwd), "nothing bigger is sensed");
        Assert.AreEqual(-1f, SenseOf(system, fled, CritterSense.BiggerFwd), 1e-3f);
    }

    [Test]
    public void TheForwardBearingIsZeroToTheSide()
    {
        var system = Make();
        int watcher = Add(system, new int2(20, 300), 0, size: 1.6f);
        Add(system, new int2(20, 303), 0, size: 1f);

        system.Step(Dt, in _p);

        Assert.AreEqual(0f, SenseOf(system, watcher, CritterSense.SmallerFwd), 1e-3f);
        Assert.AreEqual(1f, SenseOf(system, watcher, CritterSense.SmallerLat), 1e-3f);
    }

    [Test]
    public void ALegTargetsTheHeadingTimesCommitAndRunsStraightToItsTarget()
    {
        var system = Make();
        int c = Add(system, new int2(3, 200), 0, speed: 2f, speedBias: 10f, commitBias: 10f);

        system.Step(Dt, in _p);
        Assert.AreEqual(new int2(3 + _p.LegMaxCells, 200), system.Store.LegTarget[c]);
        Assert.Greater(system.Store.LegTime[c], 0f);
        SetCommit(system, c, -10f);

        int2 previous = system.Store.Cell[c];
        bool arrived = false;
        for (int tick = 0; tick < 40 && !arrived; tick++)
        {
            system.Step(Dt, in _p);
            int2 now = system.Store.Cell[c];
            Assert.AreEqual(200, now.y, "a straight line");
            Assert.GreaterOrEqual(now.x, previous.x);
            previous = now;
            arrived = now.x == 3 + _p.LegMaxCells;
        }
        Assert.IsTrue(arrived, "the leg reaches its target cell");
        system.Step(Dt, in _p);
        Assert.AreEqual(0f, system.Store.LegTime[c], "the leg ended on arrival");
    }

    [Test]
    public void ALegStopsOnItsTargetCellEvenWithStepsToSpare()
    {
        var system = Make();
        int c = Add(system, new int2(3, 200), 0, speed: 2f, speedBias: 10f, commitBias: 0.1257f);
        Set(system.Store.StepAcc, c, 2f);

        system.Step(Dt, in _p);

        Assert.AreEqual(new int2(4, 200), system.Store.LegTarget[c], "a one cell leg");
        Assert.AreEqual(new int2(4, 200), system.Store.Cell[c], "the second step of the tick is not taken");
    }

    [Test]
    public void ALegLengthFollowsTheCommitOutput()
    {
        var system = Make();
        int c = Add(system, new int2(3, 200), 0, commitBias: 0.549f);
        system.Step(Dt, in _p);
        Assert.AreEqual(new int2(3 + (int)math.round(math.tanh(0.549f) * _p.LegMaxCells), 200), system.Store.LegTarget[c]);

        int none = Add(system, new int2(3, 210), 0, commitBias: -1f);
        system.Step(Dt, in _p);
        Assert.AreEqual(0f, system.Store.LegTime[none], "a negative Commit starts no leg");
    }

    [Test]
    public void ALegEndsOnABlock()
    {
        _env.WaterFromX = 40;
        var system = Make();
        int c = Add(system, new int2(33, 200), 0, speed: 2f, speedBias: 10f, commitBias: 10f);
        system.Step(Dt, in _p);
        SetCommit(system, c, -10f);

        bool refused = false;
        for (int tick = 0; tick < 40 && !refused; tick++)
        {
            system.Step(Dt, in _p);
            Assert.LessOrEqual(system.Store.Cell[c].x, 39);
            if (system.Store.Speed[c] == 0f)
            {
                refused = true;
                Assert.AreEqual(0f, system.Store.LegTime[c], "a refused step ends the leg");
            }
        }
        Assert.IsTrue(refused, "the leg never met the shore");
    }

    [Test]
    public void ALegEndsAfterItsMaximumSeconds()
    {
        _p.LegMaxSeconds = 1f;
        var system = Make();
        int c = Add(system, new int2(3, 200), 0, speed: 0.5f, speedBias: -10f, commitBias: 10f);
        system.Step(Dt, in _p);
        Assert.AreEqual(_p.LegMaxSeconds, system.Store.LegTime[c], 1e-6f);
        SetCommit(system, c, -10f);

        int ticks = 0;
        while (system.Store.LegTime[c] > 0f && ticks < 20)
        {
            system.Step(Dt, in _p);
            ticks++;
        }
        Assert.AreEqual(0f, system.Store.LegTime[c]);
        Assert.AreEqual((int)math.ceil(_p.LegMaxSeconds / Dt), ticks);
        Assert.AreEqual(3, system.Store.Cell[c].x, "it never moved, so the timeout ended the leg");
    }

    [Test]
    public void ALegEndsWhenTheCritterFlees()
    {
        var system = Make();
        int c = Add(system, new int2(3, 200), 0, speedBias: 10f, commitBias: 10f);
        system.Step(Dt, in _p);
        Assert.Greater(system.Store.LegTime[c], 0f);

        Add(system, new int2(6, 200), 0, size: 3f);
        system.Step(Dt, in _p);

        Assert.AreEqual(1, system.Store.Flee[c]);
        Assert.AreEqual(0f, system.Store.LegTime[c], "fleeing ends the leg");
        system.Step(Dt, in _p);
        Assert.AreEqual(0f, system.Store.LegTime[c], "a fleeing critter starts no leg");
    }

    [Test]
    public void TurnHasNoEffectDuringALegAndSteersWithoutOne()
    {
        var system = Make();
        int leg = Add(system, new int2(3, 200), 0, speed: 2f, speedBias: 10f, commitBias: 10f, turnBias: 10f);
        int free = Add(system, new int2(3, 220), 0, speed: 2f, speedBias: 10f, commitBias: -10f, turnBias: 10f);

        for (int tick = 0; tick < 4; tick++)
        {
            system.Step(Dt, in _p);
            Assert.AreEqual(0, system.Store.Heading[leg], $"tick {tick}");
        }
        Assert.AreNotEqual(0, system.Store.Heading[free], "the same Turn steers a critter without a leg");
    }

    [Test]
    public void ALegMovesWithItsCritterOnSwapBackAndIsClearedForANewOne()
    {
        var system = Make();
        int idle = Add(system, new int2(3, 200), 0, commitBias: -10f);
        int runner = Add(system, new int2(3, 210), 0, commitBias: 10f);
        system.Step(Dt, in _p);
        Assert.AreEqual(0f, system.Store.LegTime[idle]);
        Assert.Greater(system.Store.LegTime[runner], 0f);
        int2 target = system.Store.LegTarget[runner];

        system.Store.RemoveSwapBack(idle);
        Assert.AreEqual(1, system.Count);
        Assert.Greater(system.Store.LegTime[0], 0f, "the leg moved with its critter");
        Assert.AreEqual(target, system.Store.LegTarget[0]);

        system.Store.RemoveSwapBack(0);
        int fresh = Add(system, new int2(3, 230), 0);
        Assert.AreEqual(0f, system.Store.LegTime[fresh], "a new critter in a used slot has no leg");
    }
}
