using NUnit.Framework;

[Category("Balance")]
public class AgentHungerTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static PlanProgress NewSeek(int legs = 4)
    {
        var p = new PlanProgress { Kind = PlanKind.Seek, MaxFailures = 100 };
        PlanCatalog.Init(ref p);
        p.Legs = legs;
        return p;
    }

    private static int Leg(ref PlanProgress p, PlanHint h)
        => PlanCatalog.Next(ref p, h, EntityCommandStatus.Completed, (int)EntityAction.MoveTo);

    private const PlanHint HungryAway = PlanHint.Hungry | PlanHint.HasHome | PlanHint.HasNest;

    [Test]
    public void AHungryAgentAwayFromHomeWithStoredFoodWalksHomeAndEatsThere()
    {
        var p = NewSeek();
        var away = HungryAway | PlanHint.StoredFood;
        Assert.AreEqual((int)EntityAction.MoveTo, PlanCatalog.Next(ref p, away, EntityCommandStatus.Completed, -1));
        Assert.AreEqual((byte)DirectionKind.Nest, p.Direction);
        Assert.AreEqual((int)EntityAction.MoveTo, Leg(ref p, away));
        Assert.AreEqual((byte)DirectionKind.Nest, p.Direction);
        Assert.AreEqual(0, p.Steps, "the walk home is not a search leg");

        var home = away | PlanHint.AtNest | PlanHint.NestHasFood;
        Assert.AreEqual((int)EntityAction.Eat, Leg(ref p, home));
        Assert.AreEqual(ushort.MaxValue & (1 << (int)DirectionKind.Nest), PlanCatalog.DirectionMask(PlanKind.Seek, away));
        Assert.AreNotEqual(0, PlanCatalog.EntryMask(PlanKind.Seek, home) & (1 << (int)EntityAction.Eat));
    }

    [Test]
    public void AnEmptyStoreOrASatedOrASeeingAgentExploresAsBefore()
    {
        var p = NewSeek();
        Assert.AreEqual((int)EntityAction.MoveTo, PlanCatalog.Next(ref p, HungryAway, EntityCommandStatus.Completed, -1));
        Assert.AreNotEqual((byte)DirectionKind.Nest, p.Direction);

        var sated = NewSeek();
        PlanCatalog.Next(ref sated, HungryAway | PlanHint.StoredFood | PlanHint.Sated, EntityCommandStatus.Completed, -1);
        Assert.AreNotEqual((byte)DirectionKind.Nest, sated.Direction);

        var sees = NewSeek();
        PlanCatalog.Next(ref sees, HungryAway | PlanHint.StoredFood | PlanHint.FoodVisible, EntityCommandStatus.Completed, -1);
        Assert.AreEqual((byte)DirectionKind.Food, sees.Direction);
    }

    [Test]
    public void StandingInTheNestWithoutBeingAbleToEatExploresInsteadOfLooping()
    {
        var p = NewSeek();
        var h = HungryAway | PlanHint.StoredFood | PlanHint.AtNest;
        Assert.AreEqual((int)EntityAction.MoveTo, PlanCatalog.Next(ref p, h, EntityCommandStatus.Completed, -1));
        Assert.AreNotEqual((byte)DirectionKind.Nest, p.Direction);
    }

    [Test]
    public void AHungrySeekRunsPastTheDrawnLegsAndFailsAtTheHungryLimit()
    {
        var p = NewSeek(4);
        int hungryMax = _rules.SeekHungryMaxLegs;
        int result = 0;
        int legs = 0;
        while (legs < 1000)
        {
            result = Leg(ref p, PlanHint.Hungry);
            legs++;
            if (result == PlanCatalog.Fail) break;
        }
        Assert.AreEqual(hungryMax, legs);
        Assert.Greater(legs, 10);
        Assert.IsTrue(p.FailedByLegs);
    }

    [Test]
    public void ASatedSeekStillFailsAtTheDrawnLegs()
    {
        var p = NewSeek(4);
        int legs = 0;
        int result;
        do { result = Leg(ref p, PlanHint.None); legs++; } while (result != PlanCatalog.Fail && legs < 100);
        Assert.AreEqual(4, legs);
        Assert.IsTrue(p.FailedByLegs);
    }

    [Test]
    public void AHungryLegsGoFrontierThreeTimesThenOneLevy()
    {
        var p = NewSeek(4);
        int frontier = _rules.SeekFrontierLegs;
        for (int cycle = 0; cycle < 2; cycle++)
        {
            for (int i = 0; i < frontier; i++)
            {
                Leg(ref p, PlanHint.Hungry);
                Assert.AreEqual((byte)DirectionKind.Frontier, p.LegDirection, $"cycle {cycle} leg {i}");
            }
            Leg(ref p, PlanHint.Hungry);
            Assert.AreEqual((byte)DirectionKind.Levy, p.LegDirection, $"cycle {cycle} levy");
        }
    }

    [Test]
    public void AHungryAgentNeverReceivesIdleAndNeverStandsInAnyPlanButRest()
    {
        int idle = 1 << (int)EntityAction.Idle;
        int move = 1 << (int)EntityAction.MoveTo;

        int seek = PlanCatalog.ExecMask(PlanKind.Seek, PlanHint.Hungry, -1, out bool frontier);
        Assert.AreEqual(0, seek & idle);
        Assert.AreNotEqual(0, seek & move);
        Assert.IsFalse(frontier);

        // a plan with no feasible action: a sated agent still skips, a hungry one moves toward the frontier
        Assert.AreEqual(0, PlanCatalog.ExecMask(PlanKind.Graze, PlanHint.None, -1, out frontier));
        Assert.IsFalse(frontier);
        Assert.AreEqual(move, PlanCatalog.ExecMask(PlanKind.Graze, PlanHint.Hungry, -1, out frontier));
        Assert.IsTrue(frontier);
        Assert.AreEqual((ushort)(1 << (int)DirectionKind.Frontier), PlanCatalog.DirectionMask(PlanKind.Graze, PlanHint.Hungry, true));

        Assert.AreEqual(0, PlanCatalog.ExecMask(PlanKind.Rest, PlanHint.Hungry | PlanHint.RestBlocked, -1, out frontier));
        Assert.IsFalse(frontier);
        Assert.AreEqual(0, PlanCatalog.ExecMask(PlanKind.Graze, PlanHint.Hungry, ~move, out frontier), "a caste without MoveTo keeps its mask");
    }

    [Test]
    public void TheHungerColumnsAreInTheLogHeader()
    {
        var header = SimulationLog.BuildHeader(false, false).Split(',');
        foreach (string column in new[] { "hungry_s", "hungry_idle_s", "hungry_plan_seek_s", "hungry_plan_graze_s", "hungry_no_food_known_s", "seek_fail_legs" })
            CollectionAssert.Contains(header, column);
    }
}
