using System;

namespace TheRavine.Base
{
    // Client-only experiment switch. Never stored in GlobalSettings: a restart returns to Existing.
    public enum LightingMode { Existing, SurfaceCache, Probes }

    public enum LightingFallback
    {
        None, Batch, NullDevice, NotUrp, NoCompute, NoFeature, NoOverride, NoCamera, NoWorld, NoProbeApi, NoBackend, NoProbes
    }

    public readonly struct LightingCapabilities
    {
        public readonly bool Headless, NullDevice, Urp, Compute, Feature, Override, Camera, World, ProbeApi, Backend;

        public LightingCapabilities(bool headless, bool nullDevice, bool urp, bool compute,
            bool feature, bool overrideFound, bool camera, bool world, bool probeApi, bool backend = true)
        {
            Headless = headless;
            NullDevice = nullDevice;
            Urp = urp;
            Compute = compute;
            Feature = feature;
            Override = overrideFound;
            Camera = camera;
            World = world;
            ProbeApi = probeApi;
            Backend = backend;
        }
    }

    public readonly struct LightingStatus : IEquatable<LightingStatus>
    {
        public readonly LightingMode Requested, Effective;
        public readonly LightingFallback Fallback;

        public LightingStatus(LightingMode requested, LightingMode effective, LightingFallback fallback)
        {
            Requested = requested;
            Effective = effective;
            Fallback = fallback;
        }

        public bool Equals(LightingStatus other) =>
            Requested == other.Requested && Effective == other.Effective && Fallback == other.Fallback;

        public override bool Equals(object obj) => obj is LightingStatus other && Equals(other);
        public override int GetHashCode() => ((int)Requested << 16) | ((int)Effective << 8) | (int)Fallback;
        public override string ToString() => $"requested {Requested}, effective {Effective}, fallback {Fallback}";
    }

    public static class LightingResolver
    {
        // Existing lighting is the default and the result of every missing prerequisite.
        public static LightingStatus Resolve(LightingMode requested, in LightingCapabilities caps)
        {
            if (requested == LightingMode.Existing) return new(requested, LightingMode.Existing, LightingFallback.None);
            LightingFallback reason = caps.Headless ? LightingFallback.Batch :
                caps.NullDevice ? LightingFallback.NullDevice :
                requested == LightingMode.SurfaceCache ? SurfaceCacheReason(caps) : ProbeReason(caps);
            return reason == LightingFallback.None
                ? new(requested, requested, reason)
                : new(requested, LightingMode.Existing, reason);
        }

        public static bool TryParse(string text, out LightingMode mode)
        {
            switch (text?.ToLowerInvariant())
            {
                case "off": mode = LightingMode.Existing; return true;
                case "scgi": mode = LightingMode.SurfaceCache; return true;
                case "probes": mode = LightingMode.Probes; return true;
                default: mode = LightingMode.Existing; return false;
            }
        }

        private static LightingFallback SurfaceCacheReason(in LightingCapabilities caps) =>
            !caps.Urp ? LightingFallback.NotUrp :
            !caps.Compute ? LightingFallback.NoCompute :
            !caps.Camera ? LightingFallback.NoCamera :
            !caps.Feature ? LightingFallback.NoFeature :
            !caps.Override ? LightingFallback.NoOverride :
            !caps.Backend ? LightingFallback.NoBackend : LightingFallback.None;

        private static LightingFallback ProbeReason(in LightingCapabilities caps) =>
            !caps.World ? LightingFallback.NoWorld :
            !caps.ProbeApi ? LightingFallback.NoProbeApi : LightingFallback.None;
    }

    // Reports a fallback once per change of status, so an unsupported path does not log every frame.
    public sealed class LightingFallbackGate
    {
        private LightingStatus last;
        private bool any;

        public bool ShouldReport(in LightingStatus status)
        {
            bool changed = !any || !last.Equals(status);
            any = true;
            last = status;
            return changed && status.Fallback != LightingFallback.None;
        }

        public void Reset() => any = false;
    }
}
