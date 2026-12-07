using System;

namespace TheRavine.SFX.Audio
{
    public static class SoundSalience
    {
        public static float Attenuation(float distance, float radius)
        {
            if (!(radius > 0f) || !(distance < radius)) return 0f;
            float t = 1f - (distance < 0f ? 0f : distance) / radius;
            return t * t;
        }

        public static float Raw(float semanticPriority, float intensity, float clipGain)
            => VoiceBudget.ClampScore(semanticPriority) * VoiceBudget.ClampScore(intensity) * Math.Max(0f, clipGain);

        public static float Score(float raw, float distance, float radius)
            => VoiceBudget.ClampScore(raw * Attenuation(distance, radius));
    }
}
