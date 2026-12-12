namespace TheRavine.Base
{
    // Which surfaces take part in screen-space reflections. Opaque is the E1 behaviour and the fallback of Transparent.
    public enum ReflectionSurfaces { Opaque, Transparent }

    public enum ReflectionFallback
    {
        None, Off, NoCamera, Orthographic, NoRenderer, NoWaterPass
    }

    public readonly struct ReflectionCapabilities
    {
        public readonly bool Camera, Perspective, Renderer, WaterPass;

        public ReflectionCapabilities(bool camera, bool perspective, bool renderer, bool waterPass)
        {
            Camera = camera;
            Perspective = perspective;
            Renderer = renderer;
            WaterPass = waterPass;
        }
    }

    // Active: the feature is enqueued for the game camera. Transparent: the volume mode also traces transparent surfaces.
    // Transparent needs everything Active needs and a water material that has its own DepthNormals pass;
    // without it the request degrades to Opaque and never to Off, so the E1 reference keeps working.
    public readonly struct ReflectionPlan
    {
        public readonly bool Active, Transparent;
        public readonly ReflectionFallback Fallback;

        public ReflectionPlan(bool active, bool transparent, ReflectionFallback fallback)
        {
            Active = active;
            Transparent = transparent;
            Fallback = fallback;
        }
    }

    public static class ReflectionResolver
    {
        public static ReflectionPlan Resolve(ReflectionChoice resolution, ReflectionSurfaces surfaces, in ReflectionCapabilities caps)
        {
            if (resolution == ReflectionChoice.Off) return new(false, false, ReflectionFallback.Off);
            if (!caps.Camera) return new(false, false, ReflectionFallback.NoCamera);
            if (!caps.Perspective) return new(false, false, ReflectionFallback.Orthographic);
            if (!caps.Renderer) return new(false, false, ReflectionFallback.NoRenderer);
            if (surfaces != ReflectionSurfaces.Transparent) return new(true, false, ReflectionFallback.None);
            return caps.WaterPass
                ? new ReflectionPlan(true, true, ReflectionFallback.None)
                : new ReflectionPlan(true, false, ReflectionFallback.NoWaterPass);
        }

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
}
