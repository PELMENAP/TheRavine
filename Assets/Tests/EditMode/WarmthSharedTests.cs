using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

public class WarmthSharedTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SetRule("warmthDrawFraction", 0.2f);
        SetRule("basalEmitFraction", 0.3f);
        SimulationClock.Reset();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private void SetRule(string field, object value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private static StatsComponent NewStats(out MortalityComponent mortality)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        stats.En = 50f;
        mortality = new MortalityComponent(stats);
        return stats;
    }

    private static WarmthField NewField(float2 at, float heat)
    {
        var field = new WarmthField(4f, 64);
        field.Add(field.Index(at), heat);
        return field;
    }

    [Test]
    public void WarmthStepMatchesTheInlineReferenceForAgentAndPlayerCalls()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float2 at = new float2(13.5f, -7.25f);

        var referenceStats = NewStats(out var referenceMortality);
        var reference = NewField(at, 3f);
        int cell = reference.Index(at);
        CreatureCore.Metabolize(referenceStats, referenceMortality, 0.5f, 0.4f, 1f, 1.2f, in r, reference.Read(cell),
            out float refCredit, out float refBasal, out float refMove, out float refStarved, out float refClamp, out float refDrawn, out float refEmitted);
        reference.Add(cell, refEmitted - refDrawn);

        var agentStats = NewStats(out var agentMortality);
        var agentField = NewField(at, 3f);
        CreatureCore.StepWarmth(agentField, at, agentStats, agentMortality, 0.5f, 0.4f, 1f, 1.2f, in r,
            out float agentCredit, out float agentBasal, out float agentMove, out float agentStarved, out float agentClamp, out float agentDrawn, out float agentEmitted);

        var playerStats = NewStats(out var playerMortality);
        var playerField = NewField(at, 3f);
        CreatureCore.StepWarmth(playerField, at, playerStats, playerMortality, 0.5f, 0.4f, 1f, 1.2f, in r,
            out float playerCredit, out float playerBasal, out float playerMove, out float playerStarved, out float playerClamp, out float playerDrawn, out float playerEmitted);

        Assert.Greater(refDrawn, 0f);
        Assert.Greater(refEmitted, 0f);
        Assert.AreEqual(refDrawn, agentDrawn, 1e-6f);
        Assert.AreEqual(refEmitted, agentEmitted, 1e-6f);
        Assert.AreEqual(agentDrawn, playerDrawn);
        Assert.AreEqual(agentEmitted, playerEmitted);
        Assert.AreEqual(refBasal, agentBasal, 1e-6f);
        Assert.AreEqual(refMove, agentMove, 1e-6f);
        Assert.AreEqual(refCredit, agentCredit, 1e-6f);
        Assert.AreEqual(refStarved, agentStarved, 1e-6f);
        Assert.AreEqual(refClamp, agentClamp, 1e-6f);
        Assert.AreEqual(agentBasal, playerBasal);
        Assert.AreEqual(agentMove, playerMove);
        Assert.AreEqual(agentCredit, playerCredit);
        Assert.AreEqual(agentStarved, playerStarved);
        Assert.AreEqual(agentClamp, playerClamp);
        Assert.AreEqual(referenceStats.En, agentStats.En, 1e-5f);
        Assert.AreEqual(agentStats.En, playerStats.En);
        Assert.AreEqual(reference.Read(cell), agentField.Read(agentField.Index(at)), 1e-5f);
        Assert.AreEqual(agentField.Total, playerField.Total);
        Assert.AreEqual(3f + agentEmitted - agentDrawn, agentField.Total, 1e-5f);
    }

    [Test]
    public void WarmthStepWithoutAFieldDrawsNothingAndWritesNothing()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var stats = NewStats(out var mortality);
        CreatureCore.StepWarmth(null, float2.zero, stats, mortality, 0.5f, 0f, 1f, 1f, in r,
            out _, out _, out _, out _, out _, out float drawn, out float emitted);
        Assert.AreEqual(0f, drawn);
        Assert.Greater(emitted, 0f);
    }

    [Test]
    public void WarmthStepAllocatesNothing()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float2 at = new float2(2f, 2f);
        var stats = NewStats(out var mortality);
        var field = NewField(at, 100f);
        AllocationAssert.Zero(() =>
        {
            stats.En = 50f;
            CreatureCore.StepWarmth(field, at, stats, mortality, 0.1f, 0.05f, 1f, 1f, in SimulationRules.Frame,
                out _, out _, out _, out _, out _, out _, out _);
        }, 128, "CreatureCore.StepWarmth");
    }

    [Test]
    public void AtNestUsesTheNestRadiusAndTheExitHysteresis()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var nest = new NestState(new float2(100f, 100f));
        try
        {
            float radius = nest.Radius;
            float exit = radius * math.max(r.NestExitRadiusMul, 1f);
            float2 inside = nest.Position + new float2(radius * 0.5f, 0f);
            float2 between = nest.Position + new float2((radius + exit) * 0.5f, 0f);
            float2 outside = nest.Position + new float2(exit + 1f, 0f);

            Assert.IsTrue(CreatureCore.AtNest(nest, inside, false, in r));
            Assert.AreEqual(exit > radius, CreatureCore.AtNest(nest, between, true, in r));
            Assert.IsFalse(CreatureCore.AtNest(nest, between, false, in r));
            Assert.IsFalse(CreatureCore.AtNest(nest, outside, true, in r));
            Assert.IsFalse(CreatureCore.AtNest(null, inside, true, in r));
        }
        finally { nest.Dispose(); }
    }

    [Test]
    public void BodyAtItsColonyNestIsSheltered()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(new float2(0f, 0f), null, 8);
            var wild = registry.Add(new float2(5000f, 0f), null, 8, true);
            ref readonly var r = ref SimulationRules.Frame;
            var stats = NewStats(out var mortality);
            var body = new PlayerBody();
            var genes = GeneticParameters.Default;
            body.Configure(in genes, 0f, 0u, stats, mortality, null, SimulationRules.Active);

            Assert.IsFalse(body.StepAtNest(colony.Nest.Position, in r), "no colony");
            body.SetColony(colony);
            Assert.IsTrue(body.StepAtNest(colony.Nest.Position, in r));
            Assert.IsTrue(body.AtNest);
            Assert.IsFalse(body.StepAtNest(colony.Nest.Position + new float2(colony.Nest.Radius * 10f, 0f), in r));
            body.SetColony(wild);
            Assert.IsFalse(body.StepAtNest(wild.Nest.Position, in r), "a wild colony is no shelter");
        }
        finally { registry.Dispose(); }
    }
}
