using System;
using Unity.Profiling;
using UnityEngine;

namespace TheRavine.Base
{
    public struct VisibilityFrameStats
    {
        public int Frame;
        public int ConfigRevision;
        public int HorizonRevision;
        public int HorizonSampledRings;
        public int HorizonSamples;
        public int LiveLeaves;
        public int SubmittedLeaves;
        public int FarSourceInstances;
        public int CandidateTerrainBlocks;
        public int VisibleTerrainBlocks;
        public int ShadowOnlyTerrainBlocks;
        public int FrustumRejectedTerrainBlocks;
        public int OccludedTerrainBlocks;

        public int CandidateClusters;
        public int VisibleClusters;
        public int IntersectingClusters;
        public int FrustumRejectedClusters;
        public int OccludedClusters;
        public int ProjectedRejectedClusters;
        public int UncertainRetainedClusters;

        public int NearMeshes;
        public int HiddenNearMeshes;
        public int MeshFallbacks;
        public Unity.Mathematics.int4 FarRingCandidates;
        public Unity.Mathematics.int4 FarRingRetained;
        public int CandidateFarInstances;
        public int SubmittedFarInstances; // Visual instances only. GPU output is unmeasured (-1).
        public int ProjectedRejectedFarInstances;
        public int ShadowCastingFarInstances;
        public int ShadowOnlyFarInstances;
        public int FarDrawCalls;
        public long FarEstimatedTriangles;
        public long FarEstimatedVertices;
        public int FarBufferCapacity;
        public int FarBufferUsed;
        public bool FarGpuCullingActive;

        public int CandidateGrassBlocks;
        public int VisibleGrassBlocks;
        public int FrustumRejectedGrassBlocks;
        public int OccludedGrassBlocks;
        public long SubmittedGrassInstancesEstimated;
        public int GrassDrawCalls;
        public int GrassBufferCapacity;
        public int GrassBufferUsed;

        public int CandidateAgents;
        public int VisibleAgentBodies;
        public int FrustumRejectedAgents;
        public int OccludedAgents;
        public int VisibleAgentLabels;
        public int ActiveVisualAnimations;
        public int ShadowOnlyAgentBodies;

        public int CandidateBiosphereChunks;
        public int VisibleBiosphereChunks;
        public int SubmittedBiosphereInstances;
        public int BiosphereDrawCalls;
        public int BiosphereBufferCapacity;
        public int BiosphereBufferUsed;

        public int CandidateCritters;
        public int VisibleCritters;
        public int SubmittedCritterInstances;
        public int CritterDrawCalls;

        public int TotalDrawCalls => FarDrawCalls + GrassDrawCalls + BiosphereDrawCalls + CritterDrawCalls;

        public double CpuVisibilityMs; // Far and grass updates including submission, plus agent culling.
        public double CpuFarPrepMs;
        public double CpuGrassPrepMs;
        public double CpuAgentCullMs;
        public double CpuHorizonMs;
        public double GpuCullMs;
        public double GpuRenderMs;
        public long ManagedAllocBytes;

        public bool IsGpuTimingMeasured;
        public bool CountsAreEstimated;

        public static VisibilityFrameStats Empty() => new()
        {
            Frame = -1,
            GpuCullMs = double.NaN,
            GpuRenderMs = double.NaN,
            CountsAreEstimated = true
        };
    }

    public static class VisibilityDiagnostics
    {
        public const int HistoryCapacity = 256;

        public static readonly ProfilerMarker HorizonBuildMarker = new("Visibility.HorizonBuild");
        public static readonly ProfilerMarker NearCullMarker = new("Visibility.NearCull");
        public static readonly ProfilerMarker FarCullMarker = new("Visibility.FarCull");
        public static readonly ProfilerMarker FarGpuCullMarker = new("Visibility.FarGpuCull");
        public static readonly ProfilerMarker GrassCullMarker = new("Visibility.GrassCull");
        public static readonly ProfilerMarker AgentCullMarker = new("Visibility.AgentCull");
        public static readonly ProfilerMarker BiosphereCullMarker = new("Visibility.BiosphereCull");
        public static readonly ProfilerMarker CritterCullMarker = new("Visibility.CritterCull");

        private static bool enabled;
        public static bool Enabled
        {
            get => enabled;
            set
            {
                if (enabled == value) return;
                enabled = value;
                lastFrame = -1;
                LastSnapshot = VisibilityFrameStats.Empty();
            }
        }

        public static bool TryGetCurrentSnapshot(out VisibilityFrameStats stats)
        {
            stats = LastSnapshot;
            return Enabled && stats.Frame >= 0 && stats.ConfigRevision == VisibilityRuntime.Revision;
        }
        public static VisibilityFrameStats Current = VisibilityFrameStats.Empty();
        public static VisibilityFrameStats LastSnapshot = VisibilityFrameStats.Empty();

        private static readonly VisibilityFrameStats[] History = new VisibilityFrameStats[HistoryCapacity];
        private static int historyHead;
        private static int historyCount;
        private static int lastFrame = -1;
        private static readonly FrameTiming[] TimingBuffer = new FrameTiming[4];

