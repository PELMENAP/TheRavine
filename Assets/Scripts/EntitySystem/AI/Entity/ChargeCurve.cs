using System;
using UnityEngine;
using Unity.Mathematics;

// How the strength of a held blow runs with the time. Every shape is 1 at its peak and lower everywhere else.
public enum ChargeShape : byte
{
    // A smooth hill: the way up and the way down forgive a small mistake.
    Hill,
    // A slow climb to a sharp point and a fall right after it.
    Spike,
    // A low hill first, a gap, then the true one.
    TwoHills,
    // Waves that grow to the peak and die away.
    Waves,
    Count,
}

[Serializable]
public struct ChargeCurve : IEquatable<ChargeCurve>
{
    public ChargeShape shape;
    [Min(0.1f), Tooltip("Seconds of the whole curve; a longer hold keeps its end.")] public float seconds;
    [Range(0.05f, 0.95f), Tooltip("Where the peak is, as a share of the seconds.")] public float peak;
    [Range(0.02f, 1f), Tooltip("How forgiving the peak is, as a share of the seconds; for waves the distance between two of them.")] public float width;

    private const float LowHillAt = 0.4f, LowHillHeight = 0.6f, LowHillWidth = 1.5f, WaveReach = 1.6f;

    public ChargeCurve(ChargeShape shape, float seconds, float peak, float width)
    {
        this.shape = shape;
        this.seconds = seconds;
        this.peak = peak;
        this.width = width;
    }

    public ChargeCurve Validated() => new(shape < ChargeShape.Count ? shape : ChargeShape.Hill,
        math.max(seconds, 0.1f), math.clamp(peak, 0.05f, 0.95f), math.clamp(width, 0.02f, 1f));

    public bool Equals(ChargeCurve other)
        => shape == other.shape && seconds == other.seconds && peak == other.peak && width == other.width;

    // The share of the full strength after holding for so long.
    public float ShareAfter(float held) => Share(held / seconds);

    public float Share(float x)
    {
        x = math.isfinite(x) ? math.saturate(x) : 0f;
        switch (shape)
        {
            case ChargeShape.Spike:
                return x <= peak ? math.pow(x / peak, 3f) : math.exp((peak - x) / width);
            case ChargeShape.TwoHills:
                return math.max(Bell(x, peak, width), LowHillHeight * Bell(x, peak * LowHillAt, width * LowHillWidth));
            case ChargeShape.Waves:
                return Bell(x, peak, width * WaveReach) * 0.5f * (1f + math.cos(2f * math.PI * (x - peak) / width));
            default:
                return math.pow(x / peak, peak / width) * math.pow((1f - x) / (1f - peak), (1f - peak) / width);
        }
    }

    private static float Bell(float x, float centre, float width)
    {
        float d = (x - centre) / width;
        return math.exp(-d * d);
    }
}
