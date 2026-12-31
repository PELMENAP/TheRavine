using System;

namespace TheRavine.Base
{
    public enum ReflectionSurfaces { Opaque, Transparent }

    public enum WaterSource { NoMap, NoWater, NoPass, PassDisabled, QueueOutOfRange, LayerExcluded, Ready }

    public enum ReflectionFallback
    {
        None, Off, NoCamera, NotBaseCamera, Orthographic, NoRenderer, NoMap, NoWater, NoWaterPass, WaterPassDisabled, WaterQueue, WaterLayer
    }

    public readonly struct WaterPassFacts
    {
        public readonly bool Map, Renderer, HasPass, PassEnabled, LayerAccepted;
        public readonly int Queue;

        public WaterPassFacts(bool map, bool renderer, bool hasPass, bool passEnabled, int queue, bool layerAccepted)
        {
            Map = map;
            Renderer = renderer;
            HasPass = hasPass;
            PassEnabled = passEnabled;
            Queue = queue;
            LayerAccepted = layerAccepted;
        }
    }

    // Mirrors the URP draw filter of the SSR transparent depth-normal pass:
    // shader tags DepthNormals and DepthNormalsOnly, RenderQueueRange.transparent, transparent layer mask.
    public static class WaterEligibility
    {
        public const string DepthNormals = "DepthNormals";
        public const string DepthNormalsOnly = "DepthNormalsOnly";
        public const int TransparentQueueMin = 2501;
        public const int TransparentQueueMax = 5000;

        public enum Tag { None, DepthNormals, DepthNormalsOnly }

        public static Tag Classify(string lightMode) =>
            lightMode == DepthNormals ? Tag.DepthNormals : lightMode == DepthNormalsOnly ? Tag.DepthNormalsOnly : Tag.None;

        public static bool AcceptsLightMode(string lightMode) => Classify(lightMode) != Tag.None;

        public static bool InTransparentQueue(int queue) => queue >= TransparentQueueMin && queue <= TransparentQueueMax;

        public static WaterSource Evaluate(in WaterPassFacts facts)
        {
            if (!facts.Map) return WaterSource.NoMap;
            if (!facts.Renderer) return WaterSource.NoWater;
            if (!facts.HasPass) return WaterSource.NoPass;
            if (!facts.PassEnabled) return WaterSource.PassDisabled;
            if (!InTransparentQueue(facts.Queue)) return WaterSource.QueueOutOfRange;
            return facts.LayerAccepted ? WaterSource.Ready : WaterSource.LayerExcluded;
        }
    }

    public readonly struct ReflectionCapabilities
    {
        public readonly bool Camera, BaseCamera, Perspective, Renderer;
        public readonly WaterSource Water;

        public ReflectionCapabilities(bool camera, bool baseCamera, bool perspective, bool renderer, WaterSource water)
        {
            Camera = camera;
            BaseCamera = baseCamera;
            Perspective = perspective;
            Renderer = renderer;
            Water = water;
        }
    }