        public static int HistoryCount => historyCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            Enabled = false;
            Current = VisibilityFrameStats.Empty();
            LastSnapshot = VisibilityFrameStats.Empty();
            Array.Clear(History, 0, History.Length);
            historyHead = 0;
            historyCount = 0;
            lastFrame = -1;
        }

        // Idempotent per frame: the first participating system rolls the previous frame's snapshot cleanly.
        public static void EnsureFrame(int frame)
        {
            if (!Enabled || frame == lastFrame) return;
            if (lastFrame >= 0) EndFrame();
            lastFrame = frame;
            Current = VisibilityFrameStats.Empty();
            Current.Frame = frame;
            Current.ConfigRevision = VisibilityRuntime.Revision;
        }

        public static void EndFrame()
        {
            if (!Enabled || lastFrame < 0) return;
            lastFrame = -1;
            // A change during collection can mix two configurations in one frame.
            if (Current.ConfigRevision != VisibilityRuntime.Revision) return;

            Current.CpuVisibilityMs = Current.CpuFarPrepMs + Current.CpuGrassPrepMs + Current.CpuAgentCullMs;
            if (GraphicsDeviceAvailability.HasDevice && FrameTimingManager.IsFeatureEnabled())
            {
                FrameTimingManager.CaptureFrameTimings();
                uint got = FrameTimingManager.GetLatestTimings((uint)TimingBuffer.Length, TimingBuffer);
                if (got > 0 && TimingBuffer[0].gpuFrameTime > 0d)
                {
                    Current.GpuRenderMs = TimingBuffer[0].gpuFrameTime;
                    Current.IsGpuTimingMeasured = true;
                }
            }

            LastSnapshot = Current;
            History[historyHead] = Current;
            historyHead = (historyHead + 1) % HistoryCapacity;
            if (historyCount < HistoryCapacity) historyCount++;
        }

        public static bool TryGetHistory(int ageIndex, out VisibilityFrameStats stats)
        {
            if ((uint)ageIndex >= (uint)historyCount)
            {
                stats = default;
                return false;
            }
            int idx = (historyHead - 1 - ageIndex + HistoryCapacity) % HistoryCapacity;
            stats = History[idx];
            return true;
        }

        public static string FormatSummary()
        {
            if (!Enabled) return "Visibility diagnostics disabled";
            if (!TryGetCurrentSnapshot(out var s))
                return $"Vis current rev={VisibilityRuntime.Revision} pending (last frame={LastSnapshot.Frame}, rev={LastSnapshot.ConfigRevision})";
            string output = s.FarGpuCullingActive ? "n/a" : s.SubmittedFarInstances.ToString();
            return $"Frame={s.Frame} rev={s.ConfigRevision} · Terrain {s.VisibleTerrainBlocks}/{s.CandidateTerrainBlocks} (rej {s.FrustumRejectedTerrainBlocks}, sh {s.ShadowOnlyTerrainBlocks}) · " +
                   $"Clusters {s.VisibleClusters}+{s.IntersectingClusters}/{s.CandidateClusters} (f {s.FrustumRejectedClusters}, occ {s.OccludedClusters}, px {s.ProjectedRejectedClusters}) · " +
                   $"Near meshes hidden {s.HiddenNearMeshes}/{s.NearMeshes} · " +
                   $"Far R1–4 retained/candidates {s.FarRingRetained}/{s.FarRingCandidates} (fallback slots {s.MeshFallbacks}) · " +
                   $"Far candidates {s.CandidateFarInstances}, source {s.FarSourceInstances}, visual output {output} (sh {s.ShadowCastingFarInstances}, shOnly {s.ShadowOnlyFarInstances}, dc {s.FarDrawCalls}, gpu {s.FarGpuCullingActive}) · " +
                   $"Grass {s.VisibleGrassBlocks}/{s.CandidateGrassBlocks} (dc {s.GrassDrawCalls}, est {s.SubmittedGrassInstancesEstimated}) · " +
                   $"Agents {s.VisibleAgentBodies}/{s.CandidateAgents} (lbl {s.VisibleAgentLabels}, anim {s.ActiveVisualAnimations}, occ {s.OccludedAgents}) · " +
                   $"Horizon rev={s.HorizonRevision} last build rings sampled/configured {s.HorizonSampledRings}/{VisibilityRuntime.Config.HorizonRings}, samples {s.HorizonSamples}/{VisibilityRuntime.Config.HorizonMaxSamplesPerRebuild} · " +
                   $"Cells submitted {s.SubmittedBiosphereInstances}, chunks {s.VisibleBiosphereChunks}/{s.CandidateBiosphereChunks} · " +
                   $"Critters submitted {s.SubmittedCritterInstances}/{s.CandidateCritters} · Leaves submitted/live {s.SubmittedLeaves}/{s.LiveLeaves} · " +
                   $"CPU far update+draw {s.CpuFarPrepMs:F3}, grass update+draw {s.CpuGrassPrepMs:F3}, agent cull {s.CpuAgentCullMs:F3}, horizon build (may overlap) {s.CpuHorizonMs:F3} ms";
        }
    }
}
