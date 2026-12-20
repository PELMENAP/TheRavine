using NUnit.Framework;
using Unity.PerformanceTesting;

// Hardware-sensitive measurements of the diagnostic helpers. They record samples for the Performance Testing report and
// assert nothing about time: relative budgets live in tools/benchmarks/budgets.json and are compared by tools/bench_compare.py.
// The allocation guarantees are asserted in EditMode (AllocationAssert.Zero), not here.
[Category("Performance")]
public class HelperPerformanceTests
{
    [Test, Performance]
    public void FrameAnalyzerIngestion()
    {
        var analyzer = new FrameBottleneckAnalyzer();
        var sample = FrameSample.Create(16.7, 16.0, 0.0, 4.0, 0.0, 5.0);
        Measure.Method(() =>
            {
                for (int i = 0; i < 100; i++) analyzer.Add(sample);
                analyzer.TotalPercentile(0.99f);
            })
            .WarmupCount(10).MeasurementCount(30).IterationsPerMeasurement(10).GC().Run();
    }

    [Test, Performance]
    public void TopKSelectionOverALargePopulation()
    {
        const int n = 10000;
        var scores = new float[n];
        var rng = new System.Random(5);
        for (int i = 0; i < n; i++) scores[i] = (float)rng.NextDouble();
        var top = new BoundedTopK<int>(5);
        Measure.Method(() =>
            {
                top.Clear();
                for (int i = 0; i < n; i++) top.Offer(i, scores[i]);
            })
            .WarmupCount(5).MeasurementCount(30).IterationsPerMeasurement(5).GC().Run();
    }

    [Test, Performance]
    public void WeightedMeanReduction()
    {
        const int n = 8192;
        var values = new double[n];
        var counts = new long[n];
        Measure.Method(() =>
            {
                for (int i = 0; i < n; i++)
                {
                    values[i] = i % 17 + 1;
                    counts[i] = i % 5;
                }
                PerfAggregation.Reduce(values, counts, n, true, out _, out _, out _, out _, out _);
            })
            .WarmupCount(5).MeasurementCount(30).IterationsPerMeasurement(5).GC().Run();
    }
}
