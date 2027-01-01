using NUnit.Framework;

[Category("Core")]
public class PlanCatalogRestTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static readonly PlanHint[] Context =
    {
        PlanHint.FoodVisible, PlanHint.NestHasFood, PlanHint.AtNest, PlanHint.HasHome,
    };

    private static PlanHint Combination(int bits)
    {
        var h = PlanHint.None;
        for (int i = 0; i < Context.Length; i++)
            if ((bits & (1 << i)) != 0) h |= Context[i];
        return h;
    }

    [Test]
    public void BlockedRestIsNeverEnteredWhateverTheSurroundings()
    {
        for (int bits = 0; bits < 1 << Context.Length; bits++)
        {
            var h = Combination(bits) | PlanHint.RestBlocked;
            Assert.AreEqual(0, PlanCatalog.EntryMask(PlanKind.Rest, h), $"hints {h}");
            Assert.IsFalse(PlanCatalog.IsFeasible(PlanKind.Rest, h, -1), $"hints {h}");
        }
    }

    [Test]
    public void UnblockedRestOffersRestAndWalksHomeWhenAwayFromTheNest()
    {
        int rest = 1 << (int)EntityAction.Rest;
        int move = 1 << (int)EntityAction.MoveTo;
        for (int bits = 0; bits < 1 << Context.Length; bits++)
        {
            var h = Combination(bits);
            bool atNest = (h & PlanHint.AtNest) != 0;
            bool hasHome = (h & PlanHint.HasHome) != 0;
            int expected = rest | (atNest || !hasHome ? 0 : move);
            Assert.AreEqual(expected, PlanCatalog.EntryMask(PlanKind.Rest, h), $"hints {h}");
            Assert.IsTrue(PlanCatalog.IsFeasible(PlanKind.Rest, h, -1), $"hints {h}");
        }
    }

    [Test]
    public void BlockedRestHintDoesNotChangeOtherPlans()
    {
        for (int bits = 0; bits < 1 << Context.Length; bits++)
        {
            var h = Combination(bits);
            for (int p = 0; p < PlanCatalog.Count; p++)
            {
                var plan = (PlanKind)p;
                if (plan == PlanKind.Rest) continue;
                Assert.AreEqual(PlanCatalog.EntryMask(plan, h), PlanCatalog.EntryMask(plan, h | PlanHint.RestBlocked), $"{plan} {h}");
            }
        }
    }

    [Test]
    public void ARunningRestPlanStillFailsWhenItBecomesBlocked()
    {
        var p = new PlanProgress { Kind = PlanKind.Rest };
        PlanCatalog.Init(ref p);
        int next = PlanCatalog.Next(ref p, PlanHint.RestBlocked | PlanHint.AtNest, EntityCommandStatus.Failed, (int)EntityAction.Rest);
        Assert.AreEqual(PlanCatalog.Fail, next);
    }
}
