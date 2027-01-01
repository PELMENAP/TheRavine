using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl.Virology;

[Category("Core")]
public class ObedienceTests
{
    private const int LstmHidden = 32;
    private const int Children = 2000;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private void Set(string field, object value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    // The bias of an agent under a strong alarm in a hungry winter, and its own terms alone.
    private static float[] Bias(EntityBrainContext ctx, out float[] own)
    {
        ref readonly var r = ref SimulationRules.Frame;
        ref readonly var genes = ref ctx.CoordMLP.Params;
        var mods = EffectModifiers.Neutral;
        mods.HuntBias = 0.4f;
        var x = new PlanAdviceInput
        {
            Alarm = 0.8f, WinterApproach = 1f, Ghrelin = 0.7f, Scarcity = 0.5f, Quorum = true,
            Caste = (int)Caste.Worker, CasteAffinityMul = genes.CasteAffinityMul, NightRestMul = genes.NightRestMul,
        };
        ctx.ExpressObedience(in r);
        PlanBias.Own(ctx.CoordOwn, in mods, false, in genes, in r);
        PlanBias.Advice(ctx.CoordAdvice, in x, in r);
        PlanBias.Combine(ctx.CoordBias, ctx.CoordOwn, ctx.CoordAdvice, ctx.HintWeight(in r));
        own = (float[])ctx.CoordOwn.Clone();
        return (float[])ctx.CoordBias.Clone();
    }

    private static void WithContext(Action<EntityBrainContext> body)
    {
        ContextSlabs.Reserve(8);
        var brain = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        var ctx = brain.CreateContext();
        try { body(ctx); }
        finally
        {
            ctx.Dispose();
            brain.Dispose();
            ContextSlabs.DisposeAll();
        }
    }

    [Test]
    public void AnAgentWithoutObedienceHasOnlyItsOwnTerms() => WithContext(ctx =>
    {
        ctx.CoordMLP.Params.Obedience = 0f;
        var bias = Bias(ctx, out var own);
        for (int p = 0; p < PlanCatalog.Count; p++) Assert.AreEqual(own[p], bias[p], 1e-6f, $"{(PlanKind)p}");
        Assert.AreEqual(0f, ctx.HintWeight(in SimulationRules.Frame), "opinion masks cost nothing either");
    });

    [Test]
    public void ObedienceScalesTheAdviceAndNothingElse() => WithContext(ctx =>
    {
        ctx.CoordMLP.Params.Obedience = 1f;
        var neutral = Bias(ctx, out var own);
        ctx.CoordMLP.Params.Obedience = 2f;
        var docile = Bias(ctx, out var sameOwn);
        bool advised = false;
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            Assert.AreEqual(own[p], sameOwn[p], $"{(PlanKind)p}");
            Assert.AreEqual(2f * (neutral[p] - own[p]), docile[p] - own[p], 1e-4f, $"{(PlanKind)p}");
            advised |= math.abs(neutral[p] - own[p]) > 0.01f;
        }
        Assert.IsTrue(advised);
    });

    [Test]
    public void WithTheFlagOffTheGeneIsSilentButStillInherited()
    {
        Set("obedienceGeneEnabled", false);
        WithContext(ctx =>
        {
            ctx.CoordMLP.Params.Obedience = 0f;
            ctx.CoordMLP.Params.HandleBias = 1.1f;
            Bias(ctx, out var own);
            Assert.AreEqual(1f, ctx.HintWeight(in SimulationRules.Frame));
            Assert.AreEqual(0f, own[(int)PlanKind.Handle], 1e-6f);
        });
        Parents(out var a, out var b);
        GeneticParameters.Crossover(in a, in b, out var child);
        Assert.IsTrue(child.Obedience == 0f || child.Obedience == 2f);
    }

