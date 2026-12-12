using System;

namespace TheRavine.Base
{
    // Which surfaces take part in screen-space reflections. Opaque is the E1 behaviour and the fallback of Transparent.
    public enum ReflectionSurfaces { Opaque, Transparent }

    // What the transparent mode finds on the live map. Only Ready allows it.
    public enum WaterSource { NoMap, NoWater, NoPass, Ready }

    public enum ReflectionFallback
    {
        None, Off, NoCamera, NotBaseCamera, Orthographic, NoRenderer, NoMap, NoWater, NoWaterPass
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

    // Active: the feature is enqueued for the game camera. Transparent: the volume mode also traces transparent surfaces.
    // Transparent needs everything Active needs and a water renderer whose material has its own DepthNormals pass;
    // without it the request degrades to Opaque and never to Off, so the E1 reference keeps working.
    // The plan is the only description of what is applied: the volume, the camera binding and the status text all read it.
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

    // The requested resolution and surfaces plus the plan that is applied for them. Every change of the request or of the
    // capabilities goes through Set or Refresh, which return true only when the applied plan differs, so repeated
    // requests cost nothing and a late map registration or an unload is picked up by the same call.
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

        // Source-level configuration only: what the volume and the renderer feature are told, not what the GPU ran.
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
                _ => string.Empty
            };
            return $"SSR configured: {surfaces} · {plan.Resolution} · Linear{note}";
        }
    }
}
