using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using TheRavine.EntitySystem.Critters;

[Category("Core")]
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
        Assert.AreEqual(CritterGenome.IdxSpeed + 1, CritterGenome.IdxDietWood);
        Assert.AreEqual(CritterGenome.IdxDietWood + 1, CritterGenome.IdxDietStone);
        Assert.AreEqual(CritterGenome.Count, CritterGenome.IdxDietStone + 1);
        Assert.AreEqual(CritterGenome.IdxMutationScale + 1, CritterGenome.IdxDietCarrion, "a new gene is appended, never inserted");
        Assert.AreEqual(CritterGenome.IdxDietCarrion + 1, CritterGenome.IdxDietCell);
        Assert.AreEqual(CritterGenome.IdxDietCell + 1, CritterGenome.IdxImmune);
    }

    [Test]
    public void GridPutsEveryCritterIntoItsFoodBlock()
    {
        var env = new CritterTestEnvironment { Keys = CritterTestEnvironment.ChunkBlock(2) };
        using var world = new CritterWorld();
        world.Sync(env, true);
        using var store = new CritterStore(64);
        for (int i = 0; i < 64; i++) store.AddCell(new int2(i * 7 % 128, i * 11 % 128), 0, 0, 1f);
        store.EnsureBuckets(world.BucketCount);
        new CritterGridJob
        {
            Cell = store.Cell, World = world.View, CellEnd = store.CellEnd, Items = store.Items, BucketOf = store.BucketOf,
            Count = 64, Buckets = world.BucketCount,
        }.Run();

        int total = 0;
        var seen = new bool[64];
        for (int b = 0; b < world.BucketCount; b++)
        {
            int start = b == 0 ? 0 : store.CellEnd[b - 1];
            for (int k = start; k < store.CellEnd[b]; k++)
            {
                int j = store.Items[k];
                int2 cell = store.Cell[j];
                Assert.IsTrue(world.View.TryLocateCell(cell, out int slot, out _, out int block));
                Assert.AreEqual(slot * CritterWorldView.Blocks + block, b);
                Assert.AreEqual(b, store.BucketOf[j]);
                seen[j] = true;
                total++;
            }
        }
        Assert.AreEqual(64, total);
        foreach (bool s in seen) Assert.IsTrue(s);
    }

    [Test]
    [Category("Performance")]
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
