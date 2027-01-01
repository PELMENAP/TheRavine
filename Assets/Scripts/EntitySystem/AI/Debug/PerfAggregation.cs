using System;

// Reduces the samples of one ProfilerRecorder window. A marker sample is the time of one frame summed over
// the invocations of that frame (ProfilerRecorderOptions.SumAllSamplesInFrame, part of the default options),
// and its Count is the number of invocations summed. Mean is per invocation, the other statistics are per frame.
public static class PerfAggregation
{
    // Sum of values over sum of counts. False when no sample carries an invocation.
    public static bool TryMeanPerInvocation(double[] values, long[] counts, int n, out double mean, out long invocations)
    {
        mean = double.NaN;
        invocations = 0L;
        double total = 0d;
        for (int i = 0; i < n; i++)
        {
            long c = counts[i];
            if (c <= 0L) continue;
            total += values[i];
            invocations += c;
        }
        if (invocations <= 0L) return false;
        mean = total / invocations;
        return true;
    }

    // Marker window: samples without an invocation are dropped, `mean` is the time of one invocation,
    // `p95`, `max` and `sum` are over the frames that invoked the marker. False when no frame did; `mean` is NaN then.
    // Counter window (weighted false): every sample is one frame, `mean` is the mean per frame, never empty for n > 0.
    // The arrays are reordered.
    public static bool Reduce(double[] values, long[] counts, int n, bool weighted,
        out double mean, out double p95, out double max, out double sum, out long invocations)
    {
        mean = double.NaN;
        p95 = max = sum = 0d;
        invocations = 0L;
        if (n <= 0) return false;

        if (weighted)
        {
            int kept = 0;
            for (int i = 0; i < n; i++)
            {
                if (counts[i] <= 0L) continue;
                values[kept] = values[i];
                counts[kept] = counts[i];
                kept++;
            }
            n = kept;
            if (n == 0) return false;
            TryMeanPerInvocation(values, counts, n, out mean, out invocations);
            PerfRecorders.Summarize(values, n, out _, out p95, out max, out sum);
            return true;
        }

        invocations = n;
        PerfRecorders.Summarize(values, n, out mean, out p95, out max, out sum);
        return true;
    }
}