    public readonly struct ReflectionPlan : IEquatable<ReflectionPlan>
    {
        public readonly bool Active, Transparent;
        public readonly ReflectionChoice Resolution;
        public readonly ReflectionFallback Fallback;

        public ReflectionPlan(bool active, bool transparent, ReflectionChoice resolution, ReflectionFallback fallback)
        {
            Active = active;
            Transparent = transparent;
            Resolution = resolution;
            Fallback = fallback;
        }

        public static ReflectionPlan Off => new(false, false, ReflectionChoice.Off, ReflectionFallback.Off);

        public bool Equals(ReflectionPlan other) =>
            Active == other.Active && Transparent == other.Transparent && Resolution == other.Resolution && Fallback == other.Fallback;

        public override bool Equals(object obj) => obj is ReflectionPlan other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Active, Transparent, Resolution, Fallback);
    }

    public static class ReflectionResolver
    {
        public static ReflectionPlan Resolve(ReflectionChoice resolution, ReflectionSurfaces surfaces, in ReflectionCapabilities caps)
        {
            if (resolution == ReflectionChoice.Off) return ReflectionPlan.Off;
            if (!caps.Camera) return Inactive(ReflectionFallback.NoCamera);
            if (!caps.BaseCamera) return Inactive(ReflectionFallback.NotBaseCamera);
            if (!caps.Perspective) return Inactive(ReflectionFallback.Orthographic);
            if (!caps.Renderer) return Inactive(ReflectionFallback.NoRenderer);
            if (surfaces != ReflectionSurfaces.Transparent) return new(true, false, resolution, ReflectionFallback.None);
            switch (caps.Water)
            {
                case WaterSource.Ready: return new(true, true, resolution, ReflectionFallback.None);
                case WaterSource.NoMap: return new(true, false, resolution, ReflectionFallback.NoMap);
                case WaterSource.NoWater: return new(true, false, resolution, ReflectionFallback.NoWater);
                case WaterSource.PassDisabled: return new(true, false, resolution, ReflectionFallback.WaterPassDisabled);
                case WaterSource.QueueOutOfRange: return new(true, false, resolution, ReflectionFallback.WaterQueue);
                case WaterSource.LayerExcluded: return new(true, false, resolution, ReflectionFallback.WaterLayer);
                default: return new(true, false, resolution, ReflectionFallback.NoWaterPass);
            }
        }

        private static ReflectionPlan Inactive(ReflectionFallback reason) => new(false, false, ReflectionChoice.Off, reason);

        public static bool TryParse(string text, out ReflectionSurfaces surfaces)
        {
            switch (text)
            {
                case "opaque": surfaces = ReflectionSurfaces.Opaque; return true;
                case "transparent": surfaces = ReflectionSurfaces.Transparent; return true;
                default: surfaces = ReflectionSurfaces.Opaque; return false;
            }
        }
    }

    public sealed class ReflectionSelection
    {
        public ReflectionChoice Choice { get; private set; }
        public ReflectionSurfaces Surfaces { get; private set; }
        public ReflectionPlan Plan { get; private set; } = ReflectionPlan.Off;

        public bool Set(ReflectionChoice choice, ReflectionSurfaces surfaces, in ReflectionCapabilities caps)
        {
            Choice = choice;
            Surfaces = surfaces;
            return Refresh(caps);
        }

        public bool Refresh(in ReflectionCapabilities caps)
        {
            var next = ReflectionResolver.Resolve(Choice, Surfaces, caps);
            if (next.Equals(Plan)) return false;
            Plan = next;
            return true;
        }

        public void Reset()
        {
            Choice = ReflectionChoice.Off;
            Surfaces = ReflectionSurfaces.Opaque;
            Plan = ReflectionPlan.Off;
        }

        public string Describe()
        {
            var plan = Plan;
            switch (plan.Fallback)
            {
                case ReflectionFallback.Off: return "SSR off";
                case ReflectionFallback.NoCamera: return "SSR unavailable: no main camera";
                case ReflectionFallback.NotBaseCamera: return "SSR unavailable: base game camera required";
                case ReflectionFallback.Orthographic: return "SSR unavailable: perspective camera required";
                case ReflectionFallback.NoRenderer: return "SSR unavailable: E1 renderer required";
            }
            string surfaces = plan.Transparent ? "opaque + transparent" : "opaque";
            string note = plan.Fallback switch
            {
                ReflectionFallback.NoMap => " (transparent requested: no map registered, opaque only)",
                ReflectionFallback.NoWater => " (transparent requested: no water renderer, opaque only)",
                ReflectionFallback.NoWaterPass => " (transparent requested: water material has no DepthNormals pass, opaque only)",
                ReflectionFallback.WaterPassDisabled => " (transparent requested: the DepthNormals pass is disabled on the water material, opaque only until it is enabled)",
                ReflectionFallback.WaterQueue => " (transparent requested: the water render queue is outside 2501-5000, opaque only until it is back)",
                ReflectionFallback.WaterLayer => " (transparent requested: the water layer is outside the renderer's transparent layer mask, opaque only)",
                _ => string.Empty
            };
            return $"SSR configured: {surfaces} · {plan.Resolution} · Hierarchical{note}";
        }
    }
}
