using NUnit.Framework;
using TheRavine.Overlay;

[Category("Performance")]
public class FpsWindowTests
{
    [Test]
    public void NoValueUntilTheWindowFills()
    {
        var window = new FpsWindow();
        Assert.IsFalse(window.Add(0.016f, 1f));
        Assert.IsFalse(window.HasValue);
        Assert.AreEqual(0f, window.Fps);
    }

    [Test]
    public void SteadyFramesGiveTheirRate()
    {
        var window = new FpsWindow();
        bool published = false;
        for (int i = 0; i < 40; i++) published |= window.Add(0.025f, 1f);

        Assert.IsTrue(published);
        Assert.AreEqual(40f, window.Fps, 0.01f);
        Assert.AreEqual(25f, window.WorstMs, 0.01f);
    }

    [Test]
    public void WorstFrameIsTheLongestInTheWindow()
    {
        var window = new FpsWindow();
        window.Add(0.5f, 1f);
        window.Add(0.1f, 1f);
        Assert.IsTrue(window.Add(0.5f, 1f));
        Assert.AreEqual(3f / 1.1f, window.Fps, 0.01f);
        Assert.AreEqual(500f, window.WorstMs, 0.01f);
    }

    [Test]
    public void ValueHoldsUntilTheNextWindowCompletes()
    {
        var window = new FpsWindow();
        for (int i = 0; i < 8; i++) window.Add(0.125f, 1f);
        float first = window.Fps;
        Assert.AreEqual(8f, first, 0.001f);

        Assert.IsFalse(window.Add(0.25f, 1f));
        Assert.AreEqual(first, window.Fps);
    }

    [Test]
    public void NextWindowForgetsThePreviousWorstFrame()
    {
        var window = new FpsWindow();
        window.Add(0.5f, 1f);
        Assert.IsTrue(window.Add(0.5f, 1f));
        Assert.AreEqual(500f, window.WorstMs, 0.01f);
        for (int i = 0; i < 8; i++) window.Add(0.125f, 1f);

        Assert.AreEqual(125f, window.WorstMs, 0.01f);
    }

    [Test]
    public void InvalidDeltasAreIgnored()
    {
        var window = new FpsWindow();
        Assert.IsFalse(window.Add(float.NaN, 1f));
        Assert.IsFalse(window.Add(-1f, 1f));
        Assert.IsFalse(window.Add(0f, 1f));
        Assert.IsFalse(window.Add(float.PositiveInfinity, 1f));
        Assert.IsFalse(window.HasValue);
    }

    [Test]
    public void AddDoesNotAllocate()
    {
        var window = new FpsWindow();
        AllocationAssert.Zero(() => window.Add(0.016f, 1f), 1000, "FpsWindow.Add");
    }
}
