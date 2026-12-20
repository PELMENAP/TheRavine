using System;
using TheRavine.Base;

// Measures the frame at render scale 1.0 and then 0.5, one after the other, and restores the previous scale when it
// ends, is cancelled or is disposed. The scale goes through IRenderScaleControl, so saved settings and shared pipeline
// assets are never written. A frame that gets cheaper when the scale drops is supporting evidence of GPU limitation, not
// proof of it: a lower scale also shrinks CPU work in the render thread and the cost of fill-bound post effects.
public sealed class RenderScaleComparison : IDisposable
{
    public enum Phase : byte { Idle, WarmNative, MeasureNative, WarmReduced, MeasureReduced, Done, Failed }
    public enum Verdict : byte { None, Insensitive, Sensitive }

    public const float NativeScale = 1f;
    public const float ReducedScale = 0.5f;
    // Diagnostic timings, not simulation rules: the warm-up lets the pipeline rebuild and the delayed frame timings of the
    // old scale drain; the measurement must fill the analyzer window several times.
    public const double WarmSeconds = 2d;
    public const double MeasureSeconds = 6d;
    public const int MinSamples = 30;
    // The reduced-scale frame (GPU when both runs have it) at most this share of the native one counts as sensitive.
    public const double SensitiveRatio = 0.85d;
    // The pipeline is considered changed from outside when it reports a scale this far from the requested one.
    private const float ScaleTolerance = 0.01f;

    private struct Sums
    {
        public double Total, Gpu;
        public int Count, GpuCount;

        public void Add(in FrameSample s)
        {
            Total += s.TotalMs;
            Count++;
            if (!s.HasGpu) return;
            Gpu += s.GpuMs;
            GpuCount++;
        }

        public double MeanTotal => Count > 0 ? Total / Count : double.NaN;
        public double MeanGpu => GpuCount > 0 ? Gpu / GpuCount : double.NaN;
    }

    // Frame times of each measuring phase, kept for percentiles; frames beyond the capacity count in the means only.
    private const int TimeCapacity = 8192;
    private readonly float[] _nativeTimes = new float[TimeCapacity];
    private readonly float[] _reducedTimes = new float[TimeCapacity];
    private bool _sorted;

    private IRenderScaleControl _control;
    private Sums _native, _reduced;
    private double _phaseEnd;
    private float _requested;

    public Phase Current { get; private set; }
    public Verdict Result { get; private set; }
    public string FailureReason { get; private set; } = "";
    public bool Running => Current is Phase.WarmNative or Phase.MeasureNative or Phase.WarmReduced or Phase.MeasureReduced;
    public int NativeSamples => _native.Count;
    public int ReducedSamples => _reduced.Count;
    public double NativeTotalMs => _native.MeanTotal;
    public double ReducedTotalMs => _reduced.MeanTotal;
    public double NativeGpuMs => _native.MeanGpu;
    public double ReducedGpuMs => _reduced.MeanGpu;
    public bool GpuCompared => _native.GpuCount >= MinSamples && _reduced.GpuCount >= MinSamples;

    // False when a run is already going or the scale cannot be changed (headless, no device, unsupported pipeline).
    public bool Begin(IRenderScaleControl control, double now)
    {
        if (Running || control == null) return false;
        _native = default;
        _reduced = default;
        _sorted = false;
        Result = Verdict.None;
        FailureReason = "";
        _control = control;
        if (!Request(NativeScale))
        {
            Fail("render scale cannot be changed here");
            return false;
        }
        _phaseEnd = now + WarmSeconds;
        Current = Phase.WarmNative;
        return true;
    }

    // Every valid sample the classifier ingests; only the measuring phases keep it.
    public void Feed(in FrameSample sample)
    {
        if (!sample.Valid) return;
        if (Current == Phase.MeasureNative)
        {
            if (_native.Count < TimeCapacity) _nativeTimes[_native.Count] = sample.TotalMs;
            _native.Add(sample);
        }
        else if (Current == Phase.MeasureReduced)
        {
            if (_reduced.Count < TimeCapacity) _reducedTimes[_reduced.Count] = sample.TotalMs;
            _reduced.Add(sample);
        }
    }

    // Nearest-rank percentile of the frame time of a finished phase; NaN before the run is done or without samples.
    public double TotalPercentile(bool reduced, double fraction)
    {
        if (Current != Phase.Done) return double.NaN;
        int count = Math.Min(reduced ? _reduced.Count : _native.Count, TimeCapacity);
        if (count == 0) return double.NaN;
        if (!_sorted)
        {
            Array.Sort(_nativeTimes, 0, Math.Min(_native.Count, TimeCapacity));
            Array.Sort(_reducedTimes, 0, Math.Min(_reduced.Count, TimeCapacity));
            _sorted = true;
        }
        var times = reduced ? _reducedTimes : _nativeTimes;
        int rank = (int)Math.Ceiling(Math.Min(Math.Max(fraction, 0d), 1d) * count);
        return times[Math.Max(rank, 1) - 1];
    }

    // Once per frame: checks the scale is still the requested one and moves to the next phase when the time is up.
    public void Advance(double now)
    {
        if (!Running) return;
        if (_control == null || Math.Abs(_control.Current - _requested) > ScaleTolerance)
        {
            Fail("the render scale was changed from outside");
            return;
        }
        if (now < _phaseEnd) return;

        switch (Current)
        {
            case Phase.WarmNative:
                Current = Phase.MeasureNative;
                _phaseEnd = now + MeasureSeconds;
                break;
            case Phase.MeasureNative:
                if (!Request(ReducedScale))
                {
                    Fail("render scale cannot be changed here");
                    return;
                }
                Current = Phase.WarmReduced;
                _phaseEnd = now + WarmSeconds;
                break;
            case Phase.WarmReduced:
                Current = Phase.MeasureReduced;
                _phaseEnd = now + MeasureSeconds;
                break;
            case Phase.MeasureReduced:
                Finish();
                break;
        }
    }

    // Ends the run, if any, and puts the previous scale back.
    public void Cancel()
    {
        if (_control != null) _control.Clear();
        _control = null;
        if (Running) Current = Phase.Idle;
    }

    public void Dispose() => Cancel();

    private bool Request(float scale)
    {
        _requested = scale;
        return _control.TryOverride(scale);
    }

    private void Finish()
    {
        _control.Clear();
        _control = null;
        Current = Phase.Done;
        Result = Evaluate(_native, _reduced);
    }

    private void Fail(string reason)
    {
        if (_control != null) _control.Clear();
        _control = null;
        FailureReason = reason;
        Current = Phase.Failed;
    }

    private static Verdict Evaluate(in Sums native, in Sums reduced)
    {
        if (native.Count < MinSamples || reduced.Count < MinSamples) return Verdict.None;
        bool gpu = native.GpuCount >= MinSamples && reduced.GpuCount >= MinSamples;
        double baseline = gpu ? native.MeanGpu : native.MeanTotal;
        double lowered = gpu ? reduced.MeanGpu : reduced.MeanTotal;
        if (!(baseline > 0d) || double.IsNaN(lowered)) return Verdict.None;
        return lowered / baseline <= SensitiveRatio ? Verdict.Sensitive : Verdict.Insensitive;
    }
}
