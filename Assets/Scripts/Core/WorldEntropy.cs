using Unity.Mathematics;

namespace TheRavine.Base
{
    // Global world entropy (0 = calm early world, 1 = escalated disasters; values above 1 stay allowed for late acts).
    public static class WorldEntropy
    {
        public static float Current { get; private set; }

        public static void Set(float value)
        {
            Current = math.isfinite(value) ? math.max(0f, value) : 0f;
        }

        public static void Add(float delta)
        {
            if (math.isfinite(delta)) Set(Current + delta);
        }

        public static void Reset() => Current = 0f;

        // 0 at or below threshold; rises linearly to 1 at entropy 1 and keeps climbing above 1.
        public static float Ramp(float entropy, float threshold)
        {
            if (threshold >= 1f) return 0f;
            return math.max(0f, (entropy - threshold) / math.max(1f - threshold, 1e-4f));
        }

        public static float Lerp(float low, float high, float entropy)
            => math.lerp(low, high, math.saturate(entropy));
    }
}
