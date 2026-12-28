using System;
using System.Collections.Generic;

namespace TheRavine.Base
{
    // A temporary render scale for diagnostics. It never touches the saved settings or a shared pipeline asset: the previous
    // scale is restored by Clear, by a settings change that rebuilds the pipeline, and on Dispose.
    public interface IRenderScaleControl
    {
        // The scale the pipeline renders at now; 1 without a pipeline that has one.
        float Current { get; }
        bool TryOverride(float scale);
        void Clear();
    }

    public interface IClientGraphics : IDisposable, IRenderScaleControl
    {
        void Apply(GlobalSettings settings);
        LightingStatus Lighting { get; }
        string LightingDetail { get; }
        bool SetLighting(LightingMode mode);
        string SetTrace(bool on);
        string ReflectionStatus { get; }
        void SetReflections(ReflectionChoice choice);
        bool SetReflectionSurfaces(ReflectionSurfaces surfaces);
        string VisibilityStatus { get; }
        bool SetVisibilityOverride(string key, string value);
        bool SetVisibilityMode(string mode);
        void ResetVisibility();
    }

    // Stored in the settings file. 1 belonged to a removed preset and stays unused; NormalizeGraphics maps it to Initial.
    public enum GraphicsPreset { Low = 0, Medium = 2, High = 3, Ultra = 4 }
    public enum ReflectionChoice { Off, Half, Full }
    public enum ScaleChoice { Preset, Native, Quality, Balanced, Performance }
    public enum ToneChoice { Preset, Project, Neutral, ACES, AgX }
    public enum AmbientChoice { Preset, Off, SSAO, Low, Medium, High }

    public readonly struct GraphicsOptions
    {
        public const int Version = 1;
        public const GraphicsPreset Initial = GraphicsPreset.Medium;
        private static readonly GraphicsPreset[] Order =
            { GraphicsPreset.Low, GraphicsPreset.Medium, GraphicsPreset.High, GraphicsPreset.Ultra };
        public static IReadOnlyList<string> Labels => Presets.Value;
        private static readonly Loc.Cache<string[]> Presets = new(() =>
            new[] { Loc.Get("settings.low"), Loc.Get("settings.medium"), Loc.Get("settings.high"), Loc.Get("settings.ultra") });

        public static GraphicsPreset FromIndex(int index) =>
            (uint)index < Order.Length ? Order[index] : Initial;

        public static bool IsKnown(GraphicsPreset preset) => Array.IndexOf(Order, preset) >= 0;

        public static int IndexOf(GraphicsPreset preset) => Math.Max(0, Array.IndexOf(Order, preset));

        public readonly GraphicsPreset Preset;
        public readonly ScaleChoice Scale;
        public readonly ToneChoice Tone;
        public readonly AmbientChoice Ambient;
        public readonly bool Shadows;

        public GraphicsOptions(GlobalSettings settings)
        {
            Preset = (GraphicsPreset)settings.qualityLevel;
            Shadows = settings.enableShadows;
            Scale = settings.scale != ScaleChoice.Preset ? settings.scale : Preset switch
            {
                GraphicsPreset.Medium => ScaleChoice.Balanced,
                GraphicsPreset.High => ScaleChoice.Quality,
                GraphicsPreset.Ultra => ScaleChoice.Native,
                _ => ScaleChoice.Preset
            };
            Tone = settings.tone != ToneChoice.Preset ? settings.tone :
                Preset == GraphicsPreset.Low ? ToneChoice.Project : ToneChoice.AgX;
            Ambient = settings.ambient != AmbientChoice.Preset ? settings.ambient : Preset switch
            {
                GraphicsPreset.Medium => AmbientChoice.Low,
                GraphicsPreset.High => AmbientChoice.Medium,
                GraphicsPreset.Ultra => AmbientChoice.High,
                _ => AmbientChoice.Off
            };
        }

        // Ray steps of the shore reflection in Water.shader. Zero leaves the sky and the ravine wall and turns refraction off.
        public int WaterSteps => Preset switch
        {
            GraphicsPreset.Medium => 10,
            GraphicsPreset.High => 16,
            GraphicsPreset.Ultra => 24,
            _ => 0
        };

        public float RenderScale(float original, bool spatialSupported) => Scale switch
        {
            ScaleChoice.Preset => original,
            ScaleChoice.Quality when spatialSupported => 0.85f,
            ScaleChoice.Balanced when spatialSupported => 0.75f,
            ScaleChoice.Performance when spatialSupported => 0.67f,
            _ => 1f
        };

        public static bool TrySet(GlobalSettings settings, string key, string value)
        {
            switch (key)
            {
                case "scale" when TryChoice(value, out ScaleChoice scale):
                    settings.scale = scale;
                    return true;
                case "tone" when TryChoice(value, out ToneChoice tone):
                    settings.tone = tone;
                    return true;
                case "ao" when TryChoice(value, out AmbientChoice ambient):
                    if (settings.qualityLevel == (int)GraphicsPreset.Low &&
                        ambient != AmbientChoice.Off && ambient != AmbientChoice.Preset) return false;
                    settings.ambient = ambient;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryChoice<T>(string text, out T value) where T : struct, Enum =>
            Enum.TryParse(text, true, out value) && Enum.IsDefined(typeof(T), value) &&
            string.Equals(text, value.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        public bool SameAs(in GraphicsOptions other) =>
            Preset == other.Preset && Scale == other.Scale && Tone == other.Tone &&
            Ambient == other.Ambient && Shadows == other.Shadows;
    }
}
