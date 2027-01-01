using NUnit.Framework;
using TheRavine.Inventory;

[Category("Core")]
public class ColdHintRuleTests
{
    [Test]
    public void ShowsAtNightOutsideANestWhenCold()
    {
        Assert.IsTrue(ColdHintRule.ShouldShow(true, false, 1.5f, false));
    }

    [Test]
    public void DaylightGivesNoHint()
    {
        Assert.IsFalse(ColdHintRule.ShouldShow(false, false, 1.5f, false));
    }

    [Test]
    public void InsideANestGivesNoHint()
    {
        Assert.IsFalse(ColdHintRule.ShouldShow(true, true, 1.5f, false));
    }

    [Test]
    public void DrainAtOrBelowOneGivesNoHint()
    {
        Assert.IsFalse(ColdHintRule.ShouldShow(true, false, 1f, false));
        Assert.IsFalse(ColdHintRule.ShouldShow(true, false, 0.8f, false));
        Assert.IsTrue(ColdHintRule.ShouldShow(true, false, 1.001f, false));
    }

    [Test]
    public void ShownOnceOnly()
    {
        Assert.IsFalse(ColdHintRule.ShouldShow(true, false, 1.5f, true));
    }
}
