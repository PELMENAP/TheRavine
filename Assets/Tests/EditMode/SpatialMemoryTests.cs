using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.AI.Perception;
using Unity.Mathematics;

public class SpatialMemoryTests
{
    private SimulationRules _rules;
    private static readonly TerrainSample Flat = new TerrainSample(
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0);
    private static float2 At(int x, int z = 0) => new float2(x * 4 + 2, z * 4 + 2);
    private static SpatialMemory New() => new SpatialMemory(new GeneticParameters
        { PlanPatience = 1, HomeDrive = 1, DetectionRadiusMul = 1 });

    private static void Visit(SpatialMemory m, int x, int z = 0, float danger = 0f, float height = 0f)
        => m.Observe(At(x, z), Flat, danger, 0, false, default, height);

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);
        SimulationRules.CaptureFrame();
    }

    [SetUp]
    public void Begin()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
    }

    [TearDown]
    public void End()
    {
        SimulationClock.Reset();
        TestRules.Release(_rules);
    }

    [TestCase(0, 1f)]
    [TestCase(300, 0.707107f)]
    [TestCase(600, 0.5f)]
    [TestCase(1200, 0.25f)]
    [TestCase(1800, 0.125f)]
    [TestCase(2400, 0.0625f)]
    [TestCase(3000, 0.03125f)]
    public void ConfidenceUsesSimulationSeconds(int seconds, float expected)
    {
        var m = New();
        Visit(m, -1);
        SimulationClock.SetTime(seconds);
        Assert.AreEqual(expected, m.Known(At(-1)), 0.00001f);
        Assert.AreEqual(expected, m.Known(At(-1)), 0.00001f);
        Assert.AreEqual(0, m.Known(At(0)));
        Assert.AreEqual(0, New().Known(At(-1)));
    }

    [Test]
    public void ReinforcementNeedsReentryAndEventuallyFades()
    {
        var still = New();
        var moving = New();
        for (int i = 0; i < 10; i++)
        {
            SimulationClock.SetTime(i * 5);
            Visit(still, 0);
            Visit(moving, 1);
            Visit(moving, 0);
        }
        SimulationClock.SetTime(1845);
        Assert.AreEqual(0.125f, still.Familiarity, 0.0001f);
        Assert.Greater(moving.Familiarity, 0.45f);
        SimulationClock.SetTime(18045);
        Assert.Less(moving.Familiarity, 0.01f);
    }

    [Test]
    public void RememberedSupplyDoesNotAuthorizeCollection()
    {
        var h = PlanHint.RememberedSupply | PlanHint.HasNest;
        Assert.AreEqual(1 << (int)EntityAction.MoveTo, PlanCatalog.EntryMask(PlanKind.Harvest, h));
        Assert.AreEqual(1 << (int)EntityAction.MoveTo, PlanCatalog.EntryMask(PlanKind.Graze, PlanHint.RememberedFood));
    }

    [Test]
    public void EmptyVisitSuppressesOnlyObservedLocationUntilRediscovery()
    {
        var m = New();
        Visit(m, 1);
        m.Remember(At(1), SpatialMemory.Kind.Food);
        m.Remember(At(5), SpatialMemory.Kind.Food);
        SimulationClock.SetTime(1);
        m.Select(At(0), 0, 0, null);
        Assert.AreEqual(At(1), m.Food);
        m.Select(At(0), 6, 0, null);
        Assert.AreEqual(1, m.Misses);
        Assert.AreEqual(At(5), m.Food);
        Assert.Greater(m.Known(At(1)), 0.9f);
        m.Remember(At(1), SpatialMemory.Kind.Food);
        m.Select(At(0), 4, 0, null);
        Assert.AreEqual(At(1), m.Food);
        SimulationClock.SetTime(901);
        m.Select(At(0), 0, 0, null);
        Assert.IsFalse(m.HasFood);
        Assert.Greater(m.Known(At(1)), 0.3f);
    }

    [Test]
    public void TemporaryAndPhysicalBlockagesDecaySeparately()
    {
        var m = New();
        Visit(m, 0);
        m.Outcome(At(0), At(0), At(1), new MoveResult(0, 0, 0, false, true));
        m.Outcome(At(0), At(0), At(-1), new MoveResult(0, 0, 0, false, true, true));
        SimulationClock.SetTime(15);
        Assert.AreEqual(0.5f, m.Block(int2.zero, new int2(1, 0)), 0.0001f);
        Assert.IsTrue(m.Avoid(At(0), At(-1)));
        Visit(m, -1);
        Assert.IsFalse(m.Avoid(At(0), At(-1)));
    }

    [Test]
    public void SlicedSearchResumesAndReusesRemainingRoute()
    {
        Set("spatialExpansions", 1);
        Set("spatialSmoothing", false);
        var m = New();
        for (int i = 0; i <= 20; i++) Visit(m, i);
        float2 waypoint = default;
        for (int i = 0; i < 20; i++)
        {
            SimulationClock.SetTime(i);
            Assert.AreEqual(SpatialMemory.Result.Searching, m.Route(At(0), At(20), MoveIntent.ReturnNest, out waypoint));
        }
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(20), MoveIntent.ReturnNest, out waypoint));
        Assert.AreEqual(At(1), waypoint);
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(1), At(20), MoveIntent.ReturnNest, out waypoint));
        Assert.AreEqual(At(2), waypoint);
        Assert.AreEqual(1, m.Searches);
        Assert.AreEqual(21, m.Expansions);
    }

    [Test]
    public void OnlyExperiencedStraightEdgesCanBeSkipped()
    {
        var m = New();
        for (int i = 0; i <= 6; i++) Visit(m, i);
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(6), MoveIntent.ReturnNest, out var step));
        Assert.AreEqual(At(4), step);
        Assert.AreEqual(SpatialMemory.Result.Local, m.Route(At(4), At(6), MoveIntent.ReturnNest, out _));
        Assert.AreEqual(1, m.Searches);
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(6), At(0), MoveIntent.ReturnNest, out step));
        Assert.AreEqual(At(5), step);
    }

    [Test]
    public void UnknownGoalOnlyYieldsKnownPrefix()
    {
        var m = New();
        Visit(m, 0);
        Visit(m, 1);
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(10), MoveIntent.GoToPOI, out var step));
        Assert.AreEqual(At(1), step);
        Assert.AreEqual(1, m.PartialRoutes);
        Assert.AreEqual(0f, m.Known(At(10)));
        Assert.AreEqual(2, m.Count);
    }

    [Test]
    public void DisconnectedDiagonalDoesNotCertifyCorners()
    {
        var m = New();
        Visit(m, 0);
        Visit(m, 1, 1);
        Visit(m, 2, 1);
        Assert.AreEqual(SpatialMemory.Result.Local, m.Route(At(0), At(2, 1), MoveIntent.ReturnNest, out _));
        Assert.AreEqual(1, m.Expansions);
    }

    [Test]
    public void BlockedShortcutUsesDetourAndNeverSmoothsAcrossIt()
    {
        var m = New();
        Visit(m, 0);
        Visit(m, 1);
        Visit(m, 2);
        Visit(m, 2, 1);
        Visit(m, 1, 1);
        Visit(m, 0, 1);
        Visit(m, 0);
        m.Outcome(At(0), At(0), At(1), new MoveResult(0, 0, 0, false, true, true));
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(2), MoveIntent.ReturnNest, out var step));
        Assert.AreEqual(At(0, 1), step);
    }

    [Test]
    public void UnwitnessedSteepEdgeIsExcluded()
    {
        var m = New();
        Visit(m, 0);
        Visit(m, 2, height: 50);
        Visit(m, 1, height: 50);
        Assert.AreEqual(SpatialMemory.Result.Local, m.Route(At(0), At(2), MoveIntent.ReturnNest, out _));
        Assert.AreEqual(1, m.Expansions);
    }

    [Test]
    public void DirectDangerMakesThePreviouslyShortRouteLessAttractive()
    {
        Set("spatialDiagonal", false);
        var m = New();
        Visit(m, 0);
        Visit(m, 1);
        Visit(m, 2);
        Visit(m, 0);
        Visit(m, 0, 1);
        Visit(m, 1, 1);
        Visit(m, 2, 1);
        Visit(m, 2);
        m.NoteDanger(At(1), 1f);
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(2), MoveIntent.ReturnNest, out var step));
        Assert.AreEqual(At(0, 1), step);
        SimulationClock.SetTime(600);
        m.Invalidate();
        m.Route(At(0), At(2), MoveIntent.ReturnNest, out step);
        Assert.AreEqual(At(1), step);
    }

    [Test]
    public void ExplorationRetainsAnIntentionAndRecognizesShortLoops()
    {
        var m = New();
        Visit(m, 0);
        float2 heading = m.Explore(At(0), new float2(1, 0));
        Assert.AreEqual(heading, m.Explore(At(0), -heading));
        Visit(m, 1);
        Visit(m, 0);
        Visit(m, 1);
        Assert.IsTrue(m.Looping);
        Visit(m, 2);
        Assert.IsFalse(m.Looping);
    }

    [Test]
    public void MemoryPressureDoesNotLeaveDanglingLinks()
    {
        Set("spatialCapacity", 3);
        var m = New();
        for (int i = 0; i < 10; i++)
        {
            SimulationClock.SetTime(10 * i);
            Visit(m, i);
        }
        Assert.AreEqual(3, m.Count);
        Assert.AreEqual(7, m.Evictions);
        Assert.AreEqual(0, m.Known(At(0)));
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(9), At(7), MoveIntent.ReturnNest, out var step));
        Assert.AreEqual(At(8), step);
    }

    [Test]
    public void ObservationAndRepeatedRouteSearchReuseStorage()
    {
        var m = New();
        for (int i = 0; i < 10; i++) Visit(m, i);
        AllocationAssert.Zero(() =>
        {
            Visit(m, 9);
            m.Invalidate();
            m.Route(At(9), At(0), MoveIntent.GoToPOI, out _);
            m.Select(At(9), 0, 0, null);
        }, 100, "Personal navigation");
    }

    [Test]
    public void SaveAgesSurviveClockRebaseAndDoNotAlias()
    {
        var m = New();
        Visit(m, 0);
        m.Remember(At(2), SpatialMemory.Kind.Stone);
        SimulationClock.SetTime(600);
        var saved = new PopulationSnapshot.Agent();
        m.Capture(ref saved);
        SimulationClock.Reset();
        var other = New();
        other.Restore(saved);
        Assert.AreEqual(0.5f, other.Known(At(0)), 0.0001f);
        other.Select(At(0), 0, 0, null);
        Assert.IsTrue(other.HasSupply);
        Assert.AreEqual(At(2), other.Supply);
        Visit(other, 1);
        Assert.AreEqual(1, m.Count);
    }
}
