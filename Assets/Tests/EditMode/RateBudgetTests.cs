using NUnit.Framework;
using TheRavine.EntityControl;

[Category("Core")]
public class RateBudgetTests
{
    private const float Rate = 20f;
    private const float Burst = 8f;

    [Test]
    public void SteadyTrafficBelowTheRateIsAlwaysAccepted()
    {
        var budget = new RateBudget();

        for (int i = 0; i < 200; i++)
            Assert.IsTrue(budget.TryConsume(i * 0.1, Rate, Burst), $"request {i}");
    }

    [Test]
    public void HundredTimesTheRateIsCappedNearTheBudget()
    {
        var budget = new RateBudget();
        double normalPerSecond = 10.0;
        double spamPerSecond = normalPerSecond * 100.0;
        double duration = 2.0;
        int accepted = 0;
        int total = (int)(spamPerSecond * duration);

        for (int i = 0; i < total; i++)
            if (budget.TryConsume(i / spamPerSecond, Rate, Burst)) accepted++;

        Assert.LessOrEqual(accepted, Burst + Rate * duration + 2);
        Assert.GreaterOrEqual(accepted, Rate * duration);
    }

    [Test]
    public void InstantBurstIsBounded()
    {
        var budget = new RateBudget();
        int accepted = 0;

        for (int i = 0; i < 1000; i++)
            if (budget.TryConsume(5.0, Rate, Burst)) accepted++;

        Assert.GreaterOrEqual(accepted, (int)Burst);
        Assert.LessOrEqual(accepted, (int)Burst + 2);
    }

    [Test]
    public void BudgetRecoversAfterAPause()
    {
        var budget = new RateBudget();
        for (int i = 0; i < 1000; i++) budget.TryConsume(1.0, Rate, Burst);
        Assert.IsFalse(budget.TryConsume(1.0, Rate, Burst));

        Assert.IsTrue(budget.TryConsume(3.0, Rate, Burst));
    }

    [TestCase(0f, 8f)]
    [TestCase(-1f, 8f)]
    [TestCase(float.NaN, 8f)]
    [TestCase(20f, 0f)]
    [TestCase(20f, -3f)]
    [TestCase(20f, float.NaN)]
    public void InvalidParametersRefuseEverything(float rate, float burst)
    {
        var budget = new RateBudget();

        Assert.IsFalse(budget.TryConsume(0.0, rate, burst));
        Assert.IsFalse(budget.TryConsume(100.0, rate, burst));
    }

    [Test]
    public void BudgetsAreIndependent()
    {
        var movement = new RateBudget();
        var craft = new RateBudget();
        for (int i = 0; i < 1000; i++) movement.TryConsume(0.0, Rate, Burst);

        Assert.IsTrue(craft.TryConsume(0.0, 5f, 5f));
    }

    [Test]
    public void ACostedConsumeEqualsThatManySingleConsumes()
    {
        for (int cost = 1; cost <= 20; cost++)
        {
            var single = new RateBudget();
            var costed = new RateBudget();
            bool allSingles = true;
            for (int i = 0; i < cost; i++) allSingles &= single.TryConsume(0.0, Rate, Burst);

            Assert.AreEqual(allSingles, costed.TryConsume(0.0, Rate, Burst, cost), "cost " + cost);
            if (!allSingles) continue;
            int extraSingle = 0, extraCosted = 0;
            while (single.TryConsume(0.0, Rate, Burst)) extraSingle++;
            while (costed.TryConsume(0.0, Rate, Burst)) extraCosted++;
            Assert.AreEqual(extraSingle, extraCosted, "cost " + cost);
        }
    }

    [Test]
    public void ACostBelowOneOrNotFiniteIsRefused()
    {
        var budget = new RateBudget();
        Assert.IsFalse(budget.TryConsume(0.0, Rate, Burst, 0f));
        Assert.IsFalse(budget.TryConsume(0.0, Rate, Burst, -2f));
        Assert.IsFalse(budget.TryConsume(0.0, Rate, Burst, float.NaN));
        Assert.IsTrue(budget.TryConsume(0.0, Rate, Burst, 1f));
    }

    [Test]
    public void ABlueprintOfEditBurstPlusOneCellsIsTheLargestThatPassesAnIdleBudget()
    {
        const float editRate = 20f;
        const float editBurst = 16f;
        var fits = new RateBudget();
        Assert.IsTrue(fits.TryConsume(0.0, editRate, editBurst));
        Assert.IsTrue(fits.TryConsume(0.0, editRate, editBurst, 16f), "17 cells: one unit, then sixteen");

        var tooBig = new RateBudget();
        Assert.IsTrue(tooBig.TryConsume(0.0, editRate, editBurst));
        Assert.IsFalse(tooBig.TryConsume(0.0, editRate, editBurst, 17f), "18 cells never pass");
    }
}
