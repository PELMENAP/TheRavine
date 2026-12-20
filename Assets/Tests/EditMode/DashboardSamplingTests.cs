using NUnit.Framework;

public class DashboardSamplingTests
{
    [Test]
    public void HiddenDashboardNeverSamples()
    {
        double next = 0d;
        for (int i = 0; i < 100; i++)
            Assert.IsFalse(SimulationDebugDashboard.ShouldSample(false, i * 10d, 1d, ref next));
    }

    [Test]
    public void VisibleDashboardSamplesOncePerInterval()
    {
        double next = double.NegativeInfinity;
        Assert.IsTrue(SimulationDebugDashboard.ShouldSample(true, 5d, 1d, ref next));
        Assert.AreEqual(6d, next);
        Assert.IsFalse(SimulationDebugDashboard.ShouldSample(true, 5.5d, 1d, ref next));
        Assert.IsTrue(SimulationDebugDashboard.ShouldSample(true, 6d, 1d, ref next));
    }

    [Test]
    public void ReopeningSamplesAtOnceNotAfterTheOldInterval()
    {
        double next = double.NegativeInfinity;
        Assert.IsTrue(SimulationDebugDashboard.ShouldSample(true, 10d, 100d, ref next));
        Assert.IsFalse(SimulationDebugDashboard.ShouldSample(false, 11d, 100d, ref next));
        Assert.IsTrue(SimulationDebugDashboard.ShouldSample(true, 12d, 100d, ref next), "first visible frame samples immediately");
        Assert.IsFalse(SimulationDebugDashboard.ShouldSample(true, 13d, 100d, ref next));
    }
}
