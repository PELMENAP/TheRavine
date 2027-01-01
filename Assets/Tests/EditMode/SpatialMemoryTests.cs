using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.AI.Perception;
using Unity.Mathematics;

[Category("Core")]
public class SpatialMemoryTests
{
    private SimulationRules _rules;
    private static readonly TerrainSample Flat = new TerrainSample(
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0);
    private static float2 At(int x, int z = 0) => new float2(x * 4 + 2, z * 4 + 2);
    private readonly System.Collections.Generic.List<SpatialMemory> _live = new();

    private SpatialMemory New(SpatialMemory.Navigation budget = null)
    {
        var memory = new SpatialMemory(new GeneticParameters
            { PlanPatience = 1, HomeDrive = 1, DetectionRadiusMul = 1 }, budget);
        _live.Add(memory);
        return memory;
    }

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
        foreach (var m in _live) m.Dispose();
        _live.Clear();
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
            Visit(moving, 1, 1);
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
        Assert.AreEqual(SpatialMemory.Result.Unreachable, m.Route(At(0), At(2, 1), MoveIntent.ReturnNest, out _));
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
        Assert.AreEqual(SpatialMemory.Result.Unreachable, m.Route(At(0), At(2), MoveIntent.ReturnNest, out _));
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
    [Category("Performance")]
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

