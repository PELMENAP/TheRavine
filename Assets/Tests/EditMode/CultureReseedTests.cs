using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class CultureReseedTests
{
    [Test]
    public void SeededBandIsRepeatableAndNeverAcceptsUnknownGround()
    {
        var a = new float2[4];
        var b = new float2[4];
        a[0] = b[0] = new float2(-300, 180);
        foreach (var sites in new[] { a, b })
            Assert.AreEqual(3, ColonySites.ChooseBand(sites, 1, 3, 2775, 600, 900, 60, 32, p => 1));
        CollectionAssert.AreEqual(a, b);
        Assert.That(math.distance(a[0], a[1]), Is.InRange(600f, 900f));
        Assert.Zero(ColonySites.ChooseBand(b, 1, 3, 2775, 600, 900, 60, 32, p => 0));
    }

    [Test]
    public void WorldSettingsAndDistanceBoundaries()
    {
        _rules.ApplyWorldFeatures(new TheRavine.Base.WorldConfiguration());
        Assert.AreEqual(3, _rules.ExtraCivilColonies);
        Assert.AreEqual(900f, _rules.ExtraColonyRadius);
        _rules.ApplyWorldFeatures(new TheRavine.Base.WorldConfiguration { startingSettlements = 0 });
        Assert.Zero(_rules.ExtraCivilColonies);
        Assert.False(ColonyApproximator.Far(368, false, _rules));
        Assert.True(ColonyApproximator.Far(369, false, _rules));
        Assert.True(ColonyApproximator.Far(321, true, _rules));
        Assert.False(ColonyApproximator.Far(320, true, _rules));
    }

    [Test]
    public void RegionBordersAreIndependentOfVisitOrder()
    {
        float2 Site(int x) => ColonySites.RegionalSite(2775, new int2(x, -1), 768, 60);
        float2 left = Site(-1), right = Site(0);
        Assert.AreEqual(right, Site(0));
        Assert.AreEqual(left, Site(-1));
        Assert.GreaterOrEqual(math.distance(left, right), 120);
    }

    [Test]
    public void AnUnfedColdSettlementDoesNotRecoverOnReturn()
    {
        using var colonies = new ColonyRegistry();
        var c = colonies.Add(float2.zero, null, 8);
        c.Count((int)Caste.Worker, 1);
        c.Cold = 1;
        c.Nest.Storage = 10;
        ColonyApproximator.UpdateRange(c, true, 0, _rules, null);
        ColonyApproximator.UpdateRange(c, false, 2, _rules, null);
        Assert.AreEqual(10 - 2 * (_rules.BasalEnergyDrain + _rules.ColdFuelRate), c.Nest.Storage, 0.001f);
        c.Nest.Storage = 0;
        ColonyApproximator.UpdateRange(c, true, 3, _rules, null);
        ColonyApproximator.UpdateRange(c, true, 10, _rules, null);
        Assert.Zero(c.Nest.Storage);
        Assert.Positive(c.UnmetFood);
    }

    private const int LstmHidden = 32;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        SimulationRules.Bind(_rules);
        ContextSlabs.Reserve(8);
    }

    [TearDown]
    public void TearDown()
    {
        ContextSlabs.DisposeAll();
        Object.DestroyImmediate(_rules);
        SimulationClock.Reset();
    }

    private void SetField(string name, object value)
        => typeof(SimulationRules).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);

    [Test]
    public void CopyHasZeroDistanceAndNoiseMovesItByTheRequestedAmount()
    {
        var a = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        var copy = new SharedHierarchicalBrain(a);
        var noisy = new SharedHierarchicalBrain(a);
        var other = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        try
        {
            Assert.AreEqual(0f, a.ExecutorCosineDistance(copy), 1e-5f);

            noisy.AddWeightNoise(0f);
            Assert.AreEqual(0f, a.ExecutorCosineDistance(noisy), 1e-5f);

            noisy.AddWeightNoise(0.3f);
            float small = a.ExecutorCosineDistance(noisy);
            Assert.Greater(small, 1e-4f);
            Assert.Less(small, 0.2f);

            Assert.Greater(a.ExecutorCosineDistance(other), 0.5f);
        }
        finally
        {
            a.Dispose();
            copy.Dispose();
            noisy.Dispose();
            other.Dispose();
        }
    }

    [Test]
    public void LargerWeightNoiseGivesLargerDistance()
    {
        var a = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        var weak = new SharedHierarchicalBrain(a);
        var strong = new SharedHierarchicalBrain(a);
        try
        {
            weak.AddWeightNoise(0.1f);
            strong.AddWeightNoise(0.5f);
            Assert.Less(a.ExecutorCosineDistance(weak), a.ExecutorCosineDistance(strong));
        }
        finally
        {
            a.Dispose();
            weak.Dispose();
            strong.Dispose();
        }
    }

    [Test]
    public void FissionParentIsTheLargestColonyOfTheSameArmAboveTheThreshold()
    {
        var registry = new ColonyRegistry();
        try
        {
            SetField("linkedCrossoverFraction", 0f);
            SetField("armNullPolicyFraction", 1f);
            var otherArm = registry.Add(new float2(0f, 0f), null, 4);
            SetField("armNullPolicyFraction", 0f);
            var small = registry.Add(new float2(10f, 0f), null, 4);
            var large = registry.Add(new float2(20f, 0f), null, 4);
            var extinct = registry.Add(new float2(30f, 0f), null, 4);

            otherArm.Count((int)Caste.Worker, 100);
            small.Count((int)Caste.Worker, 20);
            large.Count((int)Caste.Worker, 20);
            large.Count((int)Caste.Soldier, 10);
            large.Count(ColonyState.JuvenileBucket, 50);

            Assert.AreSame(large, ColonyPopulation.PickFissionParent(registry, extinct, 24));
            Assert.IsNull(ColonyPopulation.PickFissionParent(registry, extinct, 30));
            Assert.IsNull(ColonyPopulation.PickFissionParent(registry, large, 30));
        }
        finally
        {
            registry.Dispose();
        }
    }

    [Test]
    public void ReplacingTheBrainRecordsTheDonorColony()
    {
        var registry = new ColonyRegistry();
        var first = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        var second = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        try
        {
            var colony = registry.Add(new float2(0f, 0f), first, 4);
            Assert.AreEqual(0, colony.BrainDonorId);
            Assert.AreEqual("fresh", colony.BrainOrigin);

            colony.ReplaceBrain(second, "reseeded", 7);
            Assert.AreEqual(7, colony.BrainDonorId);
            Assert.AreEqual("reseeded", colony.BrainOrigin);
        }
        finally
        {
            registry.Dispose();
            first.Dispose();
        }
    }

    [Test]
    public void CultureRulesDefaultToTheOldBehaviour()
    {
        Assert.AreEqual(0, _rules.ExtraCivilColonies);
        Assert.AreEqual(ReseedMode.CloneBest, _rules.ReseedMode);
        Assert.IsTrue(_rules.FissionEnabled);
    }
}
