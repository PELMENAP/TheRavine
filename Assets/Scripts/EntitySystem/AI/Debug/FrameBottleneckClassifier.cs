using UnityEngine;
using UnityEngine.Rendering;

// Reads FrameTimingManager into a FrameBottleneckAnalyzer. Off until Enabled; the FrameTiming buffer is created once and
// Poll allocates nothing. Needs Frame Timing Stats in the player (development builds, see FrameTimingBuildSetup) and a
// graphics device; elsewhere it reports Unsupported and everything else keeps working.
public sealed class FrameBottleneckClassifier
{
    public enum Availability : byte { Disabled, Unsupported, Warming, Active }

    // Frames asked from the manager per poll. The manager holds a frame back for a few frames until its GPU time is
    // known, so a poll returns older frames and sometimes none; frames already seen are skipped by their timestamp.
    private const uint Request = 8;

    private readonly FrameTiming[] _buffer = new FrameTiming[Request];
    private readonly FrameBottleneckAnalyzer _analyzer;
    private ulong _lastStamp;
    private bool _enabled;

    public FrameBottleneckClassifier() : this(new FrameBottleneckAnalyzer()) { }

    public FrameBottleneckClassifier(FrameBottleneckAnalyzer analyzer) => _analyzer = analyzer;

    public FrameBottleneckAnalyzer Analyzer => _analyzer;
    // Receives every accepted sample, for the render-scale comparison.
    public RenderScaleComparison Sink { get; set; }
    public Availability State { get; private set; } = Availability.Disabled;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _analyzer.Reset();
            _lastStamp = 0;
            State = value ? Availability.Warming : Availability.Disabled;
        }
    }

    // One call per frame. Returns the number of samples ingested.
    public int Poll()
    {
        if (!_enabled) return 0;
        if (!Supported())
        {
            State = Availability.Unsupported;
            return 0;
        }

        FrameTimingManager.CaptureFrameTimings();
        uint count = FrameTimingManager.GetLatestTimings(Request, _buffer);
        if (count == 0)
        {
            if (State != Availability.Active) State = Availability.Warming;
            return 0;
        }

        int ingested = 0;
        ulong newest = _lastStamp;
        bool stamped = false;
        for (int i = 0; i < count; i++)
        {
            ulong stamp = _buffer[i].cpuTimeFrameComplete;
            if (stamp == 0UL) continue;
            stamped = true;
            if (stamp <= _lastStamp) continue;
            if (stamp > newest) newest = stamp;
            if (Ingest(_buffer[i])) ingested++;
        }
        // No timestamps on this platform: only the newest frame can be told apart from the previous poll, by position.
        if (!stamped && Ingest(_buffer[0])) ingested++;
        _lastStamp = newest;

        State = Availability.Active;
        return ingested;
    }

    private bool Ingest(in FrameTiming timing)
    {
        var sample = ToSample(timing);
        if (!_analyzer.Add(sample)) return false;
        Sink?.Feed(sample);
        return true;
    }

    public static FrameSample ToSample(in FrameTiming t) => FrameSample.Create(t.cpuFrameTime,
        t.cpuMainThreadFrameTime, t.cpuMainThreadPresentWaitTime, t.cpuRenderThreadFrameTime, t.cpuRenderThreadPresentWaitTime, t.gpuFrameTime);

    private static bool Supported()
        => !Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && FrameTimingManager.IsFeatureEnabled();
}
