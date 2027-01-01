using NUnit.Framework;

[Category("Performance")]
public class PerfAggregationTests
{
    private static bool Reduce(double[] values, long[] counts, int n, bool weighted, out double mean, out double p95, out double max, out double sum, out long calls)
        => PerfAggregation.Reduce(values, counts, n, weighted, out mean, out p95, out max, out sum, out calls);

    [Test]
    public void OneInvocationIsItsOwnMean()
    {
        var values = new[] { 0.5d };
        var counts = new[] { 1L };
        Assert.IsTrue(PerfAggregation.TryMeanPerInvocation(values, counts, 1, out double mean, out long calls));
        Assert.AreEqual(0.5d, mean);
        Assert.AreEqual(1L, calls);
    }

    [Test]
    public void FrameWithManyInvocationsIsDividedByTheirNumber()
    {
        // One frame, 200 calls of 0.01 ms each: the sample carries 2 ms and Count 200.
        var values = new[] { 2d };
        var counts = new[] { 200L };
        Assert.IsTrue(PerfAggregation.TryMeanPerInvocation(values, counts, 1, out double mean, out long calls));
        Assert.AreEqual(0.01d, mean, 1e-12);
        Assert.AreEqual(200L, calls);
    }

    [Test]
    public void UnequalCountsAcrossFramesGiveTheWeightedMean()
    {
        // 1 call of 4 ms, 3 calls of 1 ms each (3 ms), 6 calls of 2 ms each (12 ms): 19 ms over 10 calls.
        var values = new[] { 4d, 3d, 12d };
        var counts = new[] { 1L, 3L, 6L };
        Assert.IsTrue(PerfAggregation.TryMeanPerInvocation(values, counts, 3, out double mean, out long calls));
        Assert.AreEqual(1.9d, mean, 1e-12);
        Assert.AreEqual(10L, calls);
        Assert.AreNotEqual((4d + 3d + 12d) / 3d, mean, "not the mean of the frame sums");
    }

    [Test]
    public void EmptyAndInvocationFreeWindowsAreMissing()
    {
        var values = new[] { 0d, 5d };
        var counts = new[] { 0L, 0L };
        Assert.IsFalse(PerfAggregation.TryMeanPerInvocation(values, counts, 0, out double mean, out long calls));
        Assert.IsTrue(double.IsNaN(mean));
        Assert.AreEqual(0L, calls);

        Assert.IsFalse(PerfAggregation.TryMeanPerInvocation(values, counts, 2, out mean, out calls));
        Assert.IsTrue(double.IsNaN(mean));

        Assert.IsFalse(Reduce(values, counts, 0, true, out mean, out double p95, out double max, out double sum, out calls));
        Assert.IsTrue(double.IsNaN(mean));
        Assert.AreEqual(0d, p95 + max + sum);
        Assert.IsFalse(Reduce(values, counts, 2, true, out mean, out p95, out max, out sum, out calls), "a marker with no invocation is missing");
        Assert.IsFalse(Reduce(values, counts, 0, false, out mean, out p95, out max, out sum, out calls));
    }

    [Test]
    public void ResetWindowReadsAsEmptyAndTheNextWindowIsIndependent()
    {
        var values = new double[8];
        var counts = new long[8];
        values[0] = 6d; counts[0] = 3L;
        Assert.IsTrue(Reduce(values, counts, 1, true, out double mean, out _, out _, out _, out _));
        Assert.AreEqual(2d, mean);

        // After the recorder is reset its Count is 0: nothing is read, nothing stale is reported.
        Assert.IsFalse(Reduce(values, counts, 0, true, out mean, out _, out _, out _, out _));
        Assert.IsTrue(double.IsNaN(mean));

        values[0] = 1d; counts[0] = 1L;
        Assert.IsTrue(Reduce(values, counts, 1, true, out mean, out _, out _, out _, out _));
        Assert.AreEqual(1d, mean);
    }

    [Test]
    public void SamplesWithoutInvocationAreIgnoredByEveryStatistic()
    {
        var values = new[] { 100d, 2d, 4d };
        var counts = new[] { 0L, 1L, 1L };
        Assert.IsTrue(Reduce(values, counts, 3, true, out double mean, out double p95, out double max, out double sum, out long calls));
        Assert.AreEqual(3d, mean);
        Assert.AreEqual(4d, max);
        Assert.AreEqual(6d, sum);
        Assert.AreEqual(4d, p95);
        Assert.AreEqual(2L, calls);
    }

    [Test]
    public void MarkerKeepsFrameStatisticsPerFrameWhileMeanIsPerInvocation()
    {
        var values = new[] { 1d, 1d, 1d, 1d, 10d };
        var counts = new[] { 1L, 1L, 1L, 1L, 10L };
        Assert.IsTrue(Reduce(values, counts, 5, true, out double mean, out double p95, out double max, out double sum, out long calls));
        Assert.AreEqual(14d / 14d, mean, 1e-12);
        Assert.AreEqual(10d, max, "worst frame total");
        Assert.AreEqual(14d, sum);
        Assert.AreEqual(14L, calls);
        Assert.AreEqual(10d, p95, "rank 5 of 5");
    }

    [Test]
    public void CounterWindowIsAveragedPerFrameWhateverItsCount()
    {
        var values = new[] { 10d, 20d, 30d };
        var counts = new[] { 0L, 0L, 0L };
        Assert.IsTrue(Reduce(values, counts, 3, false, out double mean, out double p95, out double max, out double sum, out long frames));
        Assert.AreEqual(20d, mean);
        Assert.AreEqual(30d, max);
        Assert.AreEqual(60d, sum);
        Assert.AreEqual(30d, p95);
        Assert.AreEqual(3L, frames);
    }

    [Test]
    public void AggregationAllocatesNothing()
    {
        var values = new double[PerfRecorders.Capacity];
        var counts = new long[PerfRecorders.Capacity];
        AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (i * 7919) % 1000;
                counts[i] = i % 5;
            }
            Reduce(values, counts, values.Length, true, out _, out _, out _, out _, out _);
            for (int i = 0; i < values.Length; i++) counts[i] = 1L + i % 3;
            PerfAggregation.TryMeanPerInvocation(values, counts, values.Length, out _, out _);
            Reduce(values, counts, values.Length, false, out _, out _, out _, out _, out _);
        }, 16, "PerfAggregation.Reduce");
    }
}
