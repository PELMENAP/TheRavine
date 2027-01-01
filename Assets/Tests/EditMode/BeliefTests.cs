using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class BeliefTests
{
    private const byte Const = KnowledgeMath.OpConst, Var = KnowledgeMath.OpVar, Add = KnowledgeMath.OpAdd, Mul = KnowledgeMath.OpMul;
    private const int Energy = 4, HeldWeight = 6;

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

    private static float[] State(float atNest, float energy)
    {
        var x = new float[KnowledgeSystem.Features];
        x[KnowledgeSystem.AtNestFeature] = atNest;
        x[Energy] = energy;
        return x;
    }

    // energy + 0.5 * at nest
    private static readonly byte[]  Known     = { Var, Var, Const, Mul, Add };
    private static readonly float[] KnownArgs = { Energy, KnowledgeSystem.AtNestFeature, 0.5f, 0f, 0f };

    [Test]
    public void AKnownFormulaFillsTheThreeSlots()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var system = new KnowledgeSystem(1);
        system.Observe(0, 1f, State(1f, 0.3f), 30f, 100f, in r);
        Assert.AreEqual(float3.zero, system.Belief(0), "no formula");

        Assert.IsTrue(system.TryRestore(0, Known, KnownArgs, 0));
        var belief = system.Belief(0);
        Assert.AreEqual(math.tanh(0.8f), belief.x, 1e-5f);
        Assert.AreEqual(math.tanh(0.5f), belief.y, 1e-5f);
        Assert.AreEqual(1f, belief.z);

        system.Observe(0, 1f + 0.5f * r.KnowledgeObserveInterval, State(0f, 0.9f), 90f, 100f, in r);
        Assert.AreEqual(belief, system.Belief(0), "not due yet");
        system.Observe(0, 1f + r.KnowledgeObserveInterval, State(0f, 0.9f), 90f, 100f, in r);
        Assert.AreEqual(math.tanh(0.9f), system.Belief(0).x, 1e-5f);
        Assert.AreEqual(math.tanh(0.5f), system.Belief(0).y, 1e-5f);

        var frame = new VectorizerFrame { Belief = belief };
        var v = new InputVectorizer(100f, 100f).Vectorize(in frame, new double[InputVectorizer.ActionCount], TerrainSample.Invalid);
        for (int i = 0; i < InputVectorizer.BeliefSlots; i++) Assert.AreEqual(belief[i], v[InputVectorizer.BeliefOffset + i]);
    }

    [Test]
    public void AFormulaWithoutAFiniteValueSaysNothingButIsThere()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var system = new KnowledgeSystem(1);
        Assert.IsTrue(system.TryRestore(0, new[] { Const, Const, Mul }, new[] { 1e30f, 1e30f, 0f }, 0));
        Assert.AreEqual(new float3(0f, 0f, 1f), system.Belief(0), "no observation yet");
        system.Observe(0, 1f, State(1f, 0.5f), 50f, 100f, in r);
        Assert.AreEqual(new float3(0f, 0f, 1f), system.Belief(0));
        system.Reset(0);
        Assert.AreEqual(float3.zero, system.Belief(0));
    }

    [Test]
    public void AnAcceptedFormulaReachesTheBeliefAtOnce()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var system = new KnowledgeSystem(2);
        Fill(system, 1, x => x[Energy] + 0.5f * x[KnowledgeSystem.AtNestFeature], 5);
        system.Observe(1, 1f, State(1f, 0.3f), 30f, 100f, in r);
        Assert.IsTrue(system.TryRestore(0, Known, KnownArgs, 0));
        TeachExactly(system, false);
        system.Search(1, 10f, in r);
        Assert.AreEqual(Known.Length, system.BestNodes(1));
        Assert.AreEqual(math.tanh(0.8f), system.Belief(1).x, 1e-5f);
    }

    [Test]
    public void ARuleAboutTheHeldWeightIsFound()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var system = new KnowledgeSystem(1);
        var rng = new System.Random(3);
        var x = new float[KnowledgeSystem.Features];
        float now = 0f;
        for (int t = 0; t < 400; t++)
        {
            for (int k = 0; k < x.Length; k++) x[k] = (float)rng.NextDouble();
            system.Push(0, x, 1f - 2f * x[HeldWeight]);
            for (int s = 0; s < 20; s++) system.Search(0, now += r.KnowledgeSearchInterval, in r);
        }

        for (int k = 0; k < x.Length; k++) x[k] = 0.5f;
        x[HeldWeight] = 0f;
        float light = system.Predict(0, x);
        x[HeldWeight] = 1f;
        Assert.Less(system.Predict(0, x), light - 0.5f);
    }

    private static void Fill(KnowledgeSystem system, int row, Func<float[], float> target, int seed)
    {
        var rng = new System.Random(seed);
        var x = new float[KnowledgeSystem.Features];
        for (int t = 0; t < KnowledgeSystem.Observations; t++)
        {
            for (int k = 0; k < x.Length; k++) x[k] = (float)rng.NextDouble();
            system.Push(row, x, target(x));
        }
    }

    private void TeachExactly(KnowledgeSystem system, bool paid)
    {
        Set("knowledgeCopyError", 0f);
        Assert.IsTrue(system.Teach(0, 1, in SimulationRules.Frame, paid));
    }

    // The learner's data are 0 and its own formula says 0. The teacher says 0.02: worse by about 1.4 units of the score on the fitted samples.
    private KnowledgeSystem Lesson(bool paid, float taught = 0.02f)
    {
        var system = new KnowledgeSystem(2);
        Fill(system, 1, _ => 0f, 7);
        Assert.IsTrue(system.TryRestore(1, new[] { Const }, new[] { 0f }, 0));
        Assert.IsTrue(system.TryRestore(0, new[] { Const }, new[] { taught }, 2));
        TeachExactly(system, paid);
        return system;
    }

    [TestCase(2f, false, true)]
    [TestCase(0f, false, false)]
    [TestCase(2f, true, false)]
    public void ASlightlyWorseLessonIsAcceptedOnTrustOnly(float obedience, bool paid, bool accepted)
    {
        var system = Lesson(paid);
        float reward = system.Search(1, 10f, in SimulationRules.Frame, obedience);
        Assert.AreEqual(0f, reward);
        Assert.AreEqual(accepted ? 0.02f : 0f, system.Predict(1, State(0f, 0f)));
        Assert.AreEqual(accepted ? 3 : 0, system.Depth(1), "one hand-over more than the teacher");
        Assert.AreEqual(paid, system.TryTakeVerdict(1, out bool verdict));
        Assert.IsFalse(verdict);
    }

    // Paid teaching stands for any formula judged without trust.
    private static float Judge(KnowledgeSystem system, float constant, float now)
    {
        Assert.IsTrue(system.TryRestore(0, new[] { Const }, new[] { constant }, 0));
        Assert.IsTrue(system.Teach(0, 1, in SimulationRules.Frame, true));
        float reward = system.Search(1, now, in SimulationRules.Frame, 2f);
        Assert.IsTrue(system.TryTakeVerdict(1, out bool accepted) && accepted, $"{constant} accepted");
        return reward;
    }

    // The samples say 0; the creature holds one constant, then trusts a slightly worse one.
    private KnowledgeSystem Trusting(float from, float worse)
    {
        Set("knowledgeCopyError", 0f);
        Set("knowledgeMinGain", 0f);
        var system = new KnowledgeSystem(2);
        Fill(system, 1, _ => 0f, 7);
        Assert.IsTrue(system.TryRestore(1, new[] { Const }, new[] { from }, 0));
        Assert.IsTrue(system.TryRestore(0, new[] { Const }, new[] { worse }, 0));
        Assert.IsTrue(system.Teach(0, 1, in SimulationRules.Frame));
        Assert.AreEqual(0f, system.Search(1, 10f, in SimulationRules.Frame, 2f), "trust is not paid");
        Assert.AreEqual(worse, system.Predict(1, State(0f, 0f)));
        return system;
    }

    [Test]
    public void FindingAgainWhatTrustGaveUpIsNotPaid()
    {
        var system = Trusting(0.02f, 0.03f);
        Shift(system, 0.02f);
        Assert.AreEqual(0f, Judge(system, 0.025f, 20f), "half of the way back");
        Assert.AreEqual(0f, Judge(system, 0.02f, 30f), "all of the way back");
    }

    [Test]
    public void ANewFindAfterTrustIsPaidOnThePresentSamples()
    {
        var trusting = Trusting(0.02f, 0.03f);
        Shift(trusting, 1f);
        Assert.Greater(Judge(trusting, 0.99f, 20f), 0f, "the old formula is wrong now, so this is a find");
    }

    // Every sample says value but the oldest one, so the plain mean is off and a better formula can be paid.
    private static void Shift(KnowledgeSystem system, float value)
    {
        var x = new float[KnowledgeSystem.Features];
        for (int t = 0; t < KnowledgeSystem.Observations; t++) system.Push(1, x, t == 0 ? value - 0.6f : value);
    }

    [Test]
    public void AGrosslyWorseLessonIsRefusedAtAnyObedience()
    {
        foreach (float obedience in new[] { 0f, 1f, 2f })
        {
            var system = Lesson(false, 5f);
            system.Search(1, 10f, in SimulationRules.Frame, obedience);
            Assert.AreEqual(0f, system.Predict(1, State(0f, 0f)), $"obedience {obedience}");
        }
    }

    [Test]
    public void WithoutTheFlagOrTheSlackTheLessonIsJudgedAsBefore()
    {
        foreach (string field in new[] { "beliefsEnabled", "knowledgeTaughtSlack" })
        {
            Set("beliefsEnabled", true);
            Set("knowledgeTaughtSlack", 2f);
            if (field == "beliefsEnabled") Set(field, false);
            else Set(field, 0f);
            var system = Lesson(false);
            system.Search(1, 10f, in SimulationRules.Frame, 2f);
            Assert.AreEqual(0f, system.Predict(1, State(0f, 0f)), field);
        }
    }

    [Test]
    public void HearingOnesOwnBeliefDoesNotMakeItTaught()
    {
        var system = new KnowledgeSystem(2);
        Fill(system, 1, _ => 0f, 7);
        foreach (int row in new[] { 0, 1 }) Assert.IsTrue(system.TryRestore(row, new[] { Const }, new[] { 0f }, row == 0 ? 4 : 0));
        TeachExactly(system, false);
        system.Search(1, 10f, in SimulationRules.Frame, 2f);
        Assert.AreEqual(0, system.Depth(1));
        Assert.IsFalse(system.HasTaught(1));
    }

    [Test]
    [Category("Performance")]
    public void ObserveAndSearchWithABeliefAllocateNothing()
    {
        var system = new KnowledgeSystem(2);
        var rules = SimulationRules.Frame;
        Fill(system, 1, x => x[Energy], 5);
        Assert.IsTrue(system.TryRestore(0, Known, KnownArgs, 1));
        var state = State(1f, 0.4f);
        float now = 0f;
        float3 sink = float3.zero;
        AllocationAssert.Zero(() =>
        {
            now += rules.KnowledgeObserveInterval;
            system.Observe(1, now, state, 40f, 100f, in rules);
            system.Teach(0, 1, in rules);
            system.Search(1, now, in rules, 2f);
            sink += BeliefInput.ForColony(null, system.Belief(1));
        }, 300, "KnowledgeSystem with beliefs");
    }

    [Test]
    public void TheCensusCountsWhoBelievesWhat()
    {
        var system = new KnowledgeSystem(5);
        // Two formulas of one structure, one of them taught and wrong; one of another structure; one creature without any.
        Fill(system, 0, x => x[Energy], 1);
        Fill(system, 1, x => x[Energy], 2);
        Assert.IsTrue(system.TryRestore(0, new[] { Var, Const, Add }, new[] { Energy, 0f, 0f }, 0));
        Assert.IsTrue(system.TryRestore(1, new[] { Var, Const, Add }, new[] { Energy, 9f, 0f }, 3));
        Assert.IsTrue(system.TryRestore(2, new[] { Var }, new float[] { HeldWeight }, 1));
        Assert.IsTrue(system.TryRestore(4, new[] { Var }, new float[] { HeldWeight }, 0));

        var census = new BeliefCensus();
        for (int row = 0; row < 4; row++) census.Add(0, row, system);
        census.Add(1, 4, system);

        var colony = census.Of(0);
        Assert.AreEqual(4, colony.Members);
        Assert.AreEqual(3, colony.Held);
        Assert.AreEqual(2, colony.Distinct);
        Assert.AreEqual(2, colony.Taught);
        Assert.AreEqual(4, colony.DepthSum);
        Assert.AreEqual(2, colony.Judged, "a belief without observations is not judged");
        Assert.AreEqual(1, colony.Wrong);
        Assert.AreEqual(1, census.Of(1).Distinct);
        Assert.AreEqual(5, census.World.Members);
        Assert.AreEqual(2, census.World.Distinct);
    }

    [Test]
    public void TheLogCarriesTheBeliefColumnsAndLeavesSharesEmptyWithoutCreatures()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            registry.Add(float2.zero, null, 8);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null, entities: new List<EntityModel>(), knowledge: new KnowledgeSystem(1));
            log.Dispose();

            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].TrimEnd('\r').Split(',');
            var row = lines[1].TrimEnd('\r').Split(',');
            Assert.AreEqual(header.Length, row.Length);
            int at = Array.IndexOf(header, "obedience_fitness_corr");
            var names  = new[] { "belief_share", "belief_distinct", "belief_taught_share", "belief_depth_mean", "belief_wrong_share" };
            var values = new[] { "", "0", "", "", "" };
            for (int k = 0; k < names.Length; k++)
            {
                Assert.AreEqual(names[k], header[at + 1 + k]);
                Assert.AreEqual(values[k], row[at + 1 + k], names[k]);
            }
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }
}
