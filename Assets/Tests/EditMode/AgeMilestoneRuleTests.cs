using NUnit.Framework;
using TheRavine.Inventory;

[Category("Balance")]
public class AgeMilestoneRuleTests
{
    private static readonly float[] Thresholds = { 0.30f, 0.70f, 0.90f };

    private AgeMilestoneState _state;

    [SetUp]
    public void SetUp() => _state = default;

    private int Eval(float age, bool busy = false) => AgeMilestoneRule.Evaluate(age, Thresholds, busy, ref _state);

    [Test]
    public void EachThresholdFiresOnItsUpwardCrossing()
    {
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.10f));
        Assert.AreEqual(0, Eval(0.31f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.50f));
        Assert.AreEqual(1, Eval(0.71f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.80f));
        Assert.AreEqual(2, Eval(0.95f));
    }

    [Test]
    public void ThresholdValueItselfCounts()
    {
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.2999f));
        Assert.AreEqual(0, Eval(0.30f));
    }

    [Test]
    public void ARepeatedReadAtTheSameAgeDoesNotFireAgain()
    {
        Assert.AreEqual(0, Eval(0.31f));
        for (int i = 0; i < 10; i++) Assert.AreEqual(AgeMilestoneRule.None, Eval(0.31f));
    }

    [Test]
    public void DownwardMovementNeverFiresAndDoesNotRearmAThreshold()
    {
        Assert.AreEqual(1, Eval(0.75f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.50f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.10f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.75f));
        Assert.AreEqual(2, Eval(0.92f));
    }

    [Test]
    public void FirstReadPastSeveralThresholdsFiresOnlyTheHighest()
    {
        Assert.AreEqual(2, Eval(0.95f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.96f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.20f));
    }

    [Test]
    public void AJumpOverTwoThresholdsFiresOnlyTheHighestOfThem()
    {
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.10f));
        Assert.AreEqual(1, Eval(0.75f));
        Assert.AreEqual(2, Eval(0.91f));
    }

    [Test]
    public void FirstReadBelowTheFirstThresholdFiresNothing()
    {
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0f));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.29f));
    }

    [Test]
    public void ANewLifeRearmsEveryMilestone()
    {
        Assert.AreEqual(2, Eval(0.95f));
        AgeMilestoneRule.Reset(ref _state);

        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.05f));
        Assert.AreEqual(0, Eval(0.31f));
        Assert.AreEqual(1, Eval(0.71f));
        Assert.AreEqual(2, Eval(0.91f));
    }

    [Test]
    public void ABusyDisplaySkipsTheMilestoneAndItIsNotShownLater()
    {
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.31f, busy: true));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(0.32f));
        Assert.AreEqual(1, Eval(0.71f));
    }

    [Test]
    public void MissingThresholdsOrNonFiniteAgeFireNothingAndChangeNothing()
    {
        Assert.AreEqual(AgeMilestoneRule.None, AgeMilestoneRule.Evaluate(0.95f, null, false, ref _state));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(float.NaN));
        Assert.AreEqual(AgeMilestoneRule.None, Eval(float.PositiveInfinity));
        Assert.AreEqual(0, _state.Level);
        Assert.AreEqual(2, Eval(0.95f));
    }

    [Test]
    public void MilestoneTextsAreDistinctShortPlainAndFollowTheCopyRules()
    {
        var seen = new System.Collections.Generic.HashSet<string>();
        for (int i = 0; i < Thresholds.Length; i++)
        {
            string text = HudText.AgeMilestone(i);
            Assert.IsNotEmpty(text);
            Assert.IsTrue(seen.Add(text), text);
            Assert.LessOrEqual(text.Length, 40, text);
            Assert.IsFalse(text.Contains("!") || text.EndsWith("."), text);
            Assert.IsFalse(text.Contains("<") || text.Contains(">"), text);
        }
        Assert.AreEqual(string.Empty, HudText.AgeMilestone(-1));
        Assert.AreEqual(string.Empty, HudText.AgeMilestone(Thresholds.Length));
    }
}
