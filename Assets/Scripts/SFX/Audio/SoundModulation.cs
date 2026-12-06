namespace TheRavine.SFX.Audio
{
    public static class SoundModulation
    {
        public const float PitchFloor = 0.5f;
        public const float PitchCeiling = 2f;

        public static float Pitch(float basePitch, SoundCueEntry entry, float size, float speed)
        {
            float factor = 1f + entry.SizePitch * (size - SoundRequest.NeutralBody) * 2f
                + entry.SpeedPitch * (speed - SoundRequest.NeutralBody) * 2f;
            float pitch = basePitch * factor;
            return pitch < PitchFloor ? PitchFloor : pitch > PitchCeiling ? PitchCeiling : pitch;
        }

        public static float Volume(float gain, SoundCueEntry entry, SoundCueProfile profile, float intensity, float size, float speed)
        {
            float level = VoiceBudget.ClampScore(intensity);
            float shaped = profile.IntensityFloor + (1f - profile.IntensityFloor) * level;
            float factor = 1f + entry.SizeGain * (size - SoundRequest.NeutralBody) * 2f
                + entry.SpeedGain * (speed - SoundRequest.NeutralBody) * 2f;
            float volume = gain * shaped * (factor < 0f ? 0f : factor);
            return volume < 0f ? 0f : volume > 1f ? 1f : volume;
        }
    }
}
