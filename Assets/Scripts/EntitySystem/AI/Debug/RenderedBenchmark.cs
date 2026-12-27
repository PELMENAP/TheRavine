#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using TheRavine.Base;
using UnityEngine;

// Attached only by the editor's rendered benchmark runner, before entering Play Mode.
public sealed class RenderedBenchmark : MonoBehaviour
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private readonly FrameBottleneckClassifier _classifier = new();
    private readonly RenderScaleComparison _comparison = new();
    private EntityManager _manager;
    private string _report;
    private double _warmup = 30d;
    private bool _started;

    private void Start()
    {
        _manager = GetComponent<EntityManager>();
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-benchRenderOut") _report = args[i + 1];
            else if (args[i] == "-benchRenderWarmup" &&
                     double.TryParse(args[i + 1], NumberStyles.Float, Invariant, out double warm) && warm >= 0d)
                _warmup = warm;
        }
        if (string.IsNullOrEmpty(_report) || Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice ||
            !Debug.isDebugBuild || !WorldAuthority.IsSoloAuthority)
        {
            enabled = false;
            return;
        }
        _classifier.Sink = _comparison;
        _classifier.Enabled = true;
        SchedulingCounters.Observed = true;
    }

    private void Update()
    {
        double now = Time.unscaledTimeAsDouble;
        _classifier.Poll();
        _comparison.Advance(now);
        if (!_started && now >= _warmup && ServiceLocator.Services.TryGet(out GlobalSettingsController controller))
            _started = _comparison.Begin(controller.Graphics, now);

        if (_comparison.Current == RenderScaleComparison.Phase.Failed)
            Debug.LogError("Rendered benchmark: " + _comparison.FailureReason);
        else if (_comparison.Current != RenderScaleComparison.Phase.Done) return;
        else if (!TryWriteReport(_report, _manager)) Debug.LogError("Could not write rendered benchmark");
        enabled = false;
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private void OnDisable()
    {
        _classifier.Enabled = false;
        SchedulingCounters.Observed = false;
        _comparison.Cancel();
    }

    // The result of a finished comparison as JSON, for rendered benchmark runs. False without a finished run.
    public bool TryWriteReport(string path, EntityManager manager)
    {
        if (_comparison.Current != RenderScaleComparison.Phase.Done) return false;
        var analyzer = _classifier.Analyzer;
        var stats = analyzer.Stats;
        var sb = new StringBuilder(1024);
        sb.Append("{\n  \"schema\": 1,\n  \"kind\": \"rendered\",\n  \"meta\": {\n");
        Field(sb, "unity_version", Application.unityVersion, true);
        Field(sb, "os", SystemInfo.operatingSystem, true);
        Field(sb, "cpu", SystemInfo.processorModel, true);
        Field(sb, "gpu", SystemInfo.graphicsDeviceName, true);
        Field(sb, "graphics_api", SystemInfo.graphicsDeviceType.ToString(), true);
        Field(sb, "resolution", Screen.width + "x" + Screen.height, true);
        Field(sb, "development_build", Debug.isDebugBuild ? "true" : "false", false);
        Field(sb, "editor", Application.isEditor ? "true" : "false", false);
#if ENABLE_IL2CPP
        Field(sb, "scripting_backend", "IL2CPP", true);
#else
        Field(sb, "scripting_backend", "Mono", true);
#endif
        Field(sb, "frame_timing_state", _classifier.State.ToString(), true);
        Field(sb, "population", manager != null ? manager.AgentCount.ToString(Invariant) : "null", false);
        Field(sb, "active_agents", SchedulingCounters.LastActive.ToString(Invariant), false);
        Field(sb, "rows_instinct", SchedulingCounters.LastInstinctRows.ToString(Invariant), false);
        Field(sb, "rows_utility", SchedulingCounters.LastUtilityRows.ToString(Invariant), false);
        Field(sb, "rows_survey", SchedulingCounters.LastSurveyRows.ToString(Invariant), false);
        Field(sb, "mono_heap_bytes", GC.GetTotalMemory(false).ToString(Invariant), false);
        Field(sb, "total_allocated_bytes", UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong().ToString(Invariant), false);
        sb.Append("  },\n  \"runs\": [\n");
        Run(sb, "native", RenderScaleComparison.NativeScale, false, _comparison.NativeSamples, _comparison.NativeTotalMs, _comparison.NativeGpuMs, true);
        Run(sb, "reduced", RenderScaleComparison.ReducedScale, true, _comparison.ReducedSamples, _comparison.ReducedTotalMs, _comparison.ReducedGpuMs, false);
        sb.Append("  ],\n");
        sb.Append("  \"gpu_compared\": ").Append(_comparison.GpuCompared ? "true" : "false").Append(",\n");
        sb.Append("  \"verdict\": \"").Append(_comparison.Result).Append("\",\n");
        sb.Append("  \"bottleneck\": \"").Append(analyzer.Current).Append("\",\n");
        sb.Append("  \"window_frames\": ").Append(stats.Count).Append(",\n");
        sb.Append("  \"rejected_samples\": ").Append(analyzer.Rejected).Append("\n}\n");
        try
        {
            File.WriteAllText(path, sb.ToString());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Run(StringBuilder sb, string name, float scale, bool reduced, int samples, double total, double gpu, bool comma)
    {
        sb.Append("    {\"name\": \"").Append(name).Append("\", \"render_scale\": ").Append(scale.ToString("0.00", Invariant));
        sb.Append(", \"samples\": ").Append(samples);
        sb.Append(", \"frame_ms_mean\": ").Append(Num(total));
        sb.Append(", \"frame_ms_p50\": ").Append(Num(_comparison.TotalPercentile(reduced, 0.5)));
        sb.Append(", \"frame_ms_p95\": ").Append(Num(_comparison.TotalPercentile(reduced, 0.95)));
        sb.Append(", \"frame_ms_p99\": ").Append(Num(_comparison.TotalPercentile(reduced, 0.99)));
        sb.Append(", \"gpu_ms_mean\": ").Append(Num(gpu)).Append(comma ? "},\n" : "}\n");
    }

    // A missing measurement is null, never zero.
    private static string Num(double value)
        => double.IsNaN(value) || double.IsInfinity(value) ? "null" : value.ToString("0.####", Invariant);

    private static void Field(StringBuilder sb, string key, string value, bool quote)
    {
        sb.Append("    \"").Append(key).Append("\": ");
        if (quote) sb.Append('"').Append(Escape(value)).Append('"');
        else sb.Append(value);
        sb.Append(key == "total_allocated_bytes" ? "\n" : ",\n");
    }

    private static string Escape(string text)
        => text == null ? "" : text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
}
#endif
