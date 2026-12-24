using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    // One node per chunk, at the chunk centre. The flow is what the weather adds to the prevailing wind.
    public struct AirGrid
    {
        [ReadOnly] public NativeArray<float2> Flow;
        // World position of the outer corner of node (0, 0).
        public float2 Origin;
        public float InvSpacing;
        public int Side;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly float2 At(float2 xz)
        {
            if (Side < 2) return float2.zero;

            float2 g = (xz - Origin) * InvSpacing - 0.5f;
            float weight = math.saturate(math.cmin(math.min(g, Side - 1 - g)) * AirMath.EdgeFade);
            if (!(weight > 0f)) return float2.zero;

            int2 i = (int2)g;
            float2 t = g - i;
            int row = i.y * Side + i.x;
            float2 a = math.lerp(Flow[row], Flow[row + 1], t.x);
            float2 b = math.lerp(Flow[row + Side], Flow[row + Side + 1], t.x);
            return math.lerp(a, b, t.y) * weight;
        }
    }

    public static class AirMath
    {
        // The field fades out over the outer two nodes of the window.
        public const float EdgeFade = 0.5f;
        public const float VortexReach = 8f;
        public const float VortexInflow = 0.35f;
        public const int MaxTornadoes = 4;

        // Slow turn and swing of the prevailing wind: a pure function of time, so every machine gets the same.
        public static float2 Prevail(float2 wind, double time, float degrees, float swing, float seconds)
        {
            double turn = time * (2d * math.PI_DBL) / math.max(seconds, 1f);
            float veer = (float)(math.sin(turn) + 0.5d * math.sin(turn * 2.7d + 1.3d)) * (1f / 1.5f);
            float gain = 1f + swing * (float)math.sin(turn * 1.7d + 0.6d);
            math.sincos(math.radians(degrees) * veer, out float s, out float c);
            return new float2(c * wind.x - s * wind.y, s * wind.x + c * wind.y) * gain;
        }

        // Share of the life of a charged cell during which its updraft draws air in.
        public static float Updraft(float age, float life)
        {
            if (!(life > 0f) || age <= 0f || age >= life) return 0f;
            float u = age / life;
            return math.smoothstep(0f, 0.12f, u) * (1f - math.smoothstep(0.35f, 0.6f, u));
        }

        public static float Chill(float dayPhase, float coldestPhase, float width)
        {
            float d = math.abs(math.frac(dayPhase - coldestPhase + 1.5f) - 0.5f) / math.max(width, 1e-3f);
            return math.exp(-0.5f * d * d);
        }

        // Clouds keep the heat of the ground: under them the air holds more water at night.
        public static float Saturation(float warm, float cold, float chill, float cover, float blanket)
            => math.lerp(warm, cold, math.saturate(chill * (1f - blanket * cover)));

        public static float FogStep(float fog, float humidity, float saturation, float chill, float wind, float dt,
            float grow, float burn, float calm, float mix, float dry)
        {
            float excess = humidity - saturation;
            float gain = grow * math.max(excess, 0f) * (1f - fog);
            float loss = fog * (burn * (1f - chill) + mix * math.max(wind - calm, 0f) + dry * math.max(-excess, 0f));
            return math.saturate(fog + (gain - loss) * dt);
        }

        // Converging air spins up the way a skater does, spreading air spins down.
        public static float SpinStep(float spin, float divergence, float background, float stretch, float decay, float limit, float dt)
        {
            float next = spin - (spin + background) * divergence * stretch * dt;
            return math.clamp(next * math.exp(-dt / math.max(decay, 0.1f)), 0f, limit);
        }

        public static float2 Vortex(float2 offset, float core, float speed)
        {
            float x = math.length(offset) / math.max(core, 0.1f);
            if (x <= 1e-4f || x >= VortexReach) return float2.zero;

            float2 outward = math.normalize(offset);
            float2 around = new float2(-outward.y, outward.x);
            float magnitude = speed * 2f * x / (1f + x * x) * math.saturate((VortexReach - x) / (VortexReach - 1f));
            return (around - outward * VortexInflow) * magnitude;
        }

        // Damage of one step of a vortex that crossed from a to b: a fast one touches a place for less than the step.
        public static float VortexDamage(float2 p, float2 a, float2 b, float radius, float damagePerSecond, float step)
        {
            float2 path = b - a;
            float length = math.length(path);
            float along = length > 1e-3f ? math.saturate(math.dot(p - a, path) / (length * length)) : 0f;
            float share = length > 2f * radius ? 2f * radius / length : 1f;
            return damagePerSecond * step * share * WeatherMath.Falloff(math.distance(p, a + path * along), radius);
        }
    }
}
