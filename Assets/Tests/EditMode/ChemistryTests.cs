using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;

[Category("Core")]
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
        Assert.IsNull(new ColonyFood(new EnergyLedger()).Biosphere);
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
        Assert.AreEqual(0, table.View.Environmental.Length);
        Assert.AreEqual(0, table.View.Intracellular.Length);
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
            Assert.AreEqual(0, empty.View.Environmental.Length);
            Assert.AreEqual(0, empty.View.Intracellular.Length);
            var amounts = Filled(empty.Substances, 3f);
            Assert.AreEqual(0f, ChemistryMath.React(empty.View, amounts, 0, 1f, false, 0f));
            for (int s = 0; s < amounts.Length; s++) Assert.AreEqual(3f, amounts[s]);
            amounts.Dispose();
        }
    }

    [TestCase(true, 7)]
    [TestCase(false, 2)]
    public void ExecutionMatchesSerializedOrderAndRates(bool inside, int count)
    {
        using var table = ChemistryTable.Build(_rules);
        var executable = inside ? table.View.Intracellular : table.View.Environmental;
        Assert.AreEqual(count, executable.Length);
        var actual = Filled(table.Substances, 3f);
        var expected = Filled(table.Substances, 3f);
        float expectedEnergy = 0f;
        int next = 0;
        foreach (var rule in _rules.BiosphereReactions)
        {
            float rate = inside ? rule.cellRate : rule.rate;
            if (!(rate > 0f)) continue;
            Assert.AreEqual(rate, executable[next].Rate);
            Assert.AreEqual(rule.energyYield, executable[next++].EnergyYield);
            float limit = float.MaxValue;
            foreach (var term in rule.reactants) limit = math.min(limit, expected[term.substance] / term.count);
            float extent = limit * rate;
            foreach (var term in rule.reactants) expected[term.substance] -= extent * term.count;
            foreach (var term in rule.products) expected[term.substance] += extent * term.count;
            expectedEnergy += extent * rule.energyYield;
        }
        Assert.AreEqual(count, next);
        Assert.AreEqual(expectedEnergy, ChemistryMath.React(table.View, actual, 0, 1f, inside, 0f), 1e-5f);
        for (int i = 0; i < actual.Length; i++) Assert.AreEqual(expected[i], actual[i], 1e-5f);
        actual.Dispose();
        expected.Dispose();
    }

    [TestCase(0f, 0f)]
    [TestCase(0f, 0.3f)]
    [TestCase(0.1f, 0f)]
    public void CategoriesCanBeDisabledIndependently(float rate, float cellRate)
    {
        var rule = _rules.BiosphereReactions[0];
        rule.rate = rate;
        rule.cellRate = cellRate;
        SetField(_rules, "biosphereReactions", new[] { rule });
        using var table = ChemistryTable.Build(_rules);
        Assert.AreEqual(1, table.View.Reactions.Length);
        Assert.AreEqual(rate > 0f ? 1 : 0, table.View.Environmental.Length);
        Assert.AreEqual(cellRate > 0f ? 1 : 0, table.View.Intracellular.Length);
        using var amounts = Filled(table.Substances, 3f);
        Assert.AreEqual(rate > 0f, ChemistryMath.React(table.View, amounts, 0, 1f, false, 0f) > 0f);
        Assert.AreEqual(cellRate > 0f, ChemistryMath.React(table.View, amounts, 0, 1f, true, 0f) > 0f);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(8)]
    [TestCase(64)]
    public void UniformStepsAndFirstFounderMatchTheFullField(int side)
    {
        const float dt = 0.25f;
        using var table = ChemistryTable.Build(_rules);
        var view = table.View;
        var p = _rules.BuildBiosphereParams();
        p.FieldSide = side;
        using var founder = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Persistent);
        using var compact = new ChunkBiosphere(0, in p, in view);
        using var spatial = new ChunkBiosphere(1, in p, in view);
        var field = compact.Field;
        Assert.AreEqual(side * side, field.CellCount);
        Assert.IsFalse(field.HasSpatialBuffers);
        var vector = (NativeArray<float>)typeof(ChemistryField).GetField("_a", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(field);
        Assert.AreEqual(view.Channels, vector.Length);
        var full = spatial.Field.Current;
        for (int ch = 0; ch < view.Channels; ch++)
        {
            vector[ch] = (ch + 1) * 0.25f;
            for (int c = 0; c < field.CellCount; c++) full[c * view.Channels + ch] = vector[ch];
        }

        for (uint tick = 1; tick <= 5; tick++)
        {
            compact.Schedule(in view, in p, founder, dt, 0f, tick, default).Complete();
            spatial.Schedule(in view, in p, founder, dt, 0f, tick, default).Complete();
            Assert.IsTrue(field.IsUniform);
            Assert.AreEqual((tick & 1) != 0, field.Flipped);
            Assert.IsFalse(field.HasSpatialBuffers);
            for (int e = 0; e < 4; e++)
            {
                float expected = spatial.Sums[CellTally.Mass + e];
                Assert.AreEqual(expected, compact.Sums[CellTally.Mass + e], 1e-3f * math.max(expected, 1f));
            }
            float4 mass = spatial.Field.ElementMass(in view);
            Assert.IsTrue(math.all(math.abs(field.ElementMass(in view) - mass) <= 1e-3f * math.max(mass, 1f)));
            for (int ch = 0; ch < view.Channels; ch++)
            {
                float total = spatial.Field.SubstanceTotal(ch);
                Assert.AreEqual(total, field.SubstanceTotal(ch), 1e-3f * math.max(total, 1f));
            }
        }

        const int last = CellTickJob.ChunkCells - 1;
        foreach (var chunk in new[] { compact, spatial })
        {
            chunk.FillLand(1);
            chunk.QueueSeed(last, 3f);
            chunk.Schedule(in view, in p, founder, dt, 0f, 17u, default).Complete();
            Assert.AreEqual(1, chunk.CellCount);
            Assert.IsFalse(chunk.Field.IsUniform);
        }
        Assert.IsTrue(field.HasSpatialBuffers);
        for (int s = 0; s < view.Substances; s++) Assert.AreEqual(spatial.Content[s], compact.Content[s], 1e-5f);
        var actual = field.Current;
        full = spatial.Field.Current;
        for (int i = 0; i < full.Length; i++) Assert.AreEqual(full[i], actual[i], 1e-4f);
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
