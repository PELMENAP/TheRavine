using NUnit.Framework;

using TheRavine.EntityControl;

[Category("Core")]
public class LineChronicleTests : RussianUiTests
{
    private SimulationRules _rules;
    private LineChronicle _line;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _line = new LineChronicle();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static ChronicleStep Healthy(float dt = 1f) => new() { Dt = dt, HpFraction = 1f };

    private void Step(ChronicleStep step) => _line.Step(in step, _rules);

    private bool Has(Deed deed) => LineChronicle.Has(_line.Deeds, deed);

    [Test]
    public void ADeedIsAnnouncedOnce()
    {
        Assert.IsTrue(_line.Note(Deed.Hunt));
        Assert.IsFalse(_line.Note(Deed.Hunt));
        Assert.IsTrue(_line.TryTakeFresh(out Deed deed));
        Assert.AreEqual(Deed.Hunt, deed);
        Assert.IsFalse(_line.TryTakeFresh(out _));
    }

    [Test]
    public void AWinterCountsWhenItIsLivedToItsEnd()
    {
        var winter = Healthy(_rules.ChronicleWinterSeconds);
        winter.Winter = true;
        Step(winter);
        Assert.IsFalse(Has(Deed.Winter));
        Step(Healthy());
        Assert.IsTrue(Has(Deed.Winter));
    }

    [Test]
    public void TheEndOfAWinterAloneIsNotAWinter()
    {
        var winter = Healthy(_rules.ChronicleWinterSeconds * 0.5f);
        winter.Winter = true;
        Step(winter);
        Step(Healthy());
        Assert.IsFalse(Has(Deed.Winter));
    }

    [Test]
    public void RecoveryIsADeedAndAScratchIsNot()
    {
        var hurt = Healthy();
        hurt.HpFraction = _rules.ChronicleDyingFraction + 0.05f;
        Step(hurt);
        Step(Healthy());
        Assert.IsFalse(Has(Deed.Escape));

        hurt.HpFraction = _rules.ChronicleDyingFraction * 0.5f;
        Step(hurt);
        Step(Healthy());
        Assert.IsTrue(Has(Deed.Escape));
    }

    [Test]
    public void TheFarTrailEndsAtTheNest()
    {
        var far = Healthy();
        far.HasNest = true;
        far.NestDistance = _rules.ChronicleTrailDistance;
        Step(far);
        Assert.IsFalse(Has(Deed.FarTrail));
        far.NestDistance = 0f;
        far.AtNest = true;
        Step(far);
        Assert.IsTrue(Has(Deed.FarTrail));
        Assert.IsTrue(Has(Deed.Hearth));
    }

    [Test]
    public void AnHeirCarriesTheLineOnAndADeathWithoutOneEndsIt()
    {
        _line.Note(Deed.Hunt);
        _line.Pass(true, _rules);
        Assert.AreEqual(2, _line.Generation);
        Assert.IsTrue(Has(Deed.Hunt) && Has(Deed.BloodPassed) && Has(Deed.GreyHair));
        while (_line.Generation < _rules.ChronicleDeepGenerations) _line.Pass(false, _rules);
        Assert.IsTrue(Has(Deed.DeepLine));

        _line.End();
        Assert.AreEqual(0u, _line.Deeds);
        Assert.AreEqual(1, _line.Generation);
        Assert.IsFalse(_line.TryTakeFresh(out _));
    }

    [Test]
    public void ARestoredLineIsNotAnnouncedAgainAndDropsUnknownBits()
    {
        _line.Restore(uint.MaxValue, 0);
        Assert.AreEqual(LineChronicle.AllDeeds, _line.Deeds);
        Assert.AreEqual(1, _line.Generation);
        Assert.IsFalse(_line.TryTakeFresh(out _));
    }

    [Test]
    public void EveryDeedHasATextAndTheStakeNamesTheHeir()
    {
        Assert.AreEqual((int)Deed.Count, ChronicleView.Count);
        for (int i = 0; i < ChronicleView.Count; i++)
        {
            Assert.IsNotEmpty(ChronicleView.Of((Deed)i).Name);
            Assert.IsNotEmpty(ChronicleView.Of((Deed)i).Way);
        }
        var alone = new ChronicleEvent { Generation = 1 };
        Assert.AreEqual(ChronicleView.NoHeir, ChronicleView.Stake(in alone));
        var kin = new ChronicleEvent { Generation = 2, Descendants = 3, HeirDistance = 40f };
        StringAssert.Contains("Живых потомков — 3", ChronicleView.Stake(in kin));
        StringAssert.Contains("40 м", ChronicleView.Stake(in kin));
        Assert.IsEmpty(ChronicleView.Recorded((byte)Deed.Count));
    }
}
