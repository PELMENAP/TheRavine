using System;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Base
{
    public enum VisibilityFeatureMode : byte
    {
        Off = 0,
        On = 1,
        Auto = 2
    }

    public enum ProjectedSizePreset : byte
    {
        Off = 0,
        Minimal = 1,
        Low = 2,
        Medium = 3,
        High = 4
    }

    public enum VisibilityCullReason : byte
    {
        Visible = 0,
        Intersecting = 1,
        FrustumCulled = 2,
        TerrainOccluded = 3,
        ProjectedSizeCulled = 4,
        ShadowOnly = 5,
        UncertainRetained = 6
    }

    public enum VisibilityCategory : byte
    {
        Terrain = 0,
        DistantObject = 1,
        Foliage = 2,
        Grass = 3,
        Building = 4,
        Rock = 5,
        Agent = 6,
        Biosphere = 7,
        Critter = 8
    }

    public enum VisibilityFallbackReason : byte
    {
        None = 0,
        Disabled = 1,
        Headless = 2,
        NullDevice = 3,
        NoCompute = 4,
        LowShaderLevel = 5,
        NoInstancing = 6,
        NoTerrainData = 7
    }

    [Serializable]
    public struct VisibilityConfig : IEquatable<VisibilityConfig>
    {
        public bool HierarchicalFrustum;
        public bool SpatialGrouping;
        public bool Agent3DCulling;
        public VisibilityFeatureMode GpuInstanceCulling;
        public VisibilityFeatureMode TerrainHorizonOcclusion;
        public ProjectedSizePreset ProjectedSize;

        public float MinPixelsTree;
        public float MinPixelsBuilding;
        public float MinPixelsRock;
        public float MinPixelsProp;
        public float MinPixelsGrass;
        public float MinPixelsBiosphere;
        public float MinPixelsCritter;

        public float BoundsMargin;
        public float AnimationMargin;
        public float Hysteresis;

        public int FarClusterSubdivision;
        public int MaxFarCommands;

        public float AgentPresentationDistance;
        public float AgentLabelDistance;
        public bool AgentOffCameraShadows;
        public bool ShadowPassPreserveOffCamera;

        public int HorizonAzimuthBins;
        public int HorizonRings;
        public float HorizonMoveRebuildMeters;
        public float HorizonHeightMargin;
        public int HorizonMaxSamplesPerRebuild;

        public bool DiagnosticsEnabled;
        public bool DebugVisualization;
        public bool FreezeDebugCamera;

        public bool Equals(VisibilityConfig other) =>
            HierarchicalFrustum == other.HierarchicalFrustum &&
            SpatialGrouping == other.SpatialGrouping &&
            Agent3DCulling == other.Agent3DCulling &&
            GpuInstanceCulling == other.GpuInstanceCulling &&
            TerrainHorizonOcclusion == other.TerrainHorizonOcclusion &&
            ProjectedSize == other.ProjectedSize &&
            MinPixelsTree == other.MinPixelsTree &&
            MinPixelsBuilding == other.MinPixelsBuilding &&
            MinPixelsRock == other.MinPixelsRock &&
            MinPixelsProp == other.MinPixelsProp &&
            MinPixelsGrass == other.MinPixelsGrass &&
            MinPixelsBiosphere == other.MinPixelsBiosphere &&
            MinPixelsCritter == other.MinPixelsCritter &&
            BoundsMargin == other.BoundsMargin &&
            AnimationMargin == other.AnimationMargin &&
            Hysteresis == other.Hysteresis &&
            FarClusterSubdivision == other.FarClusterSubdivision &&
            MaxFarCommands == other.MaxFarCommands &&
            AgentPresentationDistance == other.AgentPresentationDistance &&
            AgentLabelDistance == other.AgentLabelDistance &&
            AgentOffCameraShadows == other.AgentOffCameraShadows &&
            ShadowPassPreserveOffCamera == other.ShadowPassPreserveOffCamera &&
            HorizonAzimuthBins == other.HorizonAzimuthBins &&
            HorizonRings == other.HorizonRings &&
            HorizonMoveRebuildMeters == other.HorizonMoveRebuildMeters &&
            HorizonHeightMargin == other.HorizonHeightMargin &&
            HorizonMaxSamplesPerRebuild == other.HorizonMaxSamplesPerRebuild &&
            DiagnosticsEnabled == other.DiagnosticsEnabled &&
            DebugVisualization == other.DebugVisualization &&
            FreezeDebugCamera == other.FreezeDebugCamera;

        public override bool Equals(object obj) => obj is VisibilityConfig other && Equals(other);
        public override int GetHashCode() => (int)math.hash(new int4(
            (HierarchicalFrustum ? 1 : 0) | (SpatialGrouping ? 2 : 0) | (Agent3DCulling ? 4 : 0) | (DiagnosticsEnabled ? 8 : 0) | (DebugVisualization ? 16 : 0),
            ((int)GpuInstanceCulling << 8) | ((int)TerrainHorizonOcclusion << 4) | (int)ProjectedSize,
            (FarClusterSubdivision << 16) | MaxFarCommands,
            (HorizonAzimuthBins << 16) | HorizonMaxSamplesPerRebuild));

        public float MinPixelsFor(VisibilityCategory category) => category switch
        {
            VisibilityCategory.Building => MinPixelsBuilding,
            VisibilityCategory.Foliage => MinPixelsTree,
            VisibilityCategory.Rock => MinPixelsRock,
            VisibilityCategory.Grass => MinPixelsGrass,
            VisibilityCategory.Biosphere => MinPixelsBiosphere,
            VisibilityCategory.Critter => MinPixelsCritter,
            VisibilityCategory.Terrain => 0f,
            VisibilityCategory.Agent => 0f,
            _ => MinPixelsProp
        };

        public VisibilityConfig Sanitized()
        {
            VisibilityConfig c = this;
            c.MinPixelsTree = math.max(0f, math.isfinite(c.MinPixelsTree) ? c.MinPixelsTree : 0f);
            c.MinPixelsBuilding = math.max(0f, math.isfinite(c.MinPixelsBuilding) ? c.MinPixelsBuilding : 0f);
            c.MinPixelsRock = math.max(0f, math.isfinite(c.MinPixelsRock) ? c.MinPixelsRock : 0f);
            c.MinPixelsProp = math.max(0f, math.isfinite(c.MinPixelsProp) ? c.MinPixelsProp : 0f);
            c.MinPixelsGrass = math.max(0f, math.isfinite(c.MinPixelsGrass) ? c.MinPixelsGrass : 0f);
            c.MinPixelsBiosphere = math.max(0f, math.isfinite(c.MinPixelsBiosphere) ? c.MinPixelsBiosphere : 0f);
            c.MinPixelsCritter = math.max(0f, math.isfinite(c.MinPixelsCritter) ? c.MinPixelsCritter : 0f);
            c.BoundsMargin = math.clamp(math.isfinite(c.BoundsMargin) ? c.BoundsMargin : 2f, 0f, 32f);
            c.AnimationMargin = math.clamp(math.isfinite(c.AnimationMargin) ? c.AnimationMargin : 1.5f, 0f, 16f);
            c.Hysteresis = math.clamp(math.isfinite(c.Hysteresis) ? c.Hysteresis : 0.15f, 0f, 0.75f);
            c.FarClusterSubdivision = math.clamp(c.FarClusterSubdivision, 1, 4);
            c.MaxFarCommands = math.clamp(c.MaxFarCommands, 32, 2048);
            c.AgentPresentationDistance = math.max(0f, math.isfinite(c.AgentPresentationDistance) ? c.AgentPresentationDistance : 0f);
            c.AgentLabelDistance = math.max(0f, math.isfinite(c.AgentLabelDistance) ? c.AgentLabelDistance : 0f);
            c.HorizonAzimuthBins = math.clamp(c.HorizonAzimuthBins, 36, 720);
            c.HorizonRings = math.clamp(c.HorizonRings, 2, 16);
            c.HorizonMoveRebuildMeters = math.clamp(math.isfinite(c.HorizonMoveRebuildMeters) ? c.HorizonMoveRebuildMeters : 4f, 0.5f, 64f);
            c.HorizonHeightMargin = math.clamp(math.isfinite(c.HorizonHeightMargin) ? c.HorizonHeightMargin : 2f, 0f, 32f);
            c.HorizonMaxSamplesPerRebuild = math.clamp(c.HorizonMaxSamplesPerRebuild, 64, 4096);
            return c;
        }
    }

    public readonly struct VisibilityCapabilities
    {
        public readonly bool Headless;
        public readonly bool NullDevice;
        public readonly bool ComputeShaders;
        public readonly bool HighShaderLevel;
        public readonly bool Instancing;

        public VisibilityCapabilities(bool headless, bool nullDevice, bool computeShaders, bool highShaderLevel, bool instancing)
        {
            Headless = headless;
            NullDevice = nullDevice;
            ComputeShaders = computeShaders;
            HighShaderLevel = highShaderLevel;
            Instancing = instancing;
        }

        public static VisibilityCapabilities Detect()
        {
            bool hasDevice = GraphicsDeviceAvailability.HasDevice;
            return new VisibilityCapabilities(
                Application.isBatchMode,
                !hasDevice,
                hasDevice && SystemInfo.supportsComputeShaders,
                hasDevice && SystemInfo.graphicsShaderLevel >= 45,
                hasDevice && SystemInfo.supportsInstancing);
        }

        public static VisibilityCapabilities HeadlessCaps => new(true, true, false, false, false);
    }

    public readonly struct VisibilityEffective
    {
        public readonly bool Active;
        public readonly bool HierarchicalFrustum;
        public readonly bool SpatialGrouping;
        public readonly bool Agent3DCulling;
        public readonly bool GpuInstanceCulling;
        public readonly bool ProjectedSizeCulling;
        public readonly bool TerrainHorizonOcclusion;
        public readonly bool DiagnosticsEnabled;
        public readonly bool DebugVisualization;
        public readonly bool FreezeDebugCamera;
        public readonly bool AgentOffCameraShadows;
        public readonly bool ShadowPassPreserveOffCamera;
        public readonly VisibilityFallbackReason GpuFallback;
        public readonly VisibilityFallbackReason HorizonFallback;

        public VisibilityEffective(
            bool active,
            bool hierarchicalFrustum,
            bool spatialGrouping,
            bool agent3DCulling,
            bool gpuInstanceCulling,
            bool projectedSizeCulling,
            bool terrainHorizonOcclusion,
            bool diagnosticsEnabled,
            bool debugVisualization,
            bool freezeDebugCamera,
            bool agentOffCameraShadows,
            bool shadowPassPreserveOffCamera,
            VisibilityFallbackReason gpuFallback,
            VisibilityFallbackReason horizonFallback)
        {
            Active = active;
            HierarchicalFrustum = hierarchicalFrustum;
            SpatialGrouping = spatialGrouping;
            Agent3DCulling = agent3DCulling;
            GpuInstanceCulling = gpuInstanceCulling;
            ProjectedSizeCulling = projectedSizeCulling;
            TerrainHorizonOcclusion = terrainHorizonOcclusion;
            DiagnosticsEnabled = diagnosticsEnabled;
            DebugVisualization = debugVisualization;
            FreezeDebugCamera = freezeDebugCamera;
            AgentOffCameraShadows = agentOffCameraShadows;
            ShadowPassPreserveOffCamera = shadowPassPreserveOffCamera;
            GpuFallback = gpuFallback;
            HorizonFallback = horizonFallback;
        }
    }

    public static class VisibilityResolver
    {
        public static VisibilityConfig Baseline() => new()
        {
            HierarchicalFrustum = false,
            SpatialGrouping = false,
            Agent3DCulling = false,
            GpuInstanceCulling = VisibilityFeatureMode.Off,
            TerrainHorizonOcclusion = VisibilityFeatureMode.Off,
            ProjectedSize = ProjectedSizePreset.Off,
            MinPixelsTree = 0f,
            MinPixelsBuilding = 0f,
            MinPixelsRock = 0f,
            MinPixelsProp = 0f,
            MinPixelsGrass = 0f,
            MinPixelsBiosphere = 0f,
            MinPixelsCritter = 0f,
            BoundsMargin = 2f,
            AnimationMargin = 1.5f,
            Hysteresis = 0.15f,
            FarClusterSubdivision = 1,
            MaxFarCommands = 512,
            AgentPresentationDistance = 0f,
            AgentLabelDistance = 0f,
            AgentOffCameraShadows = false,
            ShadowPassPreserveOffCamera = true,
            HorizonAzimuthBins = 180,
            HorizonRings = 8,
            HorizonMoveRebuildMeters = 4f,
            HorizonHeightMargin = 2f,
            HorizonMaxSamplesPerRebuild = 1024,
            DiagnosticsEnabled = false,
            DebugVisualization = false,
            FreezeDebugCamera = false
        };

        public static VisibilityConfig ForPreset(GraphicsPreset preset)
        {
            ProjectedSizePreset proj = preset switch
            {
                GraphicsPreset.Low => ProjectedSizePreset.High,
                GraphicsPreset.Medium => ProjectedSizePreset.Medium,
                GraphicsPreset.High => ProjectedSizePreset.Low,
                GraphicsPreset.Ultra => ProjectedSizePreset.Minimal,
                _ => ProjectedSizePreset.Medium
            };

            VisibilityConfig cfg = new()
            {
                HierarchicalFrustum = true,
                SpatialGrouping = true,
                Agent3DCulling = true,
                GpuInstanceCulling = VisibilityFeatureMode.Auto,
                TerrainHorizonOcclusion = VisibilityFeatureMode.Auto,
                ProjectedSize = proj,
                BoundsMargin = 2f,
                AnimationMargin = 1.5f,
                Hysteresis = 0.15f,
                FarClusterSubdivision = preset is GraphicsPreset.High or GraphicsPreset.Ultra ? 3 : 2,
                MaxFarCommands = preset == GraphicsPreset.Low ? 256 : 512,
                AgentPresentationDistance = 0f,
                AgentLabelDistance = 0f,
                AgentOffCameraShadows = preset is GraphicsPreset.High or GraphicsPreset.Ultra,
                ShadowPassPreserveOffCamera = true,
                HorizonAzimuthBins = preset switch
                {
                    GraphicsPreset.Low => 120,
                    GraphicsPreset.High => 240,
                    GraphicsPreset.Ultra => 360,
                    _ => 180
                },
                HorizonRings = preset switch
                {
                    GraphicsPreset.Low => 6,
                    GraphicsPreset.High => 8,
                    GraphicsPreset.Ultra => 10,
                    _ => 8
                },
                HorizonMoveRebuildMeters = preset == GraphicsPreset.Low ? 6f : 4f,
                HorizonHeightMargin = 2f,
                HorizonMaxSamplesPerRebuild = preset switch
                {
                    GraphicsPreset.Low => 512,
                    GraphicsPreset.High => 1024,
                    GraphicsPreset.Ultra => 1536,
                    _ => 768
                },
                DiagnosticsEnabled = false,
                DebugVisualization = false,
                FreezeDebugCamera = false
            };

            ApplyProjectedPreset(ref cfg, proj);
            return cfg;
        }

        public static void ApplyProjectedPreset(ref VisibilityConfig cfg, ProjectedSizePreset preset)
        {
            cfg.ProjectedSize = preset;
            switch (preset)
            {
                case ProjectedSizePreset.Off:
                    cfg.MinPixelsBuilding = 0f;
                    cfg.MinPixelsTree = 0f;
                    cfg.MinPixelsRock = 0f;
                    cfg.MinPixelsProp = 0f;
                    cfg.MinPixelsGrass = 0f;
                    cfg.MinPixelsBiosphere = 0f;
                    cfg.MinPixelsCritter = 0f;
                    break;
                case ProjectedSizePreset.Minimal:
                    cfg.MinPixelsBuilding = 0.5f;
                    cfg.MinPixelsTree = 1f;
                    cfg.MinPixelsRock = 2f;
                    cfg.MinPixelsProp = 2.5f;
                    cfg.MinPixelsGrass = 1.5f;
                    cfg.MinPixelsBiosphere = 1f;
                    cfg.MinPixelsCritter = 1.5f;
                    break;
                case ProjectedSizePreset.Low:
                    cfg.MinPixelsBuilding = 1f;
                    cfg.MinPixelsTree = 2f;
                    cfg.MinPixelsRock = 3.5f;
                    cfg.MinPixelsProp = 4f;
                    cfg.MinPixelsGrass = 2.5f;
                    cfg.MinPixelsBiosphere = 2f;
                    cfg.MinPixelsCritter = 2.5f;
                    break;
                case ProjectedSizePreset.Medium:
                    cfg.MinPixelsBuilding = 1.5f;
                    cfg.MinPixelsTree = 3f;
                    cfg.MinPixelsRock = 5f;
                    cfg.MinPixelsProp = 6f;
                    cfg.MinPixelsGrass = 4f;
                    cfg.MinPixelsBiosphere = 3f;
                    cfg.MinPixelsCritter = 3.5f;
                    break;
                case ProjectedSizePreset.High:
                    cfg.MinPixelsBuilding = 2.5f;
                    cfg.MinPixelsTree = 4.5f;
                    cfg.MinPixelsRock = 8f;
                    cfg.MinPixelsProp = 9f;
                    cfg.MinPixelsGrass = 6f;
                    cfg.MinPixelsBiosphere = 4.5f;
                    cfg.MinPixelsCritter = 5f;
                    break;
            }
        }

        public static VisibilityEffective Resolve(in VisibilityConfig raw, in VisibilityCapabilities caps)
        {
            VisibilityConfig cfg = raw.Sanitized();
            if (caps.Headless || caps.NullDevice)
            {
                VisibilityFallbackReason reason = caps.Headless ? VisibilityFallbackReason.Headless : VisibilityFallbackReason.NullDevice;
                return new VisibilityEffective(
                    false, false, false, false, false, false, false, false, false, false, false, false, reason, reason);
            }

            VisibilityFallbackReason gpuFallback = VisibilityFallbackReason.None;
            bool gpu = false;
            if (cfg.GpuInstanceCulling == VisibilityFeatureMode.Off)
            {
                gpuFallback = VisibilityFallbackReason.Disabled;
            }
            else if (!caps.ComputeShaders)
            {
                gpuFallback = VisibilityFallbackReason.NoCompute;
            }
            else if (!caps.HighShaderLevel)
            {
                gpuFallback = VisibilityFallbackReason.LowShaderLevel;
            }
            else if (!caps.Instancing)
            {
                gpuFallback = VisibilityFallbackReason.NoInstancing;
            }
            else
            {
                gpu = true;
            }

            VisibilityFallbackReason horizonFallback = VisibilityFallbackReason.None;
            bool horizon = cfg.TerrainHorizonOcclusion != VisibilityFeatureMode.Off;
            if (!horizon) horizonFallback = VisibilityFallbackReason.Disabled;

            bool proj = cfg.ProjectedSize != ProjectedSizePreset.Off &&
                (cfg.MinPixelsBuilding > 0f || cfg.MinPixelsTree > 0f || cfg.MinPixelsRock > 0f ||
                 cfg.MinPixelsProp > 0f || cfg.MinPixelsGrass > 0f || cfg.MinPixelsBiosphere > 0f ||
                 cfg.MinPixelsCritter > 0f);

            return new VisibilityEffective(
                true,
                cfg.HierarchicalFrustum,
                cfg.SpatialGrouping,
                cfg.Agent3DCulling,
                gpu,
                proj,
                horizon,
                cfg.DiagnosticsEnabled,
                cfg.DebugVisualization,
                cfg.FreezeDebugCamera,
                cfg.AgentOffCameraShadows,
                cfg.ShadowPassPreserveOffCamera,
                gpuFallback,
                horizonFallback);
        }

        public static bool TryParseOverride(ref VisibilityConfig cfg, string key, string value)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value)) return false;
            string k = key.ToLowerInvariant();
            string v = value.ToLowerInvariant();
            switch (k)
            {
                case "frustum": return TryBool(v, out cfg.HierarchicalFrustum);
                case "spatial": return TryBool(v, out cfg.SpatialGrouping);
                case "agent3d": return TryBool(v, out cfg.Agent3DCulling);
                case "gpu": return TryMode(v, out cfg.GpuInstanceCulling);
                case "horizon": return TryMode(v, out cfg.TerrainHorizonOcclusion);
                case "proj":
                    if (!TryProjected(v, out ProjectedSizePreset preset)) return false;
                    ApplyProjectedPreset(ref cfg, preset);
                    return true;
                case "clusters":
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sub)) return false;
                    cfg.FarClusterSubdivision = math.clamp(sub, 1, 4);
                    return true;
                case "maxcmds":
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mc)) return false;
                    cfg.MaxFarCommands = math.clamp(mc, 32, 2048);
                    return true;
                case "margin": return TryFloat(v, 0f, 32f, out cfg.BoundsMargin);
                case "animmargin": return TryFloat(v, 0f, 16f, out cfg.AnimationMargin);
                case "hysteresis": return TryFloat(v, 0f, 0.75f, out cfg.Hysteresis);
                case "agentdist": return TryFloat(v, 0f, 4096f, out cfg.AgentPresentationDistance);
                case "labeldist": return TryFloat(v, 0f, 1024f, out cfg.AgentLabelDistance);
                case "shadowagents": return TryBool(v, out cfg.AgentOffCameraShadows);
                case "shadowpreserve": return TryBool(v, out cfg.ShadowPassPreserveOffCamera);
                case "horizonbins":
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bins)) return false;
                    cfg.HorizonAzimuthBins = math.clamp(bins, 36, 720);
                    return true;
                case "horizonrings":
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rings)) return false;
                    cfg.HorizonRings = math.clamp(rings, 2, 16);
                    return true;
                case "horizonbudget":
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int budget)) return false;
                    cfg.HorizonMaxSamplesPerRebuild = math.clamp(budget, 64, 4096);
                    return true;
                case "diag": return TryBool(v, out cfg.DiagnosticsEnabled);
                case "debug": return TryBool(v, out cfg.DebugVisualization);
                case "freeze": return TryBool(v, out cfg.FreezeDebugCamera);
                default: return false;
            }
        }

        public static bool TryApplyMode(ref VisibilityConfig cfg, string modeName, GraphicsPreset basePreset)
        {
            switch (modeName?.ToLowerInvariant())
            {
                case "preset":
                    cfg = ForPreset(basePreset);
                    return true;
                case "baseline":
                    cfg = Baseline();
                    return true;
                case "no_frustum":
                    cfg = ForPreset(basePreset);
                    cfg.HierarchicalFrustum = false;
                    return true;
                case "no_gpu":
                    cfg = ForPreset(basePreset);
                    cfg.GpuInstanceCulling = VisibilityFeatureMode.Off;
                    return true;
                case "no_horizon":
                    cfg = ForPreset(basePreset);
                    cfg.TerrainHorizonOcclusion = VisibilityFeatureMode.Off;
                    return true;
                case "no_proj":
                    cfg = ForPreset(basePreset);
                    ApplyProjectedPreset(ref cfg, ProjectedSizePreset.Off);
                    return true;
                case "no_spatial":
                    cfg = ForPreset(basePreset);
                    cfg.SpatialGrouping = false;
                    return true;
                case "no_agent3d":
                    cfg = ForPreset(basePreset);
                    cfg.Agent3DCulling = false;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryBool(string v, out bool result)
        {
            if (v is "on" or "true" or "1") { result = true; return true; }
            if (v is "off" or "false" or "0") { result = false; return true; }
            result = false;
            return false;
        }

        private static bool TryMode(string v, out VisibilityFeatureMode mode)
        {
            switch (v)
            {
                case "off": case "0": mode = VisibilityFeatureMode.Off; return true;
                case "on": case "1": mode = VisibilityFeatureMode.On; return true;
                case "auto": mode = VisibilityFeatureMode.Auto; return true;
                default: mode = VisibilityFeatureMode.Auto; return false;
            }
        }

        private static bool TryProjected(string v, out ProjectedSizePreset preset)
        {
            switch (v)
            {
                case "off": preset = ProjectedSizePreset.Off; return true;
                case "minimal": preset = ProjectedSizePreset.Minimal; return true;
                case "low": preset = ProjectedSizePreset.Low; return true;
                case "medium": preset = ProjectedSizePreset.Medium; return true;
                case "high": preset = ProjectedSizePreset.High; return true;
                default: preset = ProjectedSizePreset.Medium; return false;
            }
        }

        private static bool TryFloat(string v, float min, float max, out float result)
        {
            if (!float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out result) || !math.isfinite(result))
                return false;
            result = math.clamp(result, min, max);
            return true;
        }
    }

    public static class VisibilityRuntime
    {
        private static VisibilityConfig currentConfig = VisibilityResolver.ForPreset(GraphicsOptions.Initial);
        private static VisibilityCapabilities cachedCaps;
        private static bool hasCaps;
        private static VisibilityEffective effective;
        private static int revision = 1;
        private static bool hasOverride;
        private static bool hasFrozenCamera;
        private static CameraFrustumState frozenCamera;

        public static event Action Changed;

        public static ref readonly VisibilityConfig Config => ref currentConfig;
        public static ref readonly VisibilityEffective Effective
        {
            get
            {
                if (!hasCaps) RefreshCapabilities();
                return ref effective;
            }
        }
        public static VisibilityCapabilities Capabilities
        {
            get
            {
                if (!hasCaps) RefreshCapabilities();
                return cachedCaps;
            }
        }
        public static int Revision => revision;
        public static bool HasOverride => hasOverride;
        public static bool HasFrozenCamera => hasFrozenCamera;
        public static ref readonly CameraFrustumState FrozenCamera => ref frozenCamera;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            currentConfig = VisibilityResolver.ForPreset(GraphicsOptions.Initial);
            hasCaps = false;
            hasOverride = false;
            hasFrozenCamera = false;
            frozenCamera = default;
            effective = default;
            revision = 1;
            Changed = null;
            VisibilityDiagnostics.Enabled = false;
            VisibilityDebugOverlay.SetEnabled(false);
        }

        public static void RefreshCapabilities()
        {
            cachedCaps = VisibilityCapabilities.Detect();
            hasCaps = true;
            Recompute();
        }

        public static void SetCapabilitiesForTests(in VisibilityCapabilities caps)
        {
            cachedCaps = caps;
            hasCaps = true;
            Recompute();
        }

        public static void ApplyPreset(GraphicsPreset preset)
        {
            if (!hasCaps) cachedCaps = VisibilityCapabilities.Detect();
            hasCaps = true;
            if (hasOverride)
            {
                Recompute();
                return;
            }
            VisibilityConfig next = VisibilityResolver.ForPreset(preset);
            if (next.Equals(currentConfig)) return;
            currentConfig = next;
            Recompute();
        }

        public static void SetConfig(in VisibilityConfig config, bool isOverride = true)
        {
            if (!hasCaps) cachedCaps = VisibilityCapabilities.Detect();
            hasCaps = true;
            hasOverride = isOverride;
            VisibilityConfig sanitized = config.Sanitized();
            if (!sanitized.FreezeDebugCamera) hasFrozenCamera = false;
            if (sanitized.Equals(currentConfig)) return;
            currentConfig = sanitized;
            Recompute();
        }

        public static void ClearOverride(GraphicsPreset preset)
        {
            hasOverride = false;
            hasFrozenCamera = false;
            currentConfig = VisibilityResolver.ForPreset(preset);
            if (!hasCaps) cachedCaps = VisibilityCapabilities.Detect();
            hasCaps = true;
            Recompute();
        }

        public static void CaptureFrozenCamera(in CameraFrustumState state)
        {
            frozenCamera = state;
            hasFrozenCamera = true;
        }

        public static void ClearFrozenCamera() => hasFrozenCamera = false;

        public static string Describe()
        {
            ref readonly var eff = ref Effective;
            return $"Vis rev={revision} · Frustum={eff.HierarchicalFrustum} · Spatial={eff.SpatialGrouping}(x{currentConfig.FarClusterSubdivision}) · " +
                   $"GPU={eff.GpuInstanceCulling}({eff.GpuFallback}) · Proj={currentConfig.ProjectedSize} · " +
                   $"Horizon={eff.TerrainHorizonOcclusion}({eff.HorizonFallback}, {currentConfig.HorizonAzimuthBins}b/{currentConfig.HorizonRings}r) · " +
                   $"Agent3D={eff.Agent3DCulling} · ShadowAgents={eff.AgentOffCameraShadows} · Diag={eff.DiagnosticsEnabled} · Debug={eff.DebugVisualization}";
        }

        private static void Recompute()
        {
            effective = VisibilityResolver.Resolve(in currentConfig, in cachedCaps);
            VisibilityDiagnostics.Enabled = effective.DiagnosticsEnabled;
            VisibilityDebugOverlay.SetEnabled(effective.DebugVisualization);
            revision++;
            Changed?.Invoke();
        }
    }
}
