using System;
using NUnit.Framework;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class BuildingPlanTests : BuildingWorldFixture
{
    [SetUp]
    public void SetUp() => Build();

    [TearDown]
    public void TearDown() => Release();

    private static GeneticParameters RandomGenes(ref Unity.Mathematics.Random random)
    {
        var genes = GeneticParameters.Neutral;
        var span = GeneticParameters.AsSpan(ref genes);
        for (int g = GeneticParameters.IdxBuildRadius; g <= GeneticParameters.IdxBuildMaterial; g++)
        {
            var range = GeneticParameters.ParameterRanges[g];
            span[g] = random.NextFloat(range.min, range.max);
        }
        return genes;
    }

    private static BuildingLimits Limits(int span = 4) => new BuildingLimits(384, 8, 12, span, 1.2f, 0f);

    [Test]
    public void RunTimePlanAndAssetPlaceTheSameCells()
    {
        var genes = WalledGenes(0.6f);
        var plan = new BuildPlan();
        var rng = new XorShift32(11u);
        var limits = Limits(0);
        Assert.IsTrue(BuildingDevelopment.Develop(in genes, new FlatProbe(), in limits, new[] { Material }, ref rng, plan));
        Assert.Greater(plan.CellCount, 4);

        var cells = new BlueprintCell[plan.CellCount];
        for (int i = 0; i < cells.Length; i++) cells[i] = plan.CellAt(i);
        var blueprint = BlueprintFixtures.MakeBlueprint(5, plan.MaxCells, plan.MaxRadius, cells);
        try
        {
            Assert.AreEqual(BlueprintReject.None, BlueprintRules.Check(plan, Registry));
            Assert.IsTrue(blueprint.TryValidate(Registry, out var reason), reason.ToString());

            var fromPlan = WorldEdits.TryPlaceBlueprint(Map, Registry, plan, Self, 20f, Anchor, new UnlimitedStock());
            var stood = new bool[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                long pos = WorldEdits.BlueprintCellPos(Anchor, cells[i].Offset);
                stood[i] = Map.TryGetObject(pos, cells[i].Level, out _);
                Assert.IsTrue(WorldEdits.Remove(Map, pos, cells[i].Level, cells[i].ObjectId, true));
            }

            var fromAsset = WorldEdits.TryPlaceBlueprint(Map, Registry, blueprint, Self, 20f, Anchor, new UnlimitedStock());
            Assert.AreEqual(fromPlan.Placed, fromAsset.Placed);
            Assert.AreEqual(fromPlan.Failed, fromAsset.Failed);
            Assert.AreEqual(fromPlan.Result, fromAsset.Result);
            Assert.AreEqual(fromPlan.Placement, fromAsset.Placement);
            Assert.AreEqual(WorldEditResult.Ok, fromAsset.Result);
            for (int i = 0; i < cells.Length; i++)
                Assert.AreEqual(stood[i], Map.TryGetObject(WorldEdits.BlueprintCellPos(Anchor, cells[i].Offset), cells[i].Level, out _), $"cell {i}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(blueprint);
        }
    }

    [Test]
    public void PlanAndAssetAgreeOnRefusals()
    {
        var plan = new BuildPlan();
        plan.TryAdd(0, 0, 0, Material);
        plan.TryAdd(0, 0, 1, Material);
        plan.TryAdd(5, 5, 1, Material);
        var cells = new[] { plan.CellAt(0), plan.CellAt(1), plan.CellAt(2) };
        var blueprint = BlueprintFixtures.MakeBlueprint(5, plan.MaxCells, plan.MaxRadius, cells);
        try
        {
            blueprint.TryValidate(Registry, out var asset);
            Assert.AreEqual(asset, BlueprintRules.Check(plan, Registry));
            Assert.AreNotEqual(BlueprintReject.None, asset);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(blueprint);
        }
    }

    [Test]
    public void EveryDevelopedPlanValidates()
    {
        var random = new Unity.Mathematics.Random(2024u);
        var plan = new BuildPlan();
        int developed = 0;
        for (int n = 0; n < 1000; n++)
        {
            var genes = RandomGenes(ref random);
            var rng = new XorShift32(random.NextUInt() | 1u);
            if (!BuildingDevelopment.Develop(in genes, new FlatProbe(), Limits(), new[] { Material }, ref rng, plan)) continue;
            developed++;
            Assert.AreEqual(BlueprintReject.None, BlueprintRules.Check(plan, Registry), $"genome {n}");
            Assert.LessOrEqual(plan.CellCount, 384);
        }
        Assert.Greater(developed, 900);
    }

    [Test]
    public void NoRoofShareGivesNoUpperCells()
    {
        var random = new Unity.Mathematics.Random(9u);
        var plan = new BuildPlan();
        for (int n = 0; n < 300; n++)
        {
            var genes = RandomGenes(ref random);
            genes.BuildRoofShare = 0f;
            var rng = new XorShift32(random.NextUInt() | 1u);
            if (!BuildingDevelopment.Develop(in genes, new FlatProbe(), Limits(), new[] { Material }, ref rng, plan)) continue;
            for (int i = 0; i < plan.CellCount; i++) Assert.AreEqual(0, plan.CellAt(i).Level, $"genome {n} cell {i}");
        }
    }

    [Test]
    public void ALargerRadiusNeverShrinksTheFootprint()
    {
        var random = new Unity.Mathematics.Random(77u);
        var small = new BuildPlan();
        var large = new BuildPlan();
        for (int n = 0; n < 300; n++)
        {
            var genes = RandomGenes(ref random);
            uint seed = random.NextUInt() | 1u;
            float low = random.NextFloat(2f, 6f);
            genes.BuildRadius = low;
            var a = new XorShift32(seed);
            BuildingDevelopment.Develop(in genes, new FlatProbe(), Limits(), new[] { Material }, ref a, small);
            genes.BuildRadius = low + random.NextFloat(0f, 7f - low);
            var b = new XorShift32(seed);
            BuildingDevelopment.Develop(in genes, new FlatProbe(), Limits(), new[] { Material }, ref b, large);
            Assert.GreaterOrEqual(large.FootprintTiles, small.FootprintTiles, $"genome {n}");
        }
    }

    [Test]
    [Category("Performance")]
    public void DevelopmentAllocatesNothingOnceWarm()
    {
        var genes = WalledGenes();
        var plan = new BuildPlan();
        var materials = new[] { Material };
        var limits = Limits();
        var rng = new XorShift32(5u);
        BuildingDevelopment.Develop(in genes, new FlatProbe(), in limits, materials, ref rng, plan);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            rng = new XorShift32((uint)(i + 1));
            BuildingDevelopment.Develop(in genes, new FlatProbe(), in limits, materials, ref rng, plan);
        }
        Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
