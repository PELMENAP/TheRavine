using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

[Category("Core")]
public class CourtResultTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    [Test]
    public void EveryRefusalMapsToItsCodeInTheDocumentedOrder()
    {
        Assert.AreEqual(CourtResult.NotAvailable, CourtGate.Evaluate(false, false, false, true, true, true));
        Assert.AreEqual(CourtResult.Dead, CourtGate.Evaluate(true, true, false, true, true, true));
        Assert.AreEqual(CourtResult.AlreadyCourting, CourtGate.Evaluate(true, false, true, true, true, true));
        Assert.AreEqual(CourtResult.NoColony, CourtGate.Evaluate(true, false, false, false, true, true));
        Assert.AreEqual(CourtResult.NoFreeSlot, CourtGate.Evaluate(true, false, false, true, false, true));
        Assert.AreEqual(CourtResult.CannotReproduce, CourtGate.Evaluate(true, false, false, true, true, false));
        Assert.AreEqual(CourtResult.Queued, CourtGate.Evaluate(true, false, false, true, true, true));
    }

    [Test]
    public void AnEarlierRefusalWinsOverALaterOne()
    {
        Assert.AreEqual(CourtResult.NotAvailable, CourtGate.Evaluate(false, true, true, false, false, false));
        Assert.AreEqual(CourtResult.Dead, CourtGate.Evaluate(true, true, true, false, false, false));
        Assert.AreEqual(CourtResult.AlreadyCourting, CourtGate.Evaluate(true, false, true, false, false, false));
        Assert.AreEqual(CourtResult.NoColony, CourtGate.Evaluate(true, false, false, false, false, false));
        Assert.AreEqual(CourtResult.NoFreeSlot, CourtGate.Evaluate(true, false, false, true, false, false));
    }

    [Test]
    public void OnlyAQueuedCourtIsAcceptedAndTheCodesAreStable()
    {
        int queued = 0;
        for (int mask = 0; mask < 64; mask++)
        {
            var result = CourtGate.Evaluate((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0, (mask & 16) != 0, (mask & 32) != 0);
            if (result == CourtResult.Queued) queued++;
        }
        Assert.AreEqual(1, queued);
        Assert.AreEqual(0, (byte)CourtResult.Queued);
        Assert.AreEqual(1, (byte)CourtResult.NotAvailable);
        Assert.AreEqual(2, (byte)CourtResult.Dead);
        Assert.AreEqual(3, (byte)CourtResult.AlreadyCourting);
        Assert.AreEqual(4, (byte)CourtResult.NoColony);
        Assert.AreEqual(5, (byte)CourtResult.NoFreeSlot);
        Assert.AreEqual(6, (byte)CourtResult.CannotReproduce);
        Assert.IsTrue(CourtGate.IsResult((byte)CourtResult.CannotReproduce));
        Assert.IsFalse(CourtGate.IsResult((byte)CourtResult.Count));
        Assert.IsFalse(CourtGate.IsResult(CourtGate.NoReply));
    }

    [Test]
    public void BirthOutcomeCodesRoundTripEveryFailure()
    {
        Assert.IsFalse(BirthOutcome.TryFailure(BirthOutcome.Born, out _));
        Assert.IsFalse(BirthOutcome.TryFailure(BirthOutcome.NotAttempted, out _));
        Assert.IsFalse(BirthOutcome.TryFailure(BirthOutcome.None, out _));
        for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++)
        {
            var failure = (ColonyStats.BirthFailure)i;
            byte code = BirthOutcome.Failed(failure);
            Assert.AreNotEqual(BirthOutcome.Born, code);
            Assert.IsTrue(BirthOutcome.TryFailure(code, out var back));
            Assert.AreEqual(failure, back);
        }
    }

    private static PlayerBody NewBody(float energy, ColonyState colony)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        stats.En = energy;
        stats.Hp = 100f;
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        body.SetColony(colony);
        return body;
    }

    private static ColonyPopulation NewPopulation(ColonyRegistry registry, int capacity)
        => new(null, null, default, 4, capacity, 1f, new List<EntityModel>(), registry, null, null, null,
            null, null, null, null, null, null, null, null, null, false);

    [Test]
    public void AQueuedCourtReportsTheCapacityFailureTheBirthRuleProduced()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var body = NewBody(100f, colony);
            var population = NewPopulation(registry, 0);
            byte reported = BirthOutcome.None;
            int calls = 0;
            body.BindBirthReport(code => { reported = code; calls++; });

            population.QueueChildOf(body);
            population.ProcessPendingBodies();

            Assert.AreEqual(1, calls);
            Assert.AreEqual(BirthOutcome.Failed(ColonyStats.BirthFailure.Capacity), reported);
            Assert.AreEqual(1, colony.Stats.BirthFailures[(int)ColonyStats.BirthFailure.Capacity]);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void AQueuedCourtReportsTheParentReserveFailureTheBirthRuleProduced()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var body = NewBody(0f, colony);
            var population = NewPopulation(registry, 8);
            byte reported = BirthOutcome.None;
            body.BindBirthReport(code => reported = code);

            population.QueueChildOf(body);
            population.ProcessPendingBodies();

            Assert.IsTrue(BirthOutcome.TryFailure(reported, out var failure));
            Assert.AreEqual(ColonyStats.BirthFailure.ParentReserve, failure);
            Assert.AreEqual(1, colony.Stats.BirthFailures[(int)ColonyStats.BirthFailure.ParentReserve]);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void AParentWithoutAColonyReportsThatNoBirthWasAttemptedAndCountsNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var body = NewBody(100f, null);
            var population = NewPopulation(registry, 8);
            byte reported = BirthOutcome.None;
            body.BindBirthReport(code => reported = code);

            population.QueueChildOf(body);
            population.ProcessPendingBodies();

            Assert.AreEqual(BirthOutcome.NotAttempted, reported);
            for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++) Assert.AreEqual(0, colony.Stats.BirthFailures[i]);
        }
        finally { registry.Dispose(); }
    }
}