    [Test]
    public void HandleHasAnInbornTaste() => WithContext(ctx =>
    {
        ctx.CoordMLP.Params.HandleBias = -0.9f;
        Assert.AreEqual(-0.9f, ctx.CoordMLP.Params.PlanBias((int)PlanKind.Handle));
        Bias(ctx, out var own);
        Assert.AreEqual(-0.9f, own[(int)PlanKind.Handle], 1e-6f);
    });

    private static void Parents(out GeneticParameters a, out GeneticParameters b)
    {
        a = GeneticParameters.Neutral;
        b = GeneticParameters.Neutral;
        a.MutationChance = b.MutationChance = 0f;
        a.Obedience = 0f;
        b.Obedience = 2f;
    }

    [Test]
    public void AChildTakesObedienceFromOneParent()
    {
        Parents(out var a, out var b);
        var rng = new XorShift32(31u);
        int uniform = 0, linked = 0;
        for (int i = 0; i < Children; i++)
        {
            GeneticParameters.Crossover(in a, in b, out var child);
            Assert.IsTrue(child.Obedience == 0f || child.Obedience == 2f);
            if (child.Obedience == 2f) uniform++;
            GeneticParameters.LinkedCrossover(in a, in b, out child, ref rng);
            Assert.IsTrue(child.Obedience == 0f || child.Obedience == 2f);
            if (child.Obedience == 2f) linked++;
        }
        Assert.AreEqual(0.5, (double)uniform / Children, 0.06);
        Assert.AreEqual(0.5, (double)linked / Children, 0.06);
    }

    [Test]
    public void FoundersDrawTheWholeRangeAndMutationStaysInside()
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i < 400; i++)
        {
            float x = GeneticParameters.Default.Obedience;
            low  = math.min(low, x);
            high = math.max(high, x);
        }
        Assert.Less(low, 0.2f);
        Assert.Greater(high, 1.8f);
        Assert.AreEqual((0f, 2f, 0.1f), GeneticParameters.ParameterRanges[GeneticParameters.IdxObedience]);
        Assert.AreEqual((-1.2f, 1.2f, 0.15f), GeneticParameters.ParameterRanges[GeneticParameters.IdxHandleBias]);

        var p = GeneticParameters.Neutral;
        for (int i = 0; i < 400; i++)
        {
            p.MutationChance = 0.7f;
            GeneticParameters.Mutate(ref p);
            Assert.That(p.Obedience, Is.InRange(0f, 2f));
        }
    }

    [Test]
    public void LearningFromTheEliteDoesNotOverwriteObedience()
    {
        Parents(out var elite, out var own);
        own.HandleBias = 0.5f;
        elite.HandleBias = -0.5f;
        GeneticParameters.CopyLearningGenes(in elite, ref own);
        Assert.AreEqual(2f, own.Obedience);
        Assert.AreEqual(0.5f, own.HandleBias);
    }

    [Test]
    public void TheAccumulatorGivesMeanAndDeviation()
    {
        var corr = new CorrelationAccumulator();
        Assert.AreEqual(0d, corr.MeanX);
        Assert.AreEqual(0d, corr.DeviationX);
        foreach (float x in new[] { 0.5f, 1.5f, 0.5f, 1.5f }) corr.Add(x, 2f * x);
        Assert.AreEqual(1d, corr.MeanX, 1e-6);
        Assert.AreEqual(0.5d, corr.DeviationX, 1e-6);
    }

    [Test]
    public void TheLogCarriesTheObedienceColumnsAndLeavesThemEmptyWithoutCreatures()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            registry.Add(float2.zero, null, 8);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].TrimEnd('\r').Split(',');
            var row = lines[1].TrimEnd('\r').Split(',');
            Assert.AreEqual(header.Length, row.Length);
            int at = Array.IndexOf(header, "will_survived_share");
            Assert.AreEqual("obedience_mean", header[at + 1]);
            Assert.AreEqual("obedience_sd", header[at + 2]);
            Assert.AreEqual("obedience_fitness_corr", header[at + 3]);
            for (int k = 1; k <= 3; k++) Assert.AreEqual("", row[at + k]);
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }
}
