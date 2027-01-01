using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

[Category("Core")]
public class LiveRulesTests
{
    private SimulationRules _asset;
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _asset = ScriptableObject.CreateInstance<SimulationRules>();
        _rules = _asset.CreateLawApplied();
        SimulationRules.Bind(_rules);
    }

    [TearDown]
    public void TearDown()
    {
        SeasonClock.Reset();
        SimulationRules.Bind(null);
        Object.DestroyImmediate(_rules);
        Object.DestroyImmediate(_asset);
    }

    private float Read(SimulationRules rules, string name)
    {
        Assert.IsTrue(rules.TryRead(name, out object value, out _));
        return (float)value;
    }

    [Test]
    public void ChangeStaysOutOfTheAssetAndIsReset()
    {
        float original = Read(_asset, "basalEnergyDrain");
        Assert.AreEqual(RuleEdit.Ok, _rules.SetLive("BASALENERGYDRAIN", original + 0.5f, out float applied));
        Assert.AreEqual(original + 0.5f, applied, 1e-5f);
        Assert.AreEqual(original, Read(_asset, "basalEnergyDrain"));
        Assert.AreEqual(1, _rules.LiveChanges.Count);

        Assert.AreEqual(1, _rules.ResetLive());
        Assert.AreEqual(original, Read(_rules, "basalEnergyDrain"), 1e-5f);
    }

    [Test]
    public void LawsStillActOnAChangedRule()
    {
        var multipliers = new float[(int)VarianceAxis.Count];
        for (int i = 0; i < multipliers.Length; i++) multipliers[i] = 1f;
        multipliers[(int)VarianceAxis.Metabolism] = 2f;
        _rules.ApplyLaws(multipliers);

        _rules.SetLive("basalEnergyDrain", 0.4f, out float applied);
        Assert.AreEqual(0.8f, applied, 1e-5f);
        _rules.ApplyLaws(multipliers);
        Assert.AreEqual(0.8f, Read(_rules, "basalEnergyDrain"), 1e-5f);
    }

    [Test]
    public void RefusesWhatCannotChangeInARunningWorld()
    {
        Assert.AreEqual(RuleEdit.Unknown, _rules.SetLive("noSuchRule", 1f, out _));
        Assert.AreEqual(RuleEdit.NotLive, _rules.SetLive("taskCapacity", 1f, out _));
        Assert.AreEqual(RuleEdit.NotLive, _asset.SetLive("basalEnergyDrain", 1f, out _));
        Assert.AreEqual(RuleEdit.OutOfRange, _rules.SetLive("basalEnergyDrain", -1f, out _));
        Assert.AreEqual(RuleEdit.OutOfRange, _rules.SetLive("basalEnergyDrain", float.NaN, out _));
        Assert.AreEqual(RuleEdit.OutOfRange, _rules.SetLive("basalEnergyDrain", 1e9f, out _));
    }

    [Test]
    public void SearchIsBoundedAndCountsEverything()
    {
        var names = new List<string>();
        int total = SimulationRules.FindNames("season", names, 1);
        Assert.AreEqual(1, names.Count);
        Assert.GreaterOrEqual(total, 1);
        Assert.AreEqual(0, SimulationRules.FindNames("noSuchRule", names, 10));
    }

    [Test]
    public void SeasonGoesOnFromTheChosenPhase()
    {
        const float now = 1234.5f;
        SeasonClock.SetPhase(0.75f, now);
        Assert.AreEqual(0.75f, SeasonClock.Phase(now), 1e-3f);
        Assert.AreEqual(-1f, SeasonClock.Value(now), 1e-3f);

        SeasonClock.SetPhase(0.25f, now);
        Assert.AreEqual(1f, SeasonClock.Value(now), 1e-3f);
        Assert.AreEqual(0.5f, SeasonClock.Phase(now + _rules.SeasonPeriod * 0.25f), 1e-3f);

        SeasonClock.Reset();
        Assert.AreEqual(0f, SeasonClock.Phase(0f), 1e-6f);
    }
}
