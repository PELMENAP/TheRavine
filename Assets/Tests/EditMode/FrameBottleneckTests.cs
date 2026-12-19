using NUnit.Framework;
using UnityEngine;

public class FrameBottleneckTests
{
    // Busy times as the tests think of them; waits are added on top so the thread frame time includes them.
    private static FrameSample Frame(double total, double main, double render, double gpu, double mainWait = 0d)
        => FrameSample.Create(total, main + mainWait, mainWait, render, 0d, gpu);

    private static FrameBottleneckAnalyzer Fed(int frames, double total, double main, double render, double gpu, double mainWait = 0d)
    {
        var analyzer = new FrameBottleneckAnalyzer();
        for (int i = 0; i < frames; i++) analyzer.Add(Frame(total, main, render, gpu, mainWait));
        return analyzer;
    }

    [Test]
    public void MainThreadBoundFrameIsCpuMain()
        => Assert.AreEqual(FrameBottleneck.CpuMain, Fed(60, 16.7, 16.0, 4.0, 5.0).Current);

    [Test]
    public void RenderThreadBoundFrameIsCpuRender()
        => Assert.AreEqual(FrameBottleneck.CpuRender, Fed(60, 16.7, 6.0, 15.8, 8.0).Current);

    [Test]
    public void GpuBoundFrameIsGpu()
        => Assert.AreEqual(FrameBottleneck.Gpu, Fed(60, 16.7, 6.0, 3.0, 16.0).Current);

    [Test]
    public void TwoSaturatedStagesAreMixed()
        => Assert.AreEqual(FrameBottleneck.Mixed, Fed(60, 16.7, 15.0, 4.0, 15.2).Current);

    [Test]
    public void FrameThatWaitsOnPresentationIsFrameLimited()
    {
        // Every stage idle for most of the frame, the main thread mostly waiting: vsync or a frame cap, not work.
        var analyzer = Fed(60, 16.7, 5.0, 3.0, 6.0, mainWait: 11.0);
        Assert.AreEqual(FrameBottleneck.FrameLimited, analyzer.Current);
    }

    [Test]
    public void WaitsAreNotCountedAsProductiveCpuWork()
    {
        // The main thread frame is 16 ms of which 14 ms is a present wait: 2 ms of work, so it cannot be the bottleneck.
        var sample = FrameSample.Create(16.7, 16.0, 14.0, 3.0, 0.0, 6.0);
        Assert.AreEqual(2.0f, sample.MainMs, 1e-4f);
        Assert.AreEqual(14.0f, sample.MainWaitMs, 1e-4f);
        var analyzer = new FrameBottleneckAnalyzer();
        for (int i = 0; i < 60; i++) analyzer.Add(sample);
        Assert.AreNotEqual(FrameBottleneck.CpuMain, analyzer.Current);
    }

    [Test]
    public void MissingGpuTimeNeverReportsFrameLimitedOrGpu()
    {
        // Unsaturated main and render thread without a GPU reading: the wait on the GPU and on vsync look alike.
        var analyzer = Fed(60, 16.7, 5.0, 3.0, 0.0, mainWait: 11.0);
        Assert.IsFalse(analyzer.GpuAvailable);
        Assert.AreEqual(FrameBottleneck.Unknown, analyzer.Current);
    }

    [Test]
    public void MissingGpuTimeStillClassifiesASaturatedMainThread()
    {
        var analyzer = Fed(60, 16.7, 16.0, 4.0, 0.0);
        Assert.IsFalse(analyzer.GpuAvailable);
        Assert.AreEqual(FrameBottleneck.CpuMain, analyzer.Current);
    }

    [Test]
    public void MissingRenderThreadIsReportedAsUnavailable()
    {
        var analyzer = Fed(60, 16.7, 16.0, 0.0, 5.0);
        Assert.IsFalse(analyzer.RenderThreadAvailable);
        Assert.IsTrue(analyzer.GpuAvailable);
    }

