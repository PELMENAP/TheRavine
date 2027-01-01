using NUnit.Framework;
using UnityEngine;

[Category("Core")]
public class SeasonTintTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        SimulationRules.Bind(_rules);
    }

    [TearDown]
    public void TearDown()
    {
        SimulationRules.Bind(null);
        Object.DestroyImmediate(_rules);
    }

    [Test]
    public void WinterTintRisesAndFallsWithoutJumps()
    {
        float period = _rules.SeasonPeriod;
        float previous = SeasonClock.WinterTint(0f);
        float min = previous, max = previous;
        for (float t = 0.5f; t <= period * 2f; t += 0.5f)
        {
            float tint = SeasonClock.WinterTint(t);
            Assert.LessOrEqual(Mathf.Abs(tint - previous), 0.05f, "tint jumps at " + t);
            previous = tint;
            min = Mathf.Min(min, tint);
            max = Mathf.Max(max, tint);
        }
        Assert.AreEqual(0f, min, 1e-5f);
        Assert.AreEqual(1f, max, 1e-5f);
    }

    [Test]
    public void WinterTintIsFullInsideWinterAndZeroInSummer()
    {
        float period = _rules.SeasonPeriod;
        Assert.AreEqual(1f, SeasonClock.WinterTint(period * 0.75f), 1e-5f);
        Assert.AreEqual(0f, SeasonClock.WinterTint(period * 0.25f), 1e-5f);
    }
}
