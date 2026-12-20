using System;

// Which stage most plausibly limits the frame, from FrameTimingManager readings. A hint for choosing what to profile
// next, not a substitute for the Unity Profiler or a GPU capture.
public enum FrameBottleneck : byte { Unknown, CpuMain, CpuRender, Gpu, FrameLimited, Mixed }

// One frame, waits already removed from the thread times: MainMs and RenderMs are productive CPU time, the waits (present,
// vsync, GPU back-pressure) are kept apart. A reading that is not finite, negative or out of range makes the whole sample
// invalid; a missing render thread or GPU reading only clears HasRender or HasGpu.
public readonly struct FrameSample
{
    public const double MaxFrameMs = 5000d;

    public readonly float TotalMs;
    public readonly float MainMs;
    public readonly float RenderMs;
    public readonly float GpuMs;
    public readonly float MainWaitMs;
    public readonly bool Valid;
    public readonly bool HasRender;
    public readonly bool HasGpu;

    private FrameSample(float total, float main, float mainWait, float render, float gpu, bool hasRender, bool hasGpu)
    {
        TotalMs = total;
        MainMs = main;
        MainWaitMs = mainWait;
        RenderMs = render;
        GpuMs = gpu;
        HasRender = hasRender;
        HasGpu = hasGpu;
        Valid = true;
    }

    public static FrameSample Create(double totalMs, double mainFrameMs, double mainWaitMs,
        double renderFrameMs, double renderWaitMs, double gpuMs)
    {
        if (!Sane(totalMs) || totalMs <= 0d) return default;
        if (!Sane(mainFrameMs) || mainFrameMs <= 0d || !Sane(mainWaitMs) || !Sane(renderFrameMs) || !Sane(renderWaitMs) || !Sane(gpuMs))
            return default;

        double main = Math.Max(0d, mainFrameMs - mainWaitMs);
        bool hasRender = renderFrameMs > 0d;
        double render = hasRender ? Math.Max(0d, renderFrameMs - renderWaitMs) : 0d;
        bool hasGpu = gpuMs > 0d;
        return new FrameSample((float)totalMs, (float)main, (float)Math.Min(mainWaitMs, mainFrameMs), (float)render,
            hasGpu ? (float)gpuMs : 0f, hasRender, hasGpu);
    }

    private static bool Sane(double value) => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d && value <= MaxFrameMs;
}

// Means over the rolling window. A stage is included only when most of the window carries a reading for it.
public readonly struct FrameWindowStats
{
    public readonly int Count;
    public readonly int RenderCount;
    public readonly int GpuCount;
    public readonly float MeanTotalMs;
    public readonly float MeanMainMs;
    public readonly float MeanRenderMs;
    public readonly float MeanGpuMs;
    public readonly float MeanMainWaitMs;

    public FrameWindowStats(int count, int renderCount, int gpuCount, float total, float main, float render, float gpu, float mainWait)
    {
        Count = count;
        RenderCount = renderCount;
        GpuCount = gpuCount;
        MeanTotalMs = total;
        MeanMainMs = main;
        MeanRenderMs = render;
        MeanGpuMs = gpu;
        MeanMainWaitMs = mainWait;
    }
}

public readonly struct BottleneckThresholds
{
    // A stage busy for at least this share of the frame is saturated.
    public readonly float Busy;
    // Two saturated stages closer than this share of the frame are reported as Mixed.
    public readonly float MixedMargin;
    // Main-thread wait share from which an unsaturated frame counts as limited by presentation or synchronisation.
    public readonly float WaitShare;
    // Valid samples needed before anything but Unknown is reported.
    public readonly int MinSamples;
    // Consecutive evaluations that must agree before the published state changes.
    public readonly int ConfirmAfter;
    // Share of the window that must carry a reading before the render thread or the GPU is trusted.
    public readonly float Coverage;

    public BottleneckThresholds(float busy, float mixedMargin, float waitShare, int minSamples, int confirmAfter, float coverage)
    {
        Busy = busy;
        MixedMargin = mixedMargin;
        WaitShare = waitShare;
        MinSamples = minSamples;
        ConfirmAfter = confirmAfter;
        Coverage = coverage;
    }

    public static readonly BottleneckThresholds Default = new(0.80f, 0.10f, 0.20f, 20, 3, 0.5f);
}

// Rolling window plus classification, without engine calls: the part under test. All storage is created once.
public sealed class FrameBottleneckAnalyzer
{
    public const int Capacity = 60;

    private readonly FrameSample[] _ring = new FrameSample[Capacity];
    private readonly float[] _scratch = new float[Capacity];
    private readonly BottleneckThresholds _thresholds;
    private int _head;
    private int _count;
    private FrameBottleneck _pending;
    private int _pendingRuns;

    public FrameBottleneckAnalyzer() : this(BottleneckThresholds.Default) { }

    public FrameBottleneckAnalyzer(in BottleneckThresholds thresholds) => _thresholds = thresholds;

