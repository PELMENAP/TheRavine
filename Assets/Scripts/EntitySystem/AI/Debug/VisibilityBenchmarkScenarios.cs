using TheRavine.Base;

// Reproducible comparative benchmark scenarios for visibility culling (Item 12).
// Pure metadata table: does not alter simulation, world generation, or randomness.
public readonly struct VisibilityBenchmarkScenario
{
    public readonly string Id;
    public readonly string Description;
    public readonly string PrimaryMetric;
    public readonly string[] CompareModes;

    public VisibilityBenchmarkScenario(string id, string description, string primaryMetric, params string[] compareModes)
    {
        Id = id;
        Description = description;
        PrimaryMetric = primaryMetric;
        CompareModes = compareModes;
    }
}

public static class VisibilityBenchmarkScenarios
{
    public static readonly VisibilityBenchmarkScenario[] All =
    {
        new("dense_forest_ground", "Dense forest viewed from ground level", "FarSourceInstances, SubmittedFarInstances, FarDrawCalls, GpuRenderMs", "baseline", "no_spatial", "no_gpu", "preset"),
        new("open_terrain", "Open terrain with minimal occlusion", "CpuVisibilityMs, GpuRenderMs", "baseline", "no_horizon", "preset"),
        new("deep_ravine", "Deep ravine surrounded by high terrain walls", "OccludedClusters, OccludedGrassBlocks, GpuRenderMs", "no_horizon", "preset"),
        new("above_ridge", "Camera positioned above a mountain ridge", "VisibleClusters, FrustumRejectedClusters, CpuHorizonMs", "baseline", "no_horizon", "preset"),
        new("developed_colony", "Developed colony with many buildings and agents", "VisibleAgentBodies, FarSourceInstances, SubmittedFarInstances, DrawCalls", "baseline", "no_agent3d", "no_proj", "preset"),
        new("dense_vegetation_wind", "Dense vegetation during wind and weather", "SubmittedGrassInstancesEstimated, GrassDrawCalls", "baseline", "no_frustum", "preset"),
        new("large_agents", "Large agent populations", "CpuAgentCullMs, VisibleAgentBodies, VisibleAgentLabels, ActiveVisualAnimations", "baseline", "no_agent3d", "preset"),
        new("rapid_rotation", "Rapid camera rotation across sectors", "FrameMsP95, FarBufferUsed, CpuVisibilityMs", "baseline", "no_gpu", "preset"),
        new("chunk_boundaries", "Rapid movement across chunk boundaries", "FrameMsP95, ManagedAllocBytes, CpuFarPrepMs", "baseline", "preset"),
        new("camera_teleport", "Camera teleportation invalidating horizon and history", "FrameMsMax, CpuHorizonMs, VisibleClusters", "no_horizon", "preset"),
        new("daylight_low_sun", "Daylight changes and low sun angles", "ShadowCastingFarInstances, ShadowOnlyFarInstances, ShadowOnlyTerrainBlocks", "baseline", "preset"),
        new("profile_switching", "Repeated Low/Medium/High/Ultra graphics profile switching", "ManagedAllocBytes, TotalAllocatedBytes, FarBufferCapacity", "preset")
    };

    // Evaluates whether captured diagnostics justify investing in a separate Hi-Z depth-pyramid pass.
    // Hi-Z is only worth its extra GPU depth-copy/mip-build cost when GPU time dominates, frustum culling leaves
    // heavy overdraw/submitted instances, and terrain horizon occlusion alone still leaves substantial hidden geometry.
    public static bool ShouldEvaluateHiZ(in VisibilityFrameStats stats, double gpuFrameMs, double cpuFrameMs,
        double minGpuMs = 8.0, double minGpuShare = 0.7, int minSubmittedFar = 4096)
    {
        if (!stats.IsGpuTimingMeasured || double.IsNaN(gpuFrameMs) || !(cpuFrameMs > 0d)) return false;
        if (gpuFrameMs < minGpuMs) return false;
        if (gpuFrameMs / cpuFrameMs < minGpuShare) return false;
        return !stats.FarGpuCullingActive && stats.SubmittedFarInstances >= minSubmittedFar;
    }
}
