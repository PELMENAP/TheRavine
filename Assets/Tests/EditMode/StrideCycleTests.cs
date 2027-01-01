using NUnit.Framework;
using TheRavine.EntityControl;

[Category("Core")]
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
    public void FastMovementRespectsTheMinimumStepInterval()
    {
        var cycle = new StrideCycle();
        const float interval = 0.28f;
        const float dt = 0.02f;
        cycle.Advance(0f, true, dt, Stride, MinAir, interval);
        int previous = -100;
        int steps = 0;
        for (int i = 0; i < 100; i++)
        {
            if (cycle.Advance(10f, true, dt, Stride, MinAir, interval) != StrideEvent.Step) continue;
            Assert.GreaterOrEqual((i - previous) * dt, interval - 0.0001f);
            previous = i;
            steps++;
        }
        Assert.That(steps, Is.InRange(6, 8));
        Assert.AreEqual(StrideEvent.None, cycle.Advance(0f, true, 1f, Stride, MinAir, interval));
    }

    [Test]
    public void LandingHeightUsesTheHighestAirborneSampleAndTheLandingSurface()
    {
        var cycle = new StrideCycle();
        cycle.Advance(0f, true, 0.02f, Stride, MinAir, footHeight: 4f);
        cycle.Advance(0f, false, 0.1f, Stride, MinAir, footHeight: 7f);
        cycle.Advance(0f, false, 0.1f, Stride, MinAir, footHeight: 5f);
        Assert.AreEqual(StrideEvent.Land, cycle.Advance(0f, true, 0.02f, Stride, MinAir, footHeight: 2f));
        Assert.AreEqual(5f, cycle.LandingHeight);

        cycle.Advance(0f, false, 0.2f, Stride, MinAir, footHeight: 1.5f);
        Assert.AreEqual(StrideEvent.Land, cycle.Advance(0f, true, 0.02f, Stride, MinAir, footHeight: 1f));
        Assert.AreEqual(1f, cycle.LandingHeight);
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
    [Category("Performance")]
    public void AdvanceDoesNotAllocate()
    {
        var cycle = new StrideCycle();
        Walk(ref cycle, 0f);
        int tick = 0;
        AllocationAssert.Zero(() => cycle.Advance(0.1f, ++tick % 50 != 0, 0.02f, Stride, MinAir), 1000, "StrideCycle.Advance");
    }
}
