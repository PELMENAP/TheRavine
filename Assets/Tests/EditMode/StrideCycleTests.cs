using NUnit.Framework;
using TheRavine.EntityControl;

public class StrideCycleTests
{
    private const float Stride = 2f;
    private const float MinAir = 0.15f;

    private static StrideEvent Walk(ref StrideCycle cycle, float distance) =>
        cycle.Advance(distance, true, 0.02f, Stride, MinAir);

    [Test]
    public void FirstSampleOnlyAdoptsTheState()
    {
        var cycle = new StrideCycle();
        Assert.AreEqual(StrideEvent.None, cycle.Advance(5f, true, 0.02f, Stride, MinAir));
        Assert.AreEqual(StrideEvent.None, Walk(ref cycle, 1f));
    }

    [Test]
    public void OneStepPerStrideOfDistance()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);

        int steps = 0;
        for (int i = 0; i < 100; i++)
            if (Walk(ref cycle, 0.25f) == StrideEvent.Step) steps++;

        Assert.AreEqual(12, steps);
    }

    [Test]
    public void StandingStillMakesNoSound()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);
        for (int i = 0; i < 50; i++) Assert.AreEqual(StrideEvent.None, Walk(ref cycle, 0f));
    }

    [Test]
    public void ALargeJumpInPositionGivesOneStepAtMost()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);
        Assert.AreEqual(StrideEvent.Step, Walk(ref cycle, 500f));
        Assert.AreEqual(StrideEvent.None, Walk(ref cycle, 0.1f));
    }

    [Test]
    public void AirborneBodyMakesNoStepsAndLandsOnce()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);

        for (int i = 0; i < 20; i++)
            Assert.AreEqual(StrideEvent.None, cycle.Advance(0.3f, false, 0.02f, Stride, MinAir));

        Assert.AreEqual(StrideEvent.Land, Walk(ref cycle, 0.3f));
        Assert.AreEqual(StrideEvent.None, Walk(ref cycle, 0.3f));
    }

    [Test]
    public void ShortHopBelowTheThresholdDoesNotLand()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);
        cycle.Advance(0f, false, 0.05f, Stride, MinAir);
        Assert.AreEqual(StrideEvent.None, Walk(ref cycle, 0f));
    }

    [Test]
    public void InvalidInputIsIgnored()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);
        Assert.AreEqual(StrideEvent.None, cycle.Advance(float.NaN, true, 0.02f, Stride, MinAir));
        Assert.AreEqual(StrideEvent.None, cycle.Advance(1f, true, 0.02f, 0f, MinAir));
        Assert.AreEqual(StrideEvent.None, cycle.Advance(-1f, true, 0.02f, Stride, MinAir));
    }

    [Test]
    public void AdvanceDoesNotAllocate()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);
        int tick = 0;
        AllocationAssert.Zero(() => cycle.Advance(0.1f, ++tick % 50 != 0, 0.02f, Stride, MinAir), 1000, "StrideCycle.Advance");
    }
}
