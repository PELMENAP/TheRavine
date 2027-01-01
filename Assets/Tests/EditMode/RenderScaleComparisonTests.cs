using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
public class RenderScaleComparisonTests
{
    // Stands for the pipeline: the "previous" scale is what the player had before the comparison.
    private sealed class FakeScale : IRenderScaleControl
    {
        public float Scale = 0.8f;
        public bool Supported = true;
        public int Overrides;
        public int Clears;
        private float _saved;
        private bool _active;

        public float Current => Scale;

        public bool TryOverride(float scale)
        {
            if (!Supported) return false;
            if (!_active)
            {
                _saved = Scale;
                _active = true;
            }
            Scale = scale;
            Overrides++;
            return true;
        }

        public void Clear()
        {
            Clears++;
            if (!_active) return;
            Scale = _saved;
            _active = false;
        }
    }

    private const double Step = 1d / 60d;

    private static FrameSample Frame(double total, double gpu)
        => FrameSample.Create(total, total * 0.5, 0d, total * 0.2, 0d, gpu);

    // Runs until the comparison stops; frame times come from the scale the pipeline is at.
    private static double Run(RenderScaleComparison comparison, FakeScale pipeline, System.Func<float, FrameSample> frame, double start = 0d)
    {
        double now = start;
        for (int i = 0; i < 60 * 60 && comparison.Running; i++)
        {
            now += Step;
            comparison.Feed(frame(pipeline.Scale));
            comparison.Advance(now);
        }
        return now;
    }

    [Test]
    public void ACheaperReducedFrameIsSensitiveAndTheScaleIsRestored()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        Assert.IsTrue(comparison.Begin(pipeline, 0d));
        Run(comparison, pipeline, s => s < 0.75f ? Frame(11.0, 9.0) : Frame(20.0, 18.0));

        Assert.AreEqual(RenderScaleComparison.Phase.Done, comparison.Current);
        Assert.AreEqual(RenderScaleComparison.Verdict.Sensitive, comparison.Result);
        Assert.IsTrue(comparison.GpuCompared);
        Assert.AreEqual(20.0, comparison.NativeTotalMs, 1e-3);
        Assert.AreEqual(11.0, comparison.ReducedTotalMs, 1e-3);
        Assert.AreEqual(0.8f, pipeline.Scale, "the player's scale must come back");
        Assert.AreEqual(20.0, comparison.TotalPercentile(false, 0.99), 1e-3);
        Assert.AreEqual(11.0, comparison.TotalPercentile(true, 0.5), 1e-3);
    }

    [Test]
    public void AnUnchangedFrameIsInsensitive()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        Run(comparison, pipeline, s => Frame(16.0, 4.0));
        Assert.AreEqual(RenderScaleComparison.Verdict.Insensitive, comparison.Result);
        Assert.AreEqual(0.8f, pipeline.Scale);
    }

    [Test]
    public void WithoutGpuTimesTheFrameTimeDecides()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        Run(comparison, pipeline, s => s < 0.75f ? Frame(8.0, 0.0) : Frame(16.0, 0.0));
        Assert.IsFalse(comparison.GpuCompared);
        Assert.IsNaN(comparison.NativeGpuMs);
        Assert.AreEqual(RenderScaleComparison.Verdict.Sensitive, comparison.Result);
    }

    [Test]
    public void TooFewFramesGiveNoVerdict()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        double now = 0d;
        for (int i = 0; i < 60 * 30 && comparison.Running; i++)
        {
            now += Step;
            if (i % 40 == 0) comparison.Feed(Frame(16.0, 4.0));
            comparison.Advance(now);
        }
        Assert.AreEqual(RenderScaleComparison.Phase.Done, comparison.Current);
        Assert.AreEqual(RenderScaleComparison.Verdict.None, comparison.Result);
        Assert.AreEqual(0.8f, pipeline.Scale);
    }

    [Test]
    public void InvalidSamplesAreNotMeasured()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        Run(comparison, pipeline, s => default);
        Assert.AreEqual(0, comparison.NativeSamples);
        Assert.AreEqual(RenderScaleComparison.Verdict.None, comparison.Result);
    }

    [Test]
    public void AnUnsupportedPipelineFailsWithoutChangingAnything()
    {
        var pipeline = new FakeScale { Supported = false };
        var comparison = new RenderScaleComparison();
        Assert.IsFalse(comparison.Begin(pipeline, 0d));
        Assert.AreEqual(RenderScaleComparison.Phase.Failed, comparison.Current);
        Assert.IsNotEmpty(comparison.FailureReason);
        Assert.AreEqual(0.8f, pipeline.Scale);
        Assert.IsFalse(comparison.Running);
    }

    [Test]
    public void ACancelledRunRestoresTheScale()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        comparison.Advance(RenderScaleComparison.WarmSeconds + 0.1);
        comparison.Advance(RenderScaleComparison.WarmSeconds + RenderScaleComparison.MeasureSeconds + 0.2);
        Assert.AreEqual(RenderScaleComparison.ReducedScale, pipeline.Scale);

        comparison.Cancel();
        Assert.AreEqual(0.8f, pipeline.Scale);
        Assert.AreEqual(RenderScaleComparison.Phase.Idle, comparison.Current);
        Assert.IsFalse(comparison.Running);
    }

    [Test]
    public void DisposeRestoresTheScale()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        comparison.Dispose();
        Assert.AreEqual(0.8f, pipeline.Scale);
    }

    [Test]
    public void ARunCannotStartTwice()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        Assert.IsTrue(comparison.Begin(pipeline, 0d));
        Assert.IsFalse(comparison.Begin(pipeline, 0.1d));
        comparison.Cancel();
        Assert.AreEqual(0.8f, pipeline.Scale);
        Assert.IsTrue(comparison.Begin(pipeline, 1d));
        comparison.Cancel();
    }

    [Test]
    public void ASettingsChangeDuringTheRunEndsIt()
    {
        var pipeline = new FakeScale();
        var comparison = new RenderScaleComparison();
        comparison.Begin(pipeline, 0d);
        pipeline.Scale = 0.67f;
        comparison.Advance(0.5d);
        Assert.AreEqual(RenderScaleComparison.Phase.Failed, comparison.Current);
        Assert.IsNotEmpty(comparison.FailureReason);
        Assert.IsFalse(comparison.Running);
    }

    [Test]
    public void FeedingOutsideAMeasuringPhaseKeepsNothing()
    {
        var comparison = new RenderScaleComparison();
        comparison.Feed(Frame(16.0, 4.0));
        Assert.AreEqual(0, comparison.NativeSamples);
        Assert.AreEqual(0, comparison.ReducedSamples);
    }
}
