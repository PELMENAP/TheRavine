#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using TheRavine.Base;
using UnityEngine;

// The compact performance window of SimulationDebugDashboard. Nothing runs while it is hidden: no frame-timing poll, no
// scheduling observation, no strings. Shown, it polls every frame and rebuilds its texts a few times a second.
public sealed class PerfDiagnosticsPanel : IDisposable
{
    private const double RefreshSeconds = 0.5d;
    private const int Rows = 11;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly FrameBottleneckClassifier _classifier = new();
    private readonly RenderScaleComparison _comparison = new();
    private readonly string[] _values = new string[Rows];
    private static readonly string[] Labels =
    {
        "Bottleneck", "Frame mean", "Frame P50/P95/P99", "Main CPU", "Render CPU", "GPU",
        "Agents", "Active in batch", "Rows inst/util/survey", "Render scale", "Scale 1.0 vs 0.5",
    };

    private double _nextRefresh;
    private bool _visible;
    private GUIStyle _label;
    private GUIStyle _value;
    private Rect _rect = new(0f, 10f, 360f, 0f);

    public PerfDiagnosticsPanel() => _classifier.Sink = _comparison;

    public bool Visible => _visible;
    public FrameBottleneckClassifier Classifier => _classifier;
    public RenderScaleComparison Comparison => _comparison;

    // Frame timing and graphics changes only exist with a window and a device.
    public static bool CanRun => !Application.isBatchMode && GraphicsDeviceAvailability.HasDevice;

    public void SetVisible(bool value)
    {
        value &= CanRun;
        if (_visible == value) return;
        _visible = value;
        _classifier.Enabled = value;
        SchedulingCounters.Observed = value;
        _nextRefresh = 0d;
        if (!value) _comparison.Cancel();
    }

    // Once per frame, by the owner, only while it wants the panel.
    public void Update(EntityManager manager, double unscaledNow)
    {
        if (!_visible) return;
        _classifier.Poll();
        _comparison.Advance(unscaledNow);
        if (unscaledNow < _nextRefresh) return;

        _nextRefresh = unscaledNow + RefreshSeconds;
        Refresh(manager);
    }

    public bool StartComparison(double unscaledNow)
        => _visible && ServiceLocator.Services.TryGet(out GlobalSettingsController controller) &&
           _comparison.Begin(controller.Graphics, unscaledNow);

    public void Draw()
    {
        if (!_visible) return;
        _label ??= new GUIStyle(GUI.skin.label) { fontSize = 11, normal = { textColor = new Color(0.75f, 0.85f, 1f) } };
        _value ??= new GUIStyle(GUI.skin.label) { fontSize = 11, normal = { textColor = Color.white } };

        _rect.x = Mathf.Max(0f, Screen.width - _rect.width - 10f);
        _rect.height = 28f + Rows * 16f + 52f;
        _rect = GUI.Window(0x9a11, _rect, DrawWindow, "Performance (hint, not a profiler capture)");
    }

    public void Dispose() => SetVisible(false);

    private void DrawWindow(int id)
    {
        float y = 22f;
        for (int i = 0; i < Rows; i++)
        {
            GUI.Label(new Rect(8f, y, 130f, 16f), Labels[i], _label);
            GUI.Label(new Rect(140f, y, _rect.width - 148f, 16f), _values[i] ?? "", _value);
            y += 16f;
        }

        y += 4f;
        if (_comparison.Running)
        {
            if (GUI.Button(new Rect(8f, y, _rect.width - 16f, 20f), "Cancel comparison")) _comparison.Cancel();
        }
        else if (GUI.Button(new Rect(8f, y, _rect.width - 16f, 20f), "Compare render scale 1.0 / 0.5"))
            StartComparison(Time.unscaledTimeAsDouble);
        GUI.DragWindow(new Rect(0f, 0f, _rect.width, 20f));
    }

    private void Refresh(EntityManager manager)
    {
        var analyzer = _classifier.Analyzer;
        var stats = analyzer.Stats;
        var sb = new StringBuilder(64);

        sb.Append(analyzer.Current).Append(" (").Append(_classifier.State).Append(", ").Append(stats.Count).Append(" frames");
        if (analyzer.Candidate != analyzer.Current) sb.Append(", leaning ").Append(analyzer.Candidate);
        _values[0] = sb.Append(')').ToString();

        bool any = stats.Count > 0;
        _values[1] = any ? Ms(stats.MeanTotalMs) : "n/a";
        _values[2] = any ? $"{Ms(analyzer.TotalPercentile(0.5f))} / {Ms(analyzer.TotalPercentile(0.95f))} / {Ms(analyzer.TotalPercentile(0.99f))}" : "n/a";
        _values[3] = any ? $"{Ms(stats.MeanMainMs)} (wait {Ms(stats.MeanMainWaitMs)} excluded)" : "n/a";
        _values[4] = analyzer.RenderThreadAvailable ? Ms(stats.MeanRenderMs) : "n/a";
        _values[5] = analyzer.GpuAvailable ? Ms(stats.MeanGpuMs) : "n/a (not reported)";

        _values[6] = manager != null ? manager.AgentCount.ToString(Invariant) : "n/a";
        int active = SchedulingCounters.LastActive;
        _values[7] = active.ToString(Invariant);
        _values[8] = $"{SchedulingCounters.LastInstinctRows} / {SchedulingCounters.LastUtilityRows} / {SchedulingCounters.LastSurveyRows}" +
                     (SchedulingCounters.LastDense ? " dense" : " sparse");
        _values[9] = RenderScaleText();
        _values[10] = ComparisonText();
    }

    private string RenderScaleText()
    {
        if (!ServiceLocator.Services.TryGet(out GlobalSettingsController controller)) return "n/a";
        return controller.Graphics.Current.ToString("0.00", Invariant);
    }

    private string ComparisonText()
    {
        switch (_comparison.Current)
        {
            case RenderScaleComparison.Phase.Idle: return "not run";
            case RenderScaleComparison.Phase.Failed: return "failed: " + _comparison.FailureReason;
            case RenderScaleComparison.Phase.Done:
                string gpu = _comparison.GpuCompared
                    ? $" GPU {Ms(_comparison.NativeGpuMs)} -> {Ms(_comparison.ReducedGpuMs)}"
                    : " GPU not reported";
                return $"{_comparison.Result}: frame {Ms(_comparison.NativeTotalMs)} -> {Ms(_comparison.ReducedTotalMs)},{gpu}";
            default: return "measuring " + _comparison.Current;
        }
    }

    private static string Ms(double value) => double.IsNaN(value) || double.IsInfinity(value)
        ? "n/a" : value.ToString("0.00", Invariant) + " ms";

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
