using NUnit.Framework;
using TheRavine.Inventory;

[Category("Core")]
public class NestZoneCueRuleTests : RussianUiTests
{
    private NestZoneCueSettings _settings;
    private NestZoneCueState _state;

    [SetUp]
    public void SetUp()
    {
        _settings = NestZoneCueSettings.Default;
        _state = default;
    }

    private bool Eval(float depth, double now, int colony = 2, bool busy = false)
        => NestZoneCueRule.Evaluate(depth, colony, busy, now, ref _state, in _settings);

    [Test]
    public void FiresOnceOnEnteringFromOutside()
    {
        Assert.IsFalse(Eval(0f, 0.0));
        Assert.IsFalse(Eval(0.1f, 1.0));
        Assert.IsTrue(Eval(0.2f, 2.0));
    }

    [Test]
    public void DoesNotFireWhileStayingInside()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.5f, 1.0));

        for (int i = 2; i < 200; i++) Assert.IsFalse(Eval(0.5f + (i % 3) * 0.1f, i), "tick " + i);
    }

    [Test]
    public void SpawningInsideTheNestFiresNothing()
    {
        Assert.IsFalse(Eval(0.8f, 0.0));
        for (int i = 1; i < 20; i++) Assert.IsFalse(Eval(0.8f, i));
    }

    [Test]
    public void BorderJitterBetweenTheThresholdsNeverFires()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.2f, 1.0));

        for (int i = 2; i < 100; i++)
            Assert.IsFalse(Eval(i % 2 == 0 ? 0.06f : 0.14f, i), "tick " + i);
        Assert.IsFalse(Eval(0.2f, 200.0));
    }

    [Test]
    public void ThresholdsApplyAsEnterAndExit()
    {
        Eval(0f, 0.0);

        Assert.IsFalse(Eval(0.14f, 1.0));
        Assert.IsTrue(Eval(0.15f, 2.0));
    }

    [Test]
    public void ReenteringWithinTheCooldownAfterAnExitDoesNotFire()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.5f, 1.0));
        Assert.IsFalse(Eval(0.04f, 5.0));

        Assert.IsFalse(Eval(0.5f, 10.0));
        Assert.IsFalse(Eval(0.04f, 11.0));
        Assert.IsFalse(Eval(0.5f, 30.0));
    }

    [Test]
    public void ReenteringAfterTheCooldownFiresAgain()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.5f, 1.0));
        Assert.IsFalse(Eval(0.04f, 100.0));

        Assert.IsFalse(Eval(0.04f, 119.0));
        Assert.IsTrue(Eval(0.5f, 121.0));
    }

    [Test]
    public void TheCooldownCountsFromTheExitNotFromTheEntry()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.5f, 1.0));
        Assert.IsFalse(Eval(0.5f, 500.0));
        Assert.IsFalse(Eval(0.04f, 501.0));

        Assert.IsFalse(Eval(0.5f, 505.0));
        Assert.IsFalse(Eval(0.04f, 506.0));
        Assert.IsTrue(Eval(0.5f, 530.0));
    }

    [Test]
    public void ChangingColonyActsAsAFirstReadingAndFiresNothing()
    {
        Eval(0f, 0.0, colony: 2);
        Assert.IsTrue(Eval(0.5f, 1.0, colony: 2));

        Assert.IsFalse(Eval(0.5f, 2.0, colony: 3));
        Assert.IsFalse(Eval(0.5f, 3.0, colony: 3));
    }

    [Test]
    public void ABodyWithoutAColonyNeverFiresAndForgetsTheState()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.5f, 1.0));

        Assert.IsFalse(Eval(0.9f, 2.0, colony: -1));
        Assert.IsFalse(Eval(0.9f, 3.0, colony: 2));
    }

    [Test]
    public void ResetOnANewBodySuppressesTheFirstReadingAgain()
    {
        Eval(0f, 0.0);
        Assert.IsTrue(Eval(0.5f, 1.0));

        NestZoneCueRule.Reset(ref _state);

        Assert.IsFalse(Eval(0.5f, 2.0));
        Assert.IsFalse(Eval(0.04f, 3.0));
        Assert.IsFalse(Eval(0.5f, 4.0));
        Assert.IsFalse(Eval(0.04f, 5.0));
        Assert.IsTrue(Eval(0.5f, 40.0));
    }

    [Test]
    public void ABusyDisplaySkipsTheCueAndItIsNotShownWhileStayingInside()
    {
        Eval(0f, 0.0);

        Assert.IsFalse(Eval(0.5f, 1.0, busy: true));
        Assert.IsFalse(Eval(0.5f, 2.0));
        Assert.IsFalse(Eval(0.5f, 30.0));
    }

    [Test]
    public void NonFiniteDepthFiresNothingAndChangesNothing()
    {
        Eval(0f, 0.0);

        Assert.IsFalse(Eval(float.NaN, 1.0));
        Assert.IsFalse(Eval(float.PositiveInfinity, 2.0));
        Assert.IsTrue(Eval(0.5f, 3.0));
    }

    [Test]
    public void CueTextNamesTheColonyAndFollowsTheCopyRules()
    {
        string text = HudText.NestEntered(2);

        Assert.AreEqual("Гнездо · Колония 02", text);
        Assert.IsFalse(text.Contains("!") || text.EndsWith("."));
        Assert.LessOrEqual(text.Length, 40);
    }
}