    [Test]
    public void SharedBudgetResumesAllRequestsAndReleasesSlots()
    {
        Set("spatialWorkspaces", 2);
        Set("spatialWindowBudget", 3);
        Set("spatialExpansions", 2);
        using var nav = new SpatialMemory.Navigation();
        var agents = new SpatialMemory[24];
        for (int a = 0; a < agents.Length; a++)
        {
            var m = agents[a] = New(nav);
            Assert.AreEqual(0, m.Reserved);
            Assert.IsFalse(m.HasWorkspace);
            for (int i = 0; i < 12; i++) Visit(m, i, a);
            Assert.AreEqual(SpatialMemory.Result.Searching, m.Route(At(0, a), At(11, a), MoveIntent.ReturnNest, out _, a % 2 == 0));
        }
        Assert.AreEqual(24, nav.Pending);
        nav.BeginWindow();
        Assert.AreEqual(3, nav.Used);
        Assert.IsTrue(agents[0].HasWorkspace);
        agents[0].Dispose();
        Assert.IsFalse(agents[0].HasWorkspace);
        for (int w = 0; w < 300 && nav.Pending + nav.Active > 0; w++)
        {
            nav.BeginWindow();
            Assert.LessOrEqual(nav.Used, 3);
            Assert.LessOrEqual(nav.Active, 2);
        }
        for (int a = 1; a < agents.Length; a++)
        {
            var m = agents[a];
            Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0, a), At(11, a), MoveIntent.ReturnNest, out var step));
            Assert.AreEqual(At(4, a), step);
            Assert.AreEqual(1, m.Searches);
            Assert.AreEqual(0, m.FailedMoves);
            Assert.IsFalse(m.HasWorkspace);
        }
        Assert.AreEqual(12, nav.Retired.Discoveries);
        Assert.AreEqual(0, nav.BudgetViolations);
    }

    [Test]
    [Category("Performance")]
    public void HotPoolReuseAndCancellationDoNotAllocate()
    {
        Set("spatialExpansions", 1);
        using var nav = new SpatialMemory.Navigation();
        var m = New(nav);
        for (int i = 0; i < 8; i++) Visit(m, i);
        AllocationAssert.Zero(() =>
        {
            nav.BeginWindow();
            m.Invalidate();
            m.Route(At(0), At(7), MoveIntent.ReturnNest, out _);
            while (m.Searching) nav.BeginWindow();
            m.Route(At(1), At(7), MoveIntent.ReturnNest, out _);
            Visit(m, 7);
            m.Known(At(4));
        }, 20, "shared route slices");
        m.Invalidate();
        m.Route(At(0), At(7), MoveIntent.ReturnNest, out _);
        Assert.IsTrue(m.Searching);
        Set("spatialMemoryEnabled", false);
        nav.BeginWindow();
        Assert.IsFalse(m.HasWorkspace || m.Searching);
        Assert.AreEqual(0, nav.Active + nav.Pending);
    }

    [Test]
    public void IndependentExitAgesSurviveRebaseAndOscillation()
    {
        var m = New();
        Visit(m, 0);
        Visit(m, 0, 1);
        Visit(m, 0);
        Visit(m, 1);
        SimulationClock.SetTime(600);
        for (int i = 0; i < 8; i++) { Visit(m, 0); Visit(m, 1); }
        Assert.AreEqual(0.5f, m.Experience(At(0), At(1)), 0.0001f);
        Visit(m, 1, -1);
        Visit(m, 0);
        Visit(m, 1);
        Assert.AreEqual(0.5f, m.Experience(At(0), At(0, 1)), 0.0001f);
        Assert.AreEqual(1f, m.Experience(At(0), At(1)));
        var saved = new PopulationSnapshot.Agent();
        m.Capture(ref saved);
        SimulationClock.Reset();
        var restored = New();
        restored.Restore(saved);
        Assert.AreEqual(0.5f, restored.Experience(At(0), At(0, 1)), 0.0001f);
        Assert.AreEqual(1f, restored.Experience(At(0), At(1)));
        saved.Connections = null;
        saved.Regions[0].Links = 255;
        restored.Restore(saved);
        Assert.AreEqual(0, restored.Connections);
        Assert.AreEqual(0, restored.Experience(At(0), At(1)));
    }

    [Test]
    public void FrontierComesFromKnownBoundaryAndSurvivesOnlyWhileUseful()
    {
        var m = New();
        for (int x = -3; x <= 3; x++)
            for (int z = -3; z <= 3; z++) Visit(m, x, z);
        SimulationClock.SetTime(10);
        Visit(m, 0);
        Assert.IsTrue(m.HasFrontier);
        float2 first = m.Frontier;
        Assert.AreEqual(3, math.cmax(math.abs(m.Key(first))));
        Assert.Greater(m.Known(first), 0f);
        Assert.AreEqual(0f, m.Known(At(4)));
        m.Reject(first);
        SimulationClock.SetTime(13);
        Visit(m, 0);
        Assert.IsTrue(m.HasFrontier);
        Assert.AreNotEqual(first, m.Frontier);
        SimulationClock.SetTime(16);
        Visit(m, 3);
        Assert.IsFalse(m.HasFrontier);
    }

    [Test]
    public void DifferentSightingsCannotDisproveOrRedirectFuelTrip()
    {
        var m = New();
        m.Remember(At(5), SpatialMemory.Kind.Fuel);
        m.Pursue(SpatialMemory.Kind.Fuel, At(5));
        SimulationClock.SetTime(2);
        m.Remember(At(1), SpatialMemory.Kind.Stone);
        m.Select(At(0), 0, 30, null, null, SpatialMemory.Kind.Stone);
        Assert.AreEqual(0, m.Misses);
        Assert.AreEqual(At(5), m.Supply);
        Assert.IsFalse(m.Better(At(0), At(1), SpatialMemory.Kind.Stone));
        m.Remember(At(1), SpatialMemory.Kind.Fuel);
        Assert.IsTrue(m.Better(At(0), At(1), SpatialMemory.Kind.Fuel));
        Visit(m, 0);
        m.Outcome(At(0), At(0), At(1), new MoveResult(0, 0, 0, false, true, true, true));
        Assert.AreEqual(0, m.FailedMoves);
    }

    [Test]
    public void PursuitKeepsPendingSearchUntilTargetChangesRegion()
    {
        Set("spatialExpansions", 1);
        using var nav = new SpatialMemory.Navigation();
        var m = New(nav);
        for (int i = 0; i < 10; i++) Visit(m, i);
        nav.BeginWindow();
        Assert.AreEqual(SpatialMemory.Result.Searching, m.Route(At(0), At(9), MoveIntent.ApproachFood, out _));
        for (int i = 0; i < 3; i++)
        {
            nav.BeginWindow();
            Assert.AreEqual(SpatialMemory.Result.Searching, m.Route(At(0), At(9) + new float2(0.1f, 0), MoveIntent.ApproachFood, out _));
        }
        Assert.AreEqual(1, m.Searches);
        Assert.AreEqual(SpatialMemory.Result.Searching, m.Route(At(0), At(5), MoveIntent.ApproachFood, out _));
        Assert.AreEqual(2, m.Searches);
        Assert.AreEqual(1, nav.Active);
        for (int i = 0; i < 8; i++) nav.BeginWindow();
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(5), MoveIntent.ApproachFood, out var step));
        Assert.AreEqual(At(4), step);
        m.Invalidate();
        Assert.AreEqual(0, m.Waypoints);
        Assert.IsFalse(m.HasWorkspace);
    }

    [Test]
    public void DiagonalCannotSkipADecayingSideFailure()
    {
        var m = New();
        Visit(m, 0); Visit(m, 1); Visit(m, 1, 1);
        Visit(m, 0); Visit(m, 0, 1); Visit(m, 1, 1);
        Visit(m, 0); Visit(m, 1, 1);
        m.Stuck(At(0), At(1));
        SimulationClock.SetTime(15);
        Assert.AreEqual(SpatialMemory.Result.Waypoint, m.Route(At(0), At(1, 1), MoveIntent.ReturnNest, out var step));
        Assert.AreEqual(At(0, 1), step);
    }

    [Test]
    public void ReducedCapacityRetainsRecentStrongRegionsAndOnlyTheirLinks()
    {
        var m = New();
        Visit(m, 0);
        SimulationClock.SetTime(600);
        Visit(m, 1);
        Visit(m, 2);
        var saved = new PopulationSnapshot.Agent();
        m.Capture(ref saved);
        Set("spatialCapacity", 2);
        var other = New();
        other.Restore(saved);
        Assert.AreEqual(0f, other.Known(At(0)));
        Assert.AreEqual(1, other.Connections);
        Assert.AreEqual(1f, other.Experience(At(1), At(2)));
    }
}