    [Test]
    public void TooFewSamplesStayUnknown()
    {
        var analyzer = Fed(BottleneckThresholds.Default.MinSamples - 1, 16.7, 16.0, 4.0, 5.0);
        Assert.AreEqual(FrameBottleneck.Unknown, analyzer.Candidate);
        Assert.AreEqual(FrameBottleneck.Unknown, analyzer.Current);
    }

    [Test]
    public void StateChangesOnlyAfterTheCandidateRepeats()
    {
        var t = BottleneckThresholds.Default;
        var analyzer = Fed(t.MinSamples, 16.7, 6.0, 3.0, 16.0);
        Assert.AreEqual(FrameBottleneck.Gpu, analyzer.Candidate);
        Assert.AreEqual(FrameBottleneck.Unknown, analyzer.Current, "the first evaluation must not publish");
        for (int i = 1; i < t.ConfirmAfter; i++) analyzer.Add(Frame(16.7, 6.0, 3.0, 16.0));
        Assert.AreEqual(FrameBottleneck.Gpu, analyzer.Current);
    }

    [Test]
    public void OneNoisyFrameDoesNotChangeTheState()
    {
        var analyzer = Fed(60, 16.7, 16.0, 4.0, 5.0);
        Assume.That(analyzer.Current, Is.EqualTo(FrameBottleneck.CpuMain));
        analyzer.Add(Frame(120.0, 5.0, 2.0, 118.0));
        Assert.AreEqual(FrameBottleneck.CpuMain, analyzer.Current);
    }

    [Test]
    public void ASustainedChangeIsFollowed()
    {
        var analyzer = Fed(60, 16.7, 16.0, 4.0, 5.0);
        for (int i = 0; i < FrameBottleneckAnalyzer.Capacity + 5; i++) analyzer.Add(Frame(16.7, 6.0, 3.0, 16.0));
        Assert.AreEqual(FrameBottleneck.Gpu, analyzer.Current);
    }

    [Test]
    public void InvalidReadingsAreRejectedAndChangeNothing()
    {
        var analyzer = Fed(30, 16.7, 16.0, 4.0, 5.0);
        var before = analyzer.Stats;
        long accepted = analyzer.Accepted;
        var bad = new[]
        {
            FrameSample.Create(double.NaN, 10, 0, 5, 0, 5),
            FrameSample.Create(16.7, double.PositiveInfinity, 0, 5, 0, 5),
            FrameSample.Create(16.7, 10, double.NaN, 5, 0, 5),
            FrameSample.Create(16.7, 10, 0, 5, 0, double.NegativeInfinity),
            FrameSample.Create(-1, 10, 0, 5, 0, 5),
            FrameSample.Create(0, 10, 0, 5, 0, 5),
            FrameSample.Create(16.7, 0, 0, 5, 0, 5),
            FrameSample.Create(16.7, -4, 0, 5, 0, 5),
            FrameSample.Create(FrameSample.MaxFrameMs * 2, 10, 0, 5, 0, 5),
            default,
        };
        foreach (var sample in bad)
        {
            Assert.IsFalse(sample.Valid);
            Assert.IsFalse(analyzer.Add(sample));
        }
        Assert.AreEqual(bad.Length, analyzer.Rejected);
        Assert.AreEqual(accepted, analyzer.Accepted);
        Assert.AreEqual(before.Count, analyzer.Stats.Count);
        Assert.AreEqual(before.MeanTotalMs, analyzer.Stats.MeanTotalMs);
    }

    [Test]
    public void ZeroGpuAndRenderTimesMeanUnavailableNotFast()
    {
        var sample = FrameSample.Create(16.7, 10, 0, 0, 0, 0);
        Assert.IsTrue(sample.Valid);
        Assert.IsFalse(sample.HasGpu);
        Assert.IsFalse(sample.HasRender);
    }

