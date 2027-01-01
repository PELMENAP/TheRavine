using NUnit.Framework;

[Category("Core")]
public class SlotSpinTests
{
    private const double Tick = 0.01d;

    private SimulationRules _rules;
    private SlotSpin _spin;
    private double _now;

    // The middle line pays five in a row, the top one three.
    private static readonly byte[] Winning =
    {
        1, 1, 1, 0, 2,
        0, 0, 0, 0, 0,
        2, 1, 0, 2, 1,
    };

    private static readonly byte[] Losing =
    {
        0, 1, 2, 0, 1,
        0, 1, 2, 0, 1,
        0, 1, 2, 0, 1,
    };

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _spin = new SlotSpin(_rules.Slot);
        _now = 100d;
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static byte[] Grids(params byte[][] grids)
    {
        var all = new byte[grids.Length * SlotLaw.Cells];
        for (int i = 0; i < grids.Length; i++) grids[i].CopyTo(all, i * SlotLaw.Cells);
        return all;
    }

    private byte[] Shown()
    {
        var grid = new byte[SlotLaw.Cells];
        for (int cell = 0; cell < grid.Length; cell++) grid[cell] = (byte)_spin.SymbolAt(cell, _now);
        return grid;
    }

    private SlotEvent Run(double seconds)
    {
        SlotEvent changed = SlotEvent.None;
        for (double end = _now + seconds; _now < end; _now += Tick) changed |= _spin.Step(_now);
        return changed;
    }

    [Test]
    public void TheFirstGridShowsNoWin()
    {
        for (int line = 0; line < SlotLaw.MaxLines; line++) Assert.AreEqual(0, SlotLaw.LinePay(Shown(), line, _rules.Slot.Symbols, out _), $"line {line}");
        Assert.AreEqual(SlotEvent.None, Run(1d));
        Assert.AreEqual(-1, _spin.Line);
    }

    [Test]
    public void TheReelsTurnUntilTheAnswerAndSettleOneByOne()
    {
        Assert.IsTrue(_spin.Begin(_now, 3));
        Assert.IsFalse(_spin.Begin(_now, 3));
        Run(2d);
        Assert.AreEqual(SlotPhase.Waiting, _spin.Phase);
        Assert.AreEqual(0, _spin.Settled);

        _spin.Answer(_now, Winning);
        double from = _now;
        int settled = 0;
        while (_spin.IsTurning && _now < from + 5d)
        {
            _now += Tick;
            SlotEvent changed = _spin.Step(_now);
            Assert.That(_spin.Settled - settled, Is.InRange(0, 1));
            Assert.AreEqual(_spin.Settled != settled, (changed & SlotEvent.Reel) != 0);
            Assert.AreEqual(_spin.Settled == SlotLaw.Reels, (changed & SlotEvent.Stood) != 0, "the outcome is told with the last reel");
            settled = _spin.Settled;
            for (int cell = 0; cell < SlotLaw.Cells; cell++)
                if (cell % SlotLaw.Reels < settled) Assert.AreEqual(Winning[cell], _spin.SymbolAt(cell, _now));
        }
        Assert.AreEqual(SlotSpin.ReelSeconds * SlotLaw.Reels, _now - from, 0.03d);
        CollectionAssert.AreEqual(Winning, Shown());
    }

    [Test]
    public void TheIconsOfATurningReelHoldForAWhile()
    {
        _spin.Begin(_now, 1);
        int before = _spin.SymbolAt(0, _now);
        Assert.AreEqual(before, _spin.SymbolAt(0, _now + SlotSpin.IconSeconds * 0.9d));
        Assert.AreNotEqual(before, _spin.SymbolAt(0, _now + SlotSpin.IconSeconds * 1.1d));
    }

    [Test]
    public void WinningLinesTakeTurnsOnceAndTheLongestStays()
    {
        _spin.Begin(_now, 3);
        _spin.Answer(_now, Winning);
        while (_spin.IsTurning) _spin.Step(_now += Tick);
        Assert.AreEqual(SlotPhase.Lines, _spin.Phase);
        Assert.AreEqual(0, _spin.Line);
        Assert.AreEqual(5, _spin.Run);

        Run(SlotSpin.LineSeconds + 0.05d);
        Assert.AreEqual(1, _spin.Line);
        Assert.AreEqual(3, _spin.Run);

        Run(SlotSpin.LineSeconds + 0.05d);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        Assert.AreEqual(0, _spin.Line);
        Assert.AreEqual(SlotEvent.None, Run(2d));
    }

    [Test]
    public void ALineThatWasNotPlayedIsNotDrawn()
    {
        _spin.Begin(_now, 1);
        _spin.Answer(_now, Winning);
        Run(2d);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        Assert.AreEqual(0, _spin.Line);

        _spin.Begin(_now, 9);
        Assert.AreEqual(-1, _spin.Line);
        _spin.Answer(_now, Losing);
        Run(2d);
        Assert.AreEqual(-1, _spin.Line);
    }

