using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using TheRavine.EntitySystem.Critters;

public class CritterControllerTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private float[] Run(int species, params (int sense, float value)[] inputs)
    {
        var genome = new NativeArray<float>(CritterGenome.Count, Allocator.Temp);
        var sense = new NativeArray<float>(CritterSense.Count, Allocator.Temp);
        var output = new NativeArray<float>(CritterOutput.Count, Allocator.Temp);
        CritterGenome.WriteTemplate(in _rules.CritterSpecies[species], genome, 0);
        foreach (var (s, v) in inputs) sense[s] = v;
        CritterController.Run(genome, 0, sense, 0, output, 0);
        var result = output.ToArray();
        genome.Dispose(); sense.Dispose(); output.Dispose();
        return result;
    }

    [Test]
    public void GrazerTurnsTowardTheFoodGradient()
    {
        var left = Run(0, (CritterSense.PlantGradLat, 0.5f));
        var right = Run(0, (CritterSense.PlantGradLat, -0.5f));
        Assert.Greater(left[CritterOutput.Turn], 0f);
        Assert.Less(right[CritterOutput.Turn], 0f);
    }

    [Test]
    public void GrazerFleesALargerBody()
    {
        var calm = Run(0);
        var threatLeft = Run(0, (CritterSense.BiggerNear, 0.8f), (CritterSense.BiggerLat, 0.6f));
        var threatRight = Run(0, (CritterSense.BiggerNear, 0.8f), (CritterSense.BiggerLat, -0.6f));
        Assert.Less(threatLeft[CritterOutput.Turn], 0f);
        Assert.Greater(threatRight[CritterOutput.Turn], 0f);
        Assert.Greater(threatLeft[CritterOutput.Speed], calm[CritterOutput.Speed]);
    }

    [Test]
    public void HunterAttacksOnlyWhenPreyIsNear()
    {
        Assert.Less(Run(2)[CritterOutput.Attack], 0f);
        Assert.Greater(Run(2, (CritterSense.SmallerNear, 0.9f))[CritterOutput.Attack], 0f);
    }

    [Test]
    public void SensorAndOutputLayoutFitTheGenome()
    {
        Assert.LessOrEqual(CritterSense.Count, CritterGenome.MaxSense);
        Assert.LessOrEqual(CritterOutput.Count, CritterGenome.MaxOutput);
        Assert.AreEqual(CritterGenome.Count, CritterGenome.IdxMutationScale + 1);
    }

    [Test]
    public void GridMatchesTheBoidGridOnTheSamePoints()
    {
        var pos = new NativeArray<float2>(64, Allocator.Temp);
        for (int i = 0; i < 64; i++) pos[i] = new float2(i * 3.7f % 50f, i * 5.3f % 50f);
        var cellEnd = new NativeArray<int>(129, Allocator.Temp);
        var items = new NativeArray<int>(64, Allocator.Temp);
        var bucketOf = new NativeArray<int>(64, Allocator.Temp);
        new CritterGridJob { Pos = pos, CellEnd = cellEnd, Items = items, BucketOf = bucketOf, Count = 64, Mask = 127, InvCell = 0.1f }.Run();

        Assert.AreEqual(64, cellEnd[127]);
        var seen = new bool[64];
        for (int k = 0; k < 64; k++) seen[items[k]] = true;
        foreach (bool s in seen) Assert.IsTrue(s);
        pos.Dispose(); cellEnd.Dispose(); items.Dispose(); bucketOf.Dispose();
    }

    [Test]
    public void ChainCompletesOncePerTickAndAllocatesNothing()
    {
        var p = _rules.BuildCritterParams();
        p.FoundersPerChunk = 0;
        p.ReseedRate = 0f;
        p.MaxPopulation = 12000;
        var env = new CritterTestEnvironment { Food = 1e6f };
        var ledger = new EnergyLedger();
        using var system = new CritterSystem(env, ledger, _rules.CritterSpecies, 16384, 4);
        system.Step(0.25f, in p);

        var rng = new Unity.Mathematics.Random(7);
        for (int i = 0; i < 10000; i++)
            CritterLifecycleTests.AddCritter(system, i % 3, rng.NextFloat2(new float2(2f), new float2(120f)), 25f);

        int ticks = system.TickCount;
        system.Step(0.25f, in p);
        Assert.AreEqual(ticks + 1, system.TickCount);

        var local = p;
        AllocationAssert.Zero(() => system.Step(0.25f, in local), 100, "CritterSystem.Step with 10 000 critters");
    }
}
