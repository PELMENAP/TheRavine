using NUnit.Framework;
using TheRavine.Base;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Critters;

[Category("Core")]
public class CritterInstancesTests
{
    private SimulationRules _rules;
    private CritterSystem _system;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        var p = _rules.BuildCritterParams();
        _system = new CritterSystem(new CritterTestEnvironment(), new EnergyLedger(), _rules.CritterSpecies, p.Capacity, 4);
    }

    [TearDown]
    public void TearDown()
    {
        _system.Dispose();
        TestRules.Release(_rules);
    }

    [Test]
    public void FreshInstancesAreNotBuiltAndEveryCountIsZero()
    {
        var look = CritterLook.Build(_rules);
        using var instances = new CritterInstances();
        Assert.IsFalse(instances.Built);
        foreach (int g in new[] { -1, 0, 1, look.SpeciesCount - 1, look.SpeciesCount, 1000 })
            Assert.AreEqual(0, instances.CountOf(g), $"species {g}");
    }

    [Test]
    public void RebuildMarksTheInstancesBuiltAndCountsTheCritter()
    {
        var look = CritterLook.Build(_rules);
        CritterLifecycleTests.AddCritter(_system, 1, new float2(30f, 30f), 10f);
        using var instances = new CritterInstances();

        instances.Rebuild(_system, 30f, 30f, look);

        Assert.IsTrue(instances.Built);
        Assert.AreEqual(1, instances.Total);
        Assert.AreEqual(1, instances.CountOf(1));
        Assert.AreEqual(0, instances.CountOf(0));
        Assert.AreEqual(0, instances.CountOf(look.SpeciesCount + 4));
    }

    // Every critter near the camera, one by one: what the jobs have to draw.
    private static void AssertDrawn(CritterSystem system, CritterInstances instances, float2 at, CritterLook look, float f)
    {
        var next = new int[look.SpeciesCount];
        int total = 0;
        var store = system.Store;
        for (int i = 0; i < store.Count; i++)
        {
            float2 p = CritterInstances.Drawn(store.Prev[i], store.Cell[i], f);
            if (math.distancesq(p, at) > look.Radius * look.Radius) continue;

            int g = store.Species[i];
            float body = store.Genome[CritterStore.GenomeOffset(i) + CritterGenome.IdxSize];
            float size = look.BaseSize * look.SpeciesScale[g] * math.sqrt(math.max(body, 0.05f));
            var expected = Matrix4x4.TRS(new Vector3(p.x, system.World.HeightAt(p) + size * 0.5f, p.y),
                Quaternion.Euler(0f, -store.Heading[i] * CritterHeading.Angle * Mathf.Rad2Deg, 0f), new Vector3(size, size, size * 1.5f));
            Matrix4x4 drawn = instances.Matrices[instances.OffsetOf(g) + next[g]++];
            for (int k = 0; k < 16; k++) Assert.AreEqual(expected[k], drawn[k], 1e-3f, $"critter {i}, element {k}");
            total++;
        }
        Assert.AreEqual(total, instances.Total);
        for (int g = 0; g < look.SpeciesCount; g++) Assert.AreEqual(next[g], instances.CountOf(g), $"species {g}");
        Assert.Greater(total, 0);
        Assert.Less(total, store.Count);
    }

    [Test]
    [Category("Performance")]
    public void TheJobsDrawWhatACritterByCritterPassDraws()
    {
        var look = CritterLook.Build(_rules);
        look.Radius = 40f;
        _system.World.Sync(new CritterTestEnvironment { Keys = CritterTestEnvironment.ChunkBlock(2) }, true);
        var rng = new Unity.Mathematics.Random(5);
        for (int i = 0; i < 600; i++)
            CritterLifecycleTests.AddCritter(_system, i % look.SpeciesCount, rng.NextFloat2(new float2(4f), new float2(250f)), 10f);
        var prev = _system.Store.Prev;
        var heading = _system.Store.Heading;
        for (int i = 0; i < 600; i++)
        {
            prev[i] = _system.Store.Cell[i] + CritterHeading.StepOf((byte)(i & 7));
            heading[i] = (byte)(i % 8);
        }
        var heights = _system.World.Heights;
        for (int i = 0; i < heights.Length; i++) heights[i] = (i * 7 % 13) * 0.25f;

        using var instances = new CritterInstances();
        // The second and third camera reuse the candidates of the first, the last one gathers its own.
        foreach (float x in new[] { 120f, 124f, 127f, 160f })
        foreach (float f in new[] { 0f, 0.3f, 1f })
        {
            instances.Rebuild(_system, x, 128f, look, f);
            AssertDrawn(_system, instances, new float2(x, 128f), look, f);
        }

        _system.Store.RemoveSwapBack(0);
        instances.Rebuild(_system, 160f, 128f, look, 0.5f);
        AssertDrawn(_system, instances, new float2(160f, 128f), look, 0.5f);

        AllocationAssert.Zero(() => instances.Rebuild(_system, 160f, 128f, look, 0.5f), 100, "CritterInstances.Rebuild");
    }

    [Test]
    public void FrustumExcludesCrittersBehindCameraWithoutRerunningGather()
    {
        var look = CritterLook.Build(_rules);
        look.Radius = 60f;
        CritterLifecycleTests.AddCritter(_system, 0, new float2(100f, 100f), 10f);
        CritterLifecycleTests.AddCritter(_system, 0, new float2(100f, 140f), 10f);

        float3 eye = new(100f, 2f, 120f);
        var north = InstanceCullParams.FromFrustum(
            Frustum6.FromPerspective(eye, new float3(0, 0, 1), new float3(1, 0, 0), new float3(0, 1, 0), 70f, 1.5f, 1f, 100f));
        var south = InstanceCullParams.FromFrustum(
            Frustum6.FromPerspective(eye, new float3(0, 0, -1), new float3(-1, 0, 0), new float3(0, 1, 0), 70f, 1.5f, 1f, 100f));

        using var instances = new CritterInstances();
        instances.Rebuild(_system, 100f, 120f, look, 1f, in north);
        Assert.AreEqual(1, instances.Total);
        Assert.AreEqual(1, instances.CountOf(0));
        Assert.Greater(instances.Matrices[instances.OffsetOf(0)].GetColumn(3).z, 120f);
        int gathersAfterFirst = instances.GatherRuns;

        instances.Rebuild(_system, 100f, 120f, look, 1f, in south);
        Assert.AreEqual(1, instances.Total);
        Assert.AreEqual(1, instances.CountOf(0));
        Assert.Less(instances.Matrices[instances.OffsetOf(0)].GetColumn(3).z, 120f);
        Assert.AreEqual(gathersAfterFirst, instances.GatherRuns);
    }

    [Test]
    public void ProjectedSizeCullsDistantCritterDespiteNearbyCritterInSameSpecies()
    {
        var look = CritterLook.Build(_rules);
        look.Radius = 100f;
        look.BaseSize = 0.2f;
        look.SpeciesScale[0] = 1f;
        CritterLifecycleTests.AddCritter(_system, 0, new float2(100f, 106f), 10f);
        CritterLifecycleTests.AddCritter(_system, 0, new float2(100f, 180f), 10f);

        float3 eye = new(100f, 1f, 100f);
        var cam = new CameraFrustumState
        {
            Frustum = Frustum6.FromPerspective(eye, new float3(0, 0, 1), new float3(1, 0, 0), new float3(0, 1, 0), 60f, 1.5f, 0.5f, 200f),
            Position = eye,
            Forward = new float3(0, 0, 1),
            IsOrthographic = false,
            FovDegrees = 60f,
            PixelHeight = 600,
            RenderScale = 1f,
            NearClip = 0.5f,
            Valid = true
        };
        var cull = InstanceCullParams.FromState(in cam, true, true, 0f, 3f, 0.15f);

        using var instances = new CritterInstances();
        instances.Rebuild(_system, 100f, 120f, look, 1f, in cull);
        Assert.AreEqual(1, instances.Total);
        Assert.AreEqual(1, instances.CountOf(0));
        Assert.Less(instances.Matrices[instances.OffsetOf(0)].GetColumn(3).z, 120f);
    }
}