    [Test]
    public void FreeGamesFollowOneAnotherAndTheOutcomeWaitsForTheLast()
    {
        _spin.Begin(_now, 3);
        _spin.Answer(_now, Grids(Losing, Winning, Losing));
        Assert.AreEqual(3, _spin.Games);
        double paidStands = SlotSpin.ReelSeconds * SlotLaw.Reels;

        Assert.AreEqual(SlotEvent.None, Run(paidStands + SlotSpin.FreeSeconds - 0.05d) & SlotEvent.Stood);
        Assert.AreEqual(0, _spin.Game);
        Assert.AreEqual(SlotPhase.Standing, _spin.Phase);

        Assert.AreEqual(SlotEvent.None, Run(SlotSpin.FreeSeconds) & SlotEvent.Stood);
        Assert.AreEqual(1, _spin.Game);
        Assert.AreEqual(0, _spin.Line);

        Assert.AreNotEqual(SlotEvent.None, Run(SlotSpin.FreeSeconds) & SlotEvent.Stood);
        Assert.AreEqual(2, _spin.Game);
        CollectionAssert.AreEqual(Losing, Shown());
    }

    [Test]
    public void ASkipShowsTheEndAtOnceAndTellsTheOutcomeOnce()
    {
        _spin.Begin(_now, 3);
        Assert.AreEqual(SlotEvent.None, _spin.Skip(), "there is no end to show before the answer");
        Assert.AreEqual(SlotPhase.Waiting, _spin.Phase);

        _spin.Answer(_now, Grids(Losing, Losing, Winning));
        Run(0.2d);
        Assert.AreNotEqual(SlotEvent.None, _spin.Skip() & SlotEvent.Stood);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        Assert.AreEqual(2, _spin.Game);
        Assert.AreEqual(0, _spin.Line);
        CollectionAssert.AreEqual(Winning, Shown());
        Assert.AreEqual(SlotEvent.None, _spin.Skip());
        Assert.AreEqual(SlotEvent.None, Run(2d));
    }

    [Test]
    public void ASkipOfTheLinesDoesNotTellTheOutcomeAgain()
    {
        _spin.Begin(_now, 3);
        _spin.Answer(_now, Winning);
        while (_spin.IsTurning) _spin.Step(_now += Tick);
        Assert.AreEqual(SlotEvent.None, _spin.Skip() & SlotEvent.Stood);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
    }

    [Test]
    public void ClosingInTheMiddleEndsEverything()
    {
        _spin.Begin(_now, 3);
        _spin.Answer(_now, Grids(Losing, Winning));
        Run(0.3d);
        _spin.Stop();
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        Assert.AreEqual(-1, _spin.Line);
        Assert.AreEqual(SlotEvent.None, Run(5d));
        Assert.AreEqual(SlotEvent.None, _spin.Stop());
    }

    [Test]
    public void WithoutAnAnswerTheReelsStopOnTheOldGrid()
    {
        byte[] old = Shown();
        _spin.Begin(_now, 3);
        Assert.AreEqual(SlotEvent.None, Run(SlotSpin.AnswerSeconds - 0.1d));
        SlotEvent changed = Run(0.2d);
        Assert.AreNotEqual(SlotEvent.None, changed & SlotEvent.NoAnswer);
        Assert.AreEqual(SlotEvent.None, changed & SlotEvent.Stood);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        CollectionAssert.AreEqual(old, Shown());
    }

    [Test]
    public void ALateAnswerIsShownAtOnce()
    {
        _spin.Begin(_now, 3);
        Run(SlotSpin.AnswerSeconds + 0.1d);
        Assert.AreNotEqual(SlotEvent.None, _spin.Answer(_now, Winning) & SlotEvent.Stood);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        CollectionAssert.AreEqual(Winning, Shown());
    }

    [Test]
    public void ARefusalKeepsTheOldGrid()
    {
        _spin.Begin(_now, 1);
        _spin.Answer(_now, Winning);
        Run(2d);
        _spin.Begin(_now, 1);
        Run(0.3d);
        _spin.Stop();
        CollectionAssert.AreEqual(Winning, Shown());
    }

    [Test]
    public void ALongFrameLosesNoStep()
    {
        _spin.Begin(_now, 3);
        _spin.Answer(_now, Grids(Losing, Winning));
        SlotEvent changed = _spin.Step(_now + 60d);
        Assert.AreNotEqual(SlotEvent.None, changed & SlotEvent.Stood);
        Assert.AreEqual(SlotPhase.Rest, _spin.Phase);
        CollectionAssert.AreEqual(Winning, Shown());
    }
}
