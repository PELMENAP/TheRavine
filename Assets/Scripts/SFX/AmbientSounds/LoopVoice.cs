using TheRavine.SFX.Audio;

namespace TheRavine.SFX.AmbientSounds
{
    // Order of the ambient voices. The steady loops stay within the replace margin of the budget, so none of them pushes out another;
    // foliage and crickets give way first.
    public static class AmbienceScore
    {
        public const float Tornado = 0.55f;
        public const float Blaze = 0.5f;
        public const float WildWind = 0.42f;
        public const float Fire = 0.4f;
        public const float Rain = 0.38f;
        public const float Wind = 0.36f;
        public const float Stream = 0.36f;
        public const float Rockfall = 0.34f;
        // Further voices of a flock: they only take a free place.
        public const float Extra = 0.3f;
        public const float Foliage = 0.28f;
        public const float Crickets = 0.26f;
    }

    // The voice of a loop. After a refusal, or when another sound took its place, it waits before it asks the budget again.
    public struct LoopVoice
    {
        public const float RetrySeconds = 1f;

        private AudioHandle handle;
        private float wait;
        private bool held;

        public bool IsValid => handle.IsValid;
        public UnityEngine.AudioSource Source => handle.Source;

        public bool ShouldStart(float dt)
        {
            if (handle.IsValid) return false;
            if (held) Defer();
            if (wait > 0f) wait -= dt;
            return wait <= 0f;
        }

        public bool Start(AudioService service, in AudioPlayConfig config)
        {
            handle = service.Play(AudioChannel.SFX, config);
            held = handle.IsValid;
            if (!held) Defer();
            return held;
        }

        public void Stop(AudioService service)
        {
            if (service != null) service.Stop(handle);
            this = default;
        }

        private void Defer()
        {
            held = false;
            wait = RetrySeconds;
        }
    }
}
