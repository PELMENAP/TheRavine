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
        Assert.AreEqual(0, table.View.Reactions.Length);
        for (int s = 0; s < amounts.Length; s++) Assert.AreEqual(2f, amounts[s]);
        amounts.Dispose();
    }

    [Test]
    public void AcceptedReactionsAreCompactedAndZeroReactionsHaveEmptyTable()
    {
        var good = Fireable(_rules.BiosphereReactions[0]);
        var bad = new SimulationRules.ReactionRule
        {
            name = "Bad",
            reactants = new[] { new SimulationRules.ChemTerm(0, 1) },
            products = new[] { new SimulationRules.ChemTerm(1, 1) },
            rate = 1f, cellRate = 1f, energyYield = 5f
        };
        SetField(_rules, "biosphereReactions", new[] { bad, good, bad });
        using (var table = ChemistryTable.Build(_rules))
        {
            Assert.AreEqual(2, table.Rejected);
            Assert.AreEqual(1, table.View.Reactions.Length);
            Assert.AreEqual(good.energyYield, table.View.Reactions[0].EnergyYield, 1e-6f);
        }

        SetField(_rules, "biosphereReactions", System.Array.Empty<SimulationRules.ReactionRule>());
        using (var empty = ChemistryTable.Build(_rules))
        {
            Assert.AreEqual(0, empty.Rejected);
            Assert.AreEqual(0, empty.View.Reactions.Length);
            var amounts = Filled(empty.Substances, 3f);
            Assert.AreEqual(0f, ChemistryMath.React(empty.View, amounts, 0, 1f, false, 0f));
            for (int s = 0; s < amounts.Length; s++) Assert.AreEqual(3f, amounts[s]);
            amounts.Dispose();
        }
    }

    private static unsafe void DiffuseNaive(in ChemistryView chem, float* read, float* write, int side, float dt)
    {
        int channels = chem.Channels;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            int c = z * side + x;
            for (int ch = 0; ch < channels; ch++)
            {
                float k = math.min(0.25f, chem.Diffusion[ch] * dt);
                int i = c * channels + ch;
                float v = read[i];
                float acc = 0f;
                if (x > 0)        acc += read[i - channels] - v;
                if (x < side - 1) acc += read[i + channels] - v;
                if (z > 0)        acc += read[i - side * channels] - v;
                if (z < side - 1) acc += read[i + side * channels] - v;
                write[i] = v + k * acc;
            }
        }
    }

    [Test]
    public unsafe void OptimizedDiffusionMatchesNaiveReferenceAcrossSizes()
    {
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        var rng = new System.Random(29);

        foreach (int side in new[] { 1, 2, 3, 4, 5, 7, 8, 16 })
        {
            int len = side * side * view.Channels;
            var read = new NativeArray<float>(len, Allocator.Temp);
            var expected = new NativeArray<float>(len, Allocator.Temp);
            var actual = new NativeArray<float>(len, Allocator.Temp);
            try
            {
                for (int i = 0; i < len; i++) read[i] = (float)rng.NextDouble() * 10f;

                float* r = (float*)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(read);
                float* e = (float*)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(expected);
                float* a = (float*)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(actual);

                const float dt = 0.75f;
                DiffuseNaive(in view, r, e, side, dt);
                ChemistryKernels.Diffuse(in view, r, a, side, dt);

                for (int i = 0; i < len; i++)
                    Assert.AreEqual(expected[i], actual[i], 1e-4f * math.max(1f, math.abs(expected[i])), $"side {side} index {i}");
            }
            finally
            {
                read.Dispose();
                expected.Dispose();
                actual.Dispose();
            }
        }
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
