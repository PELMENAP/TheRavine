using System.Linq;
using System.IO;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class PlanTerminationTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
    }

    [TearDown]
    public void TearDown()
    {
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    private static int Interrupted(ColonyStats s, PlanKind plan, InterruptCause cause)
        => s.PlansInterrupted[(int)plan * (int)InterruptCause.Count + (int)cause];

    [Test]
    public void RecordPlanCountsEveryStatusAndCause()
    {
        var s = new ColonyStats();
        const PlanKind plan = PlanKind.Graze;
        s.RecordPlan(plan, EntityCommandStatus.Completed, InterruptCause.Other, 10f, 10f, 3f);
        s.RecordPlan(plan, EntityCommandStatus.Failed, InterruptCause.Other, 10f, 2f, 0f);
        s.RecordPlan(plan, EntityCommandStatus.Interrupted, InterruptCause.Stress, 10f, 4f, 0f);
        s.RecordPlan(plan, EntityCommandStatus.Interrupted, InterruptCause.Reflex, 10f, 5f, 1f);
        s.RecordPlan(plan, EntityCommandStatus.Interrupted, InterruptCause.Urgent, 10f, 6f, 0f);
        s.RecordPlan(plan, EntityCommandStatus.Interrupted, InterruptCause.Membership, 10f, 7f, 0f);
        s.RecordPlan(plan, EntityCommandStatus.Interrupted, InterruptCause.Other, 10f, 8f, 0f);

        int p = (int)plan;
        Assert.AreEqual(7, s.PlansStarted[p]);
        Assert.AreEqual(1, s.PlansCompleted[p]);
        Assert.AreEqual(1, s.PlansFailed[p]);
        Assert.AreEqual(1, Interrupted(s, plan, InterruptCause.Stress));
        Assert.AreEqual(1, Interrupted(s, plan, InterruptCause.Reflex));
        Assert.AreEqual(1, Interrupted(s, plan, InterruptCause.Urgent));
        Assert.AreEqual(1, Interrupted(s, plan, InterruptCause.Membership));
        Assert.AreEqual(1, Interrupted(s, plan, InterruptCause.Other));
        Assert.AreEqual(70.0, s.PlanPlannedSeconds[p], 1e-6);
        Assert.AreEqual(42.0, s.PlanActualSeconds[p], 1e-6);
        Assert.AreEqual(4.0, s.PlanAchievedIdleSeconds[p], 1e-6);
        Assert.AreEqual(0, s.PlansStarted[(int)PlanKind.Hunt]);
    }

    [Test]
    public void CompletedAndFailedPlansDoNotCountAsInterrupts()
    {
        var s = new ColonyStats();
        s.RecordPlan(PlanKind.Rest, EntityCommandStatus.Completed, InterruptCause.Stress, 5f, 5f, 0f);
        s.RecordPlan(PlanKind.Rest, EntityCommandStatus.Failed, InterruptCause.Reflex, 5f, 1f, 0f);
        for (int c = 0; c < (int)InterruptCause.Count; c++)
            Assert.AreEqual(0, Interrupted(s, PlanKind.Rest, (InterruptCause)c));
    }

    [Test]
    public void UnknownPlanKindIsIgnored()
    {
        var s = new ColonyStats();
        s.RecordPlan(PlanKind.Count, EntityCommandStatus.Completed, InterruptCause.Other, 1f, 1f, 1f);
        for (int p = 0; p < PlanCatalog.Count; p++) Assert.AreEqual(0, s.PlansStarted[p]);
    }

    [Test]
    public void AchievedIdleIsZeroForAPlanThatNeverAchieved()
    {
        Assert.AreEqual(0f, PlanRunner.AchievedIdle(false, double.NaN, 9.0));
        Assert.AreEqual(0f, PlanRunner.AchievedIdle(false, 5.0, 9.0));
        Assert.AreEqual(0f, PlanRunner.AchievedIdle(true, double.NaN, 9.0));
        Assert.AreEqual(4f, PlanRunner.AchievedIdle(true, 5.0, 9.0), 1e-6f);
        Assert.AreEqual(0f, PlanRunner.AchievedIdle(true, 9.0, 9.0));
    }

    [Test]
    public void HeaderAndWorldRowHaveTheSameColumnCount()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            var colony = registry.Add(new float2(0f, 0f), null, 8);
            colony.Stats.RecordPlan(PlanKind.Graze, EntityCommandStatus.Interrupted, InterruptCause.Reflex, 10f, 4f, 0f);
            colony.Stats.RecordPlan(PlanKind.Graze, EntityCommandStatus.Completed, InterruptCause.Other, 10f, 10f, 2f);
            colony.Stats.RecordFoodEaten(7f);
            colony.Stats.RecordBirthKind(true);
            colony.Stats.RecordBirthKind(false);
            colony.Stats.RecordBirthKind(false);
            colony.Stats.RecordRestFailBlocked();
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries);
            Assert.GreaterOrEqual(lines.Length, 2, "заголовок и строка world");
            int columns = lines[0].TrimEnd('\r').Split(',').Length;
            for (int i = 1; i < lines.Length; i++)
                Assert.AreEqual(columns, lines[i].TrimEnd('\r').Split(',').Length, $"строка {i}");

            var header = lines[0].TrimEnd('\r').Split(',');
            int failed = System.Array.IndexOf(header, "plan_graze_failed");
            int interrupted = System.Array.IndexOf(header, "plan_graze_int_reflex");
            var row = lines[1].TrimEnd('\r').Split(',');
            int visitors = System.Array.IndexOf(header, "scenario_site_visitors");
            Assert.GreaterOrEqual(visitors, 0);
            Assert.AreEqual("coverage", header[visitors + 1]);
            Assert.AreEqual("", row[visitors]);
            Assert.AreEqual("7", row[System.Array.IndexOf(header, "food_eaten_energy")]);
            Assert.GreaterOrEqual(failed, 0);
            Assert.AreEqual("1", row[System.Array.IndexOf(header, "birth_sexual")]);
            Assert.AreEqual("2", row[System.Array.IndexOf(header, "birth_clonal")]);
            Assert.AreEqual("1", row[System.Array.IndexOf(header, "rest_fail_blocked")]);
            Assert.AreEqual("1", row[interrupted]);
            Assert.AreEqual("0", row[failed]);
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }

    [Test]
    public void PerfColumnsAreAppendedOnlyWhenRequested()
    {
        string off = SimulationLog.BuildHeader(false, false);
        string on = SimulationLog.BuildHeader(false, true);
        Assert.IsFalse(off.Contains("perf_"));
        Assert.IsTrue(on.StartsWith(off));
        var extra = on.Substring(off.Length).TrimStart(',').Split(',');
        Assert.AreEqual(PerfRecorders.Columns.Length + SchedulingCounters.Columns.Length, extra.Length);
        CollectionAssert.AreEqual(PerfRecorders.Columns, extra.Take(PerfRecorders.Columns.Length).ToArray());
        CollectionAssert.AreEqual(SchedulingCounters.Columns, extra.Skip(PerfRecorders.Columns.Length).ToArray());
        foreach (string marker in PerfRecorders.Markers)
            Assert.Contains("perf_" + PerfRecorders.Snake(marker) + "_ms", PerfRecorders.Columns, marker);
    }
}
