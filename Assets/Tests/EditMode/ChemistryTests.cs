using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;

public class ChemistryTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = ScriptableObject.CreateInstance<SimulationRules>();

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_rules);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    private SimulationRules.ReactionRule Fireable(SimulationRules.ReactionRule rule)
    {
        rule.rate = 1f;
        rule.cellRate = 1f;
        return rule;
    }

    private static NativeArray<float> Filled(int length, float value)
    {
        var a = new NativeArray<float>(length, Allocator.Temp);
        for (int i = 0; i < length; i++) a[i] = value;
        return a;
    }

    private static float4 Mass(ChemistryTable table, NativeArray<float> amounts)
        => ChemistryMath.ElementMass(table.View, amounts, 0);

    [Test]
    public void CellsSpawnAndRenderByDefault()
    {
        var p = _rules.BuildBiosphereParams();
        Assert.IsTrue(_rules.BiosphereEnabled);
        Assert.IsTrue(p.Enabled);
        Assert.IsTrue(_rules.BiosphereViewEnabled);
        Assert.Greater(p.FoundersPerChunk, 0);
        Assert.Greater(p.ReseedRate, 0f);
    }

    [Test]
    public void NothingExistsWhileOff()
    {
        SetField(_rules, "biosphereEnabled", false);
        Assert.IsFalse(_rules.BiosphereEnabled);
        Assert.IsFalse(_rules.BuildBiosphereParams().Enabled);
        Assert.IsNull(new ColonyFood(16, new EnergyLedger()).Biosphere);
    }

    [Test]
    public void DefaultDataHasFourElementsAndEightSubstances()
    {
        Assert.AreEqual(4, _rules.BiosphereElements.Length);
        Assert.AreEqual(ChemistryTable.MaxSubstances, _rules.BiosphereSubstances.Length);
        using var table = ChemistryTable.Build(_rules);
        Assert.AreEqual(8, table.Substances);
        Assert.AreEqual(0, table.Rejected);
    }

    [Test]
    public void EveryDefaultReactionConservesEachElement()
    {
        var reactions = _rules.BiosphereReactions;
        Assert.Greater(reactions.Length, 0);

        for (int i = 0; i < reactions.Length; i++)
        {
            SetField(_rules, "biosphereReactions", new[] { Fireable(reactions[i]) });
            using var table = ChemistryTable.Build(_rules);
            Assert.AreEqual(0, table.Rejected, reactions[i].name);

            var amounts = Filled(table.Substances, 5f);
            float4 before = Mass(table, amounts);
            float energy = ChemistryMath.React(table.View, amounts, 0, 0.5f, false, 0f);

            bool changed = false;
            for (int s = 0; s < table.Substances; s++) changed |= amounts[s] != 5f;
            Assert.IsTrue(changed, $"{reactions[i].name} did not fire");
            Assert.AreNotEqual(0f, energy, reactions[i].name);

            float4 after = Mass(table, amounts);
            for (int e = 0; e < 4; e++)
                Assert.AreEqual(before[e], after[e], 1e-3f * before[e], $"{reactions[i].name} element {e}");
            amounts.Dispose();
        }
    }

    [Test]
    public void FullRunOfAllReactionsConservesEachElementAndStaysNonNegative()
    {
        var reactions = _rules.BiosphereReactions;
        for (int i = 0; i < reactions.Length; i++) reactions[i] = Fireable(reactions[i]);
        SetField(_rules, "biosphereReactions", reactions);
        using var table = ChemistryTable.Build(_rules);

        var rng = new System.Random(7);
        var amounts = new NativeArray<float>(table.Substances, Allocator.Temp);
        for (int trial = 0; trial < 200; trial++)
        {
            for (int s = 0; s < amounts.Length; s++) amounts[s] = (float)rng.NextDouble() * 4f;
            float4 before = Mass(table, amounts);
            for (int step = 0; step < 20; step++) ChemistryMath.React(table.View, amounts, 0, 0.7f, step % 2 == 0, 0f);
            float4 after = Mass(table, amounts);
            for (int s = 0; s < amounts.Length; s++) Assert.GreaterOrEqual(amounts[s], 0f);
            for (int e = 0; e < 4; e++) Assert.AreEqual(before[e], after[e], 1e-3f * math.max(before[e], 1f));
        }
        amounts.Dispose();
    }

    [Test]
    public void ReactionWithMissingReactantDoesNotChangeTheField()
    {
        var respiration = Fireable(_rules.BiosphereReactions[0]);
        SetField(_rules, "biosphereReactions", new[] { respiration });
        using var table = ChemistryTable.Build(_rules);

        int glucose = respiration.reactants[0].substance;
        int oxygen = respiration.reactants[1].substance;

        for (int missing = 0; missing < 2; missing++)
        {
            var amounts = Filled(table.Substances, 3f);
            amounts[missing == 0 ? glucose : oxygen] = 0f;
            var snapshot = new float[amounts.Length];
            amounts.CopyTo(snapshot);

            float energy = ChemistryMath.React(table.View, amounts, 0, 1f, false, 0f);

            Assert.AreEqual(0f, energy);
            for (int s = 0; s < amounts.Length; s++) Assert.AreEqual(snapshot[s], amounts[s]);
            amounts.Dispose();
        }
    }

    [Test]
    public void UnbalancedReactionIsRejectedAndNeverFires()
    {
        var bad = new SimulationRules.ReactionRule
        {
            name = "Bad",
            reactants = new[] { new SimulationRules.ChemTerm(0, 1) },
            products = new[] { new SimulationRules.ChemTerm(1, 1) },
            rate = 1f, cellRate = 1f, energyYield = 5f
        };
        SetField(_rules, "biosphereReactions", new[] { bad });
        using var table = ChemistryTable.Build(_rules);
        Assert.AreEqual(1, table.Rejected);

        var amounts = Filled(table.Substances, 2f);
        float energy = ChemistryMath.React(table.View, amounts, 0, 1f, false, 0f);
        Assert.AreEqual(0f, energy);
        for (int s = 0; s < amounts.Length; s++) Assert.AreEqual(2f, amounts[s]);
        amounts.Dispose();
    }

    [Test]
    public void DiffusionConservesTheTotalOfEachSubstanceOnAClosedField()
    {
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        using var field = new ChemistryField(8, in view);

        var rng = new System.Random(11);
        var cur = field.Current;
        for (int i = 0; i < cur.Length; i++) cur[i] = (float)rng.NextDouble() * 5f;

        var before = new float[field.Channels];
        for (int ch = 0; ch < field.Channels; ch++) before[ch] = field.SubstanceTotal(ch);

        for (int step = 0; step < 50; step++)
        {
            field.ScheduleDiffusion(in view, 0.5f, default).Complete();
            field.Flip();
        }

        for (int ch = 0; ch < field.Channels; ch++)
            Assert.AreEqual(before[ch], field.SubstanceTotal(ch), 1e-3f * before[ch], $"channel {ch}");

        var now = field.Current;
        for (int i = 0; i < now.Length; i++) Assert.GreaterOrEqual(now[i], 0f);
    }

    [Test]
    public void DiffusionDoesNotWriteTheBufferItReads()
    {
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        using var field = new ChemistryField(4, in view);

        var read = field.Current;
        for (int i = 0; i < read.Length; i++) read[i] = i % 7;
        var snapshot = new float[read.Length];
        read.CopyTo(snapshot);

        field.ScheduleDiffusion(in view, 0.5f, default).Complete();

        for (int i = 0; i < read.Length; i++) Assert.AreEqual(snapshot[i], read[i]);
    }

    [Test]
    public void DiffusionSpreadsAPointSourceToItsNeighbours()
    {
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        using var field = new ChemistryField(4, in view);

        var cur = field.Current;
        for (int i = 0; i < cur.Length; i++) cur[i] = 0f;
        int ch = 1;
        cur[5 * field.Channels + ch] = 10f;

        field.ScheduleDiffusion(in view, 1f, default).Complete();
        field.Flip();

        var now = field.Current;
        Assert.Less(now[5 * field.Channels + ch], 10f);
        Assert.Greater(now[4 * field.Channels + ch], 0f);
        Assert.Greater(now[6 * field.Channels + ch], 0f);
        Assert.Greater(now[1 * field.Channels + ch], 0f);
        Assert.Greater(now[9 * field.Channels + ch], 0f);
    }
}
