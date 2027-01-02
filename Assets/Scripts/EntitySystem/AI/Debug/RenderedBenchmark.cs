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
    private string _visMode;
    private string _visScenario;
    private double _warmup = 30d;
    private bool _started;
    private bool _prevDiagEnabled;

    private void Start()
    {
        _manager = GetComponent<EntityManager>();
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-benchRenderOut") _report = args[i + 1];
            else if (args[i] == "-benchVisMode") _visMode = args[i + 1];
            else if (args[i] == "-benchVisScenario") _visScenario = args[i + 1];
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
        if (!string.IsNullOrEmpty(_visMode) && ServiceLocator.Services.TryGet(out GlobalSettingsController gfxController))
            gfxController.Graphics.SetVisibilityMode(_visMode);
        _prevDiagEnabled = VisibilityDiagnostics.Enabled;
        VisibilityDiagnostics.Enabled = true;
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
        VisibilityDiagnostics.Enabled = _prevDiagEnabled;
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
        sb.Append("  \"rejected_samples\": ").Append(analyzer.Rejected).Append(",\n");
        AppendVisibility(sb, _visMode, _visScenario, _comparison.NativeGpuMs, _comparison.NativeTotalMs);
        sb.Append("}\n");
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

    private static void AppendVisibility(StringBuilder sb, string visMode, string visScenario, double gpuMs, double totalMs)
    {
        sb.Append("  \"visibility\": {\n");
        sb.Append("    \"mode\": \"").Append(Escape(visMode ?? "preset")).Append("\",\n");
        sb.Append("    \"scenario\": \"").Append(Escape(visScenario ?? "default")).Append("\",\n");
        sb.Append("    \"current_revision\": ").Append(VisibilityRuntime.Revision).Append(",\n");
        if (!VisibilityDiagnostics.TryGetCurrentSnapshot(out var v))
        {
            sb.Append("    \"pending\": true\n  }\n");
            return;
        }
        sb.Append("    \"pending\": false,\n");
        sb.Append("    \"frame\": ").Append(v.Frame).Append(",\n");
        sb.Append("    \"sample_revision\": ").Append(v.ConfigRevision).Append(",\n");
        sb.Append("    \"horizon_revision\": ").Append(v.HorizonRevision).Append(",\n");
        sb.Append("    \"horizon_configured_rings\": ").Append(VisibilityRuntime.Config.HorizonRings).Append(",\n");
        sb.Append("    \"horizon_sampled_rings\": ").Append(v.HorizonSampledRings).Append(",\n");
        sb.Append("    \"horizon_sample_budget\": ").Append(VisibilityRuntime.Config.HorizonMaxSamplesPerRebuild).Append(",\n");
        sb.Append("    \"horizon_samples_used\": ").Append(v.HorizonSamples).Append(",\n");
        sb.Append("    \"live_leaves\": ").Append(v.LiveLeaves).Append(",\n");
        sb.Append("    \"submitted_leaves\": ").Append(v.SubmittedLeaves).Append(",\n");
        sb.Append("    \"far_source_instances\": ").Append(v.FarSourceInstances).Append(",\n");
        sb.Append("    \"counts_estimated\": ").Append(v.CountsAreEstimated ? "true" : "false").Append(",\n");
        sb.Append("    \"gpu_timing_measured\": ").Append(v.IsGpuTimingMeasured ? "true" : "false").Append(",\n");
        sb.Append("    \"candidate_terrain_blocks\": ").Append(v.CandidateTerrainBlocks).Append(",\n");
        sb.Append("    \"visible_terrain_blocks\": ").Append(v.VisibleTerrainBlocks).Append(",\n");
        sb.Append("    \"frustum_rejected_terrain_blocks\": ").Append(v.FrustumRejectedTerrainBlocks).Append(",\n");
        sb.Append("    \"shadow_only_terrain_blocks\": ").Append(v.ShadowOnlyTerrainBlocks).Append(",\n");
        sb.Append("    \"candidate_clusters\": ").Append(v.CandidateClusters).Append(",\n");
        sb.Append("    \"visible_clusters\": ").Append(v.VisibleClusters).Append(",\n");
        sb.Append("    \"intersecting_clusters\": ").Append(v.IntersectingClusters).Append(",\n");
        sb.Append("    \"frustum_rejected_clusters\": ").Append(v.FrustumRejectedClusters).Append(",\n");
        sb.Append("    \"terrain_occluded_clusters\": ").Append(v.OccludedClusters).Append(",\n");
        sb.Append("    \"projected_rejected_clusters\": ").Append(v.ProjectedRejectedClusters).Append(",\n");
        sb.Append("    \"uncertain_retained_clusters\": ").Append(v.UncertainRetainedClusters).Append(",\n");
        sb.Append("    \"candidate_far_instances\": ").Append(v.CandidateFarInstances).Append(",\n");
        sb.Append("    \"submitted_far_instances\": ").Append(v.FarGpuCullingActive ? "null" : v.SubmittedFarInstances.ToString(Invariant)).Append(",\n");
        sb.Append("    \"shadow_casting_far_instances\": ").Append(v.ShadowCastingFarInstances).Append(",\n");
        sb.Append("    \"shadow_only_far_instances\": ").Append(v.ShadowOnlyFarInstances).Append(",\n");
        sb.Append("    \"far_gpu_culling_active\": ").Append(v.FarGpuCullingActive ? "true" : "false").Append(",\n");
        sb.Append("    \"far_draw_calls\": ").Append(v.FarDrawCalls).Append(",\n");
        sb.Append("    \"far_estimated_triangles\": ").Append(v.FarGpuCullingActive ? "null" : v.FarEstimatedTriangles.ToString(Invariant)).Append(",\n");
        sb.Append("    \"far_estimated_vertices\": ").Append(v.FarGpuCullingActive ? "null" : v.FarEstimatedVertices.ToString(Invariant)).Append(",\n");
        sb.Append("    \"far_buffer_capacity\": ").Append(v.FarBufferCapacity).Append(",\n");
        sb.Append("    \"far_buffer_used\": ").Append(v.FarBufferUsed).Append(",\n");
        sb.Append("    \"candidate_grass_blocks\": ").Append(v.CandidateGrassBlocks).Append(",\n");
        sb.Append("    \"visible_grass_blocks\": ").Append(v.VisibleGrassBlocks).Append(",\n");
        sb.Append("    \"frustum_rejected_grass_blocks\": ").Append(v.FrustumRejectedGrassBlocks).Append(",\n");
        sb.Append("    \"occluded_grass_blocks\": ").Append(v.OccludedGrassBlocks).Append(",\n");
        sb.Append("    \"submitted_grass_instances_estimated\": ").Append(v.SubmittedGrassInstancesEstimated).Append(",\n");
        sb.Append("    \"grass_draw_calls\": ").Append(v.GrassDrawCalls).Append(",\n");
        sb.Append("    \"grass_buffer_capacity\": ").Append(v.GrassBufferCapacity).Append(",\n");
        sb.Append("    \"grass_buffer_used\": ").Append(v.GrassBufferUsed).Append(",\n");
        sb.Append("    \"candidate_agents\": ").Append(v.CandidateAgents).Append(",\n");
        sb.Append("    \"visible_agent_bodies\": ").Append(v.VisibleAgentBodies).Append(",\n");
        sb.Append("    \"frustum_rejected_agents\": ").Append(v.FrustumRejectedAgents).Append(",\n");
        sb.Append("    \"occluded_agents\": ").Append(v.OccludedAgents).Append(",\n");
        sb.Append("    \"visible_agent_labels\": ").Append(v.VisibleAgentLabels).Append(",\n");
        sb.Append("    \"active_visual_animations\": ").Append(v.ActiveVisualAnimations).Append(",\n");
        sb.Append("    \"shadow_only_agent_bodies\": ").Append(v.ShadowOnlyAgentBodies).Append(",\n");
        sb.Append("    \"candidate_biosphere_chunks\": ").Append(v.CandidateBiosphereChunks).Append(",\n");
        sb.Append("    \"visible_biosphere_chunks\": ").Append(v.VisibleBiosphereChunks).Append(",\n");
        sb.Append("    \"submitted_biosphere_instances\": ").Append(v.SubmittedBiosphereInstances).Append(",\n");
        sb.Append("    \"biosphere_draw_calls\": ").Append(v.BiosphereDrawCalls).Append(",\n");
        sb.Append("    \"biosphere_buffer_capacity\": ").Append(v.BiosphereBufferCapacity).Append(",\n");
        sb.Append("    \"biosphere_buffer_used\": ").Append(v.BiosphereBufferUsed).Append(",\n");
        sb.Append("    \"candidate_critters\": ").Append(v.CandidateCritters).Append(",\n");
        sb.Append("    \"visible_critters\": ").Append(v.VisibleCritters).Append(",\n");
        sb.Append("    \"critter_draw_calls\": ").Append(v.CritterDrawCalls).Append(",\n");
        sb.Append("    \"total_draw_calls\": ").Append(v.TotalDrawCalls).Append(",\n");
        sb.Append("    \"cpu_far_grass_agent_ms\": ").Append(Num(v.CpuVisibilityMs)).Append(",\n");
        sb.Append("    \"cpu_far_update_draw_ms\": ").Append(Num(v.CpuFarPrepMs)).Append(",\n");
        sb.Append("    \"cpu_grass_update_draw_ms\": ").Append(Num(v.CpuGrassPrepMs)).Append(",\n");
        sb.Append("    \"cpu_agent_cull_ms\": ").Append(Num(v.CpuAgentCullMs)).Append(",\n");
        sb.Append("    \"cpu_horizon_build_ms\": ").Append(Num(v.CpuHorizonMs)).Append(",\n");
        sb.Append("    \"gpu_cull_ms\": ").Append(Num(v.GpuCullMs)).Append(",\n");
        sb.Append("    \"gpu_render_ms\": ").Append(Num(v.GpuRenderMs)).Append(",\n");
        sb.Append("    \"hiz_worth_evaluating\": ").Append(VisibilityBenchmarkScenarios.ShouldEvaluateHiZ(in v, gpuMs, totalMs) ? "true" : "false").Append('\n');
        sb.Append("  }\n");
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
