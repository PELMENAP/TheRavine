using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.EntitySystem.Critters;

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
        var instances = new CritterInstances();
        Assert.IsFalse(instances.Built);
        foreach (int g in new[] { -1, 0, 1, look.SpeciesCount - 1, look.SpeciesCount, 1000 })
            Assert.AreEqual(0, instances.CountOf(g), $"species {g}");
    }

    [Test]
    public void RebuildMarksTheInstancesBuiltAndCountsTheCritter()
    {
        var look = CritterLook.Build(_rules);
        CritterLifecycleTests.AddCritter(_system, 1, new float2(30f, 30f), 10f);
        var instances = new CritterInstances();

        instances.Rebuild(_system, 30f, 30f, look);

        Assert.IsTrue(instances.Built);
        Assert.AreEqual(1, instances.Total);
        Assert.AreEqual(1, instances.CountOf(1));
        Assert.AreEqual(0, instances.CountOf(0));
        Assert.AreEqual(0, instances.CountOf(look.SpeciesCount + 4));
    }
}