    public FrameBottleneck Current { get; private set; }
    public FrameBottleneck Candidate { get; private set; }
    public FrameWindowStats Stats { get; private set; }
    public int Count => _count;
    public long Accepted { get; private set; }
    public long Rejected { get; private set; }
    public bool GpuAvailable => Covered(Stats.GpuCount);
    public bool RenderThreadAvailable => Covered(Stats.RenderCount);

    public void Reset()
    {
        _head = _count = 0;
        _pending = FrameBottleneck.Unknown;
        _pendingRuns = 0;
        Current = Candidate = FrameBottleneck.Unknown;
        Stats = default;
    }

    // False for an invalid sample, which changes nothing but the rejected counter.
    public bool Add(in FrameSample sample)
    {
        if (!sample.Valid)
        {
            Rejected++;
            return false;
        }

        _ring[_head] = sample;
        _head = (_head + 1) % Capacity;
        if (_count < Capacity) _count++;
        Accepted++;

        Stats = Summarize();
        Candidate = Classify(Stats, _thresholds);
        Publish(Candidate);
        return true;
    }

    // Nearest-rank percentile of the total frame time over the window; NaN while the window is empty.
    public float TotalPercentile(float fraction)
    {
        if (_count == 0) return float.NaN;
        for (int i = 0; i < _count; i++) _scratch[i] = _ring[i].TotalMs;
        for (int i = 1; i < _count; i++)
        {
            float v = _scratch[i];
            int j = i - 1;
            while (j >= 0 && _scratch[j] > v)
            {
                _scratch[j + 1] = _scratch[j];
                j--;
            }
            _scratch[j + 1] = v;
        }
        int rank = (int)Math.Ceiling(Math.Min(Math.Max(fraction, 0f), 1f) * _count);
        return _scratch[Math.Max(rank, 1) - 1];
    }

    public static FrameBottleneck Classify(in FrameWindowStats s, in BottleneckThresholds t)
    {
        if (s.Count < t.MinSamples || !(s.MeanTotalMs > 0f)) return FrameBottleneck.Unknown;

        float total = s.MeanTotalMs;
        bool gpu = s.GpuCount >= s.Count * t.Coverage;
        bool render = s.RenderCount >= s.Count * t.Coverage;
        float main = s.MeanMainMs / total;
        float renderShare = render ? s.MeanRenderMs / total : 0f;
        float gpuShare = gpu ? s.MeanGpuMs / total : 0f;

        float best = Math.Max(main, Math.Max(renderShare, gpuShare));
        if (best < t.Busy)
        {
            // Nothing is saturated, so the frame waits. Without a GPU reading the wait on the GPU and the wait on the
            // presentation interval look the same; that is not guessed.
            if (!gpu) return FrameBottleneck.Unknown;
            return s.MeanMainWaitMs / total >= t.WaitShare ? FrameBottleneck.FrameLimited : FrameBottleneck.Unknown;
        }

        FrameBottleneck lead = best == main ? FrameBottleneck.CpuMain : best == renderShare ? FrameBottleneck.CpuRender : FrameBottleneck.Gpu;
        int close = 0;
        if (main >= t.Busy && best - main < t.MixedMargin) close++;
        if (renderShare >= t.Busy && best - renderShare < t.MixedMargin) close++;
        if (gpuShare >= t.Busy && best - gpuShare < t.MixedMargin) close++;
        return close > 1 ? FrameBottleneck.Mixed : lead;
    }

    private bool Covered(int readings) => _count > 0 && readings >= _count * _thresholds.Coverage;

    private FrameWindowStats Summarize()
    {
        double total = 0d, main = 0d, render = 0d, gpu = 0d, wait = 0d;
        int renderCount = 0, gpuCount = 0;
        for (int i = 0; i < _count; i++)
        {
            ref readonly var s = ref _ring[i];
            total += s.TotalMs;
            main += s.MainMs;
            wait += s.MainWaitMs;
            if (s.HasRender)
            {
                render += s.RenderMs;
                renderCount++;
            }
            if (s.HasGpu)
            {
                gpu += s.GpuMs;
                gpuCount++;
            }
        }
        return new FrameWindowStats(_count, renderCount, gpuCount, (float)(total / _count), (float)(main / _count),
            renderCount > 0 ? (float)(render / renderCount) : 0f, gpuCount > 0 ? (float)(gpu / gpuCount) : 0f, (float)(wait / _count));
    }

    // One noisy frame never moves the published state: a different candidate must repeat ConfirmAfter times in a row.
    private void Publish(FrameBottleneck candidate)
    {
        if (candidate == Current)
        {
            _pending = candidate;
            _pendingRuns = 0;
            return;
        }
        if (candidate != _pending)
        {
            _pending = candidate;
            _pendingRuns = 1;
        }
        else _pendingRuns++;

        if (_pendingRuns < _thresholds.ConfirmAfter) return;
        Current = candidate;
        _pendingRuns = 0;
    }
}