    [Test]
    public void PercentilesAreNearestRankAndEmptyIsNaN()
    {
        var analyzer = new FrameBottleneckAnalyzer();
        Assert.IsNaN(analyzer.TotalPercentile(0.5f));
        for (int i = 1; i <= 50; i++) analyzer.Add(Frame(i, 1.0, 1.0, 1.0));
        Assert.AreEqual(25f, analyzer.TotalPercentile(0.5f));
        Assert.AreEqual(48f, analyzer.TotalPercentile(0.95f));
        Assert.AreEqual(50f, analyzer.TotalPercentile(0.99f));
        Assert.AreEqual(1f, analyzer.TotalPercentile(0f));
    }

    [Test]
    public void WindowKeepsTheNewestFrames()
    {
        var analyzer = new FrameBottleneckAnalyzer();
        for (int i = 0; i < FrameBottleneckAnalyzer.Capacity * 2; i++) analyzer.Add(Frame(i < FrameBottleneckAnalyzer.Capacity ? 100.0 : 10.0, 1.0, 1.0, 1.0));
        Assert.AreEqual(FrameBottleneckAnalyzer.Capacity, analyzer.Count);
        Assert.AreEqual(10f, analyzer.Stats.MeanTotalMs, 1e-4f);
    }

    [Test]
    public void ResetForgetsEverything()
    {
        var analyzer = Fed(60, 16.7, 16.0, 4.0, 5.0);
        analyzer.Reset();
        Assert.AreEqual(0, analyzer.Count);
        Assert.AreEqual(FrameBottleneck.Unknown, analyzer.Current);
        Assert.AreEqual(FrameBottleneck.Unknown, analyzer.Candidate);
        Assert.IsNaN(analyzer.TotalPercentile(0.5f));
    }

    [Test]
    public void FrameTimingConversionRemovesWaits()
    {
        var timing = new FrameTiming
        {
            cpuFrameTime = 16.6,
            cpuMainThreadFrameTime = 15.0,
            cpuMainThreadPresentWaitTime = 3.0,
            cpuRenderThreadFrameTime = 10.0,
            cpuRenderThreadPresentWaitTime = 2.0,
            gpuFrameTime = 0.0,
        };
        var sample = FrameBottleneckClassifier.ToSample(timing);
        Assert.IsTrue(sample.Valid);
        Assert.AreEqual(12f, sample.MainMs, 1e-4f);
        Assert.AreEqual(8f, sample.RenderMs, 1e-4f);
        Assert.IsTrue(sample.HasRender);
        Assert.IsFalse(sample.HasGpu, "a zero GPU time is a frame whose timing has not arrived");
        Assert.IsFalse(FrameBottleneckClassifier.ToSample(default).Valid);
    }

    [Test]
    public void DisabledClassifierDoesNothingAndAnUnsupportedOneStaysUsable()
    {
        var classifier = new FrameBottleneckClassifier();
        Assert.AreEqual(0, classifier.Poll());
        Assert.AreEqual(FrameBottleneckClassifier.Availability.Disabled, classifier.State);

        classifier.Enabled = true;
        Assert.DoesNotThrow(() => classifier.Poll());
        Assert.AreNotEqual(FrameBottleneckClassifier.Availability.Disabled, classifier.State);
        Assert.AreEqual(FrameBottleneck.Unknown, classifier.Analyzer.Current);

        classifier.Enabled = false;
        Assert.AreEqual(FrameBottleneckClassifier.Availability.Disabled, classifier.State);
        Assert.AreEqual(0, classifier.Analyzer.Count);
    }

    [Test]
    public void IngestionAndClassificationAllocateNothing()
    {
        var analyzer = new FrameBottleneckAnalyzer();
        for (int i = 0; i < FrameBottleneckAnalyzer.Capacity; i++) analyzer.Add(Frame(16.7, 16.0, 4.0, 5.0));
        double total = 16.7;
        AllocationAssert.Zero(() =>
        {
            analyzer.Add(FrameSample.Create(total, 16.0, 0.0, 4.0, 0.0, 5.0));
            analyzer.Add(default);
            analyzer.TotalPercentile(0.95f);
            FrameBottleneckAnalyzer.Classify(analyzer.Stats, BottleneckThresholds.Default);
        }, 200, "FrameBottleneckAnalyzer");
    }
}
