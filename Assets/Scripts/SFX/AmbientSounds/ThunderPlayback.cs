using UnityEngine;
using TheRavine.SFX.Audio;
using TheRavine.ViewControl;

namespace TheRavine.SFX.AmbientSounds
{
    public sealed class ThunderPlayback
    {
        private struct Strike
        {
            public AudioClip Clip;
            public Vector3 Position;
            public float Strength;
            public bool Close;
            public double Due;
        }

        private const float SpeedOfSound = 343f;
        private const float MinimumDelay = 0.08f;
        private const int Capacity = 256;
        private readonly Strike[] pending = new Strike[Capacity];
        private readonly AudioHandle[] active = new AudioHandle[VoiceBudget.MaxSlots];
        private int count;

        public static double DelayFor(float distance)
            => Mathf.Max(MinimumDelay, distance / SpeedOfSound);

        public static float DistanceGain(float distance, float fadeDistance)
        {
            float gain = 1f - Mathf.Clamp01(distance / Mathf.Max(1f, fadeDistance));
            return gain * gain;
        }

        public static bool IsCloseStrike(Vector3 position, Vector3 listener, float closeDistance, bool grounded, int chunkSize)
        {
            if ((position - listener).sqrMagnitude <= closeDistance * closeDistance) return true;
            if (!grounded || chunkSize <= 0) return false;

            int x = Mathf.FloorToInt(position.x / chunkSize) - Mathf.FloorToInt(listener.x / chunkSize);
            int z = Mathf.FloorToInt(position.z / chunkSize) - Mathf.FloorToInt(listener.z / chunkSize);
            return Mathf.Abs(x) <= 1 && Mathf.Abs(z) <= 1;
        }

        public void Enqueue(ThunderSettings settings, Vector3 position, Vector3 listener, float strength, bool grounded, int chunkSize)
        {
            if (settings == null || settings.Volume <= 0f) return;
            float distance = Vector3.Distance(position, listener);
            if (!(distance < settings.FadeDistance)) return;
            bool near = IsCloseStrike(position, listener, settings.CloseDistance, grounded, chunkSize);
            AudioClip clip = near ? settings.Close
                : distance < settings.DistantRollDistance ? settings.Rolling : settings.Distant;
            if (clip == null) clip = settings.Distant != null ? settings.Distant : settings.Rolling;
            if (clip == null) return;

            var strike = new Strike
            {
                Clip = clip,
                Position = position,
                Strength = strength,
                Close = near,
                Due = AudioSettings.dspTime + DelayFor(distance)
            };
            if (count == pending.Length && strike.Due >= pending[count - 1].Due) return;
            int index = Mathf.Min(count, pending.Length - 1);
            while (index > 0 && pending[index - 1].Due > strike.Due)
            {
                pending[index] = pending[index - 1];
                index--;
            }
            pending[index] = strike;
            if (count < pending.Length) count++;
        }

        public void Update(AudioService service, ThunderSettings settings, Vector3 listener)
        {
            if (count == 0 || AudioListener.pause) return;
            double now = AudioSettings.dspTime;
            int elapsed = 0;
            while (elapsed < count && pending[elapsed].Due <= now)
            {
                ref readonly Strike strike = ref pending[elapsed++];
                Vector3 direction = strike.Position - listener;
                float gain = DistanceGain(direction.magnitude, settings.FadeDistance);
                if (gain <= 0f) continue;

                var config = AudioPlayConfig.Default(strike.Clip);
                config.Volume = settings.Volume * gain * Mathf.Lerp(0.7f, 1f, strike.Strength);
                config.Category = VoiceCategory.Ambience;
                config.Protection = strike.Close ? VoiceProtection.Critical : VoiceProtection.None;
                config.Score = strike.Close ? 0.9f : Mathf.Lerp(0.2f, 0.55f, gain);
                direction.y = 0f;
                config.StereoPan = Vector3.Dot(direction.normalized, ViewOrientation.YawRotation * Vector3.right) * 0.65f;

                AudioHandle handle = service.Play(AudioChannel.SFX, config);
                if (!handle.IsValid) continue;
                for (int i = 0; i < active.Length; i++)
                {
                    if (active[i].IsValid) continue;
                    active[i] = handle;
                    break;
                }
            }
            if (elapsed == 0) return;
            count -= elapsed;
            System.Array.Copy(pending, elapsed, pending, 0, count);
            System.Array.Clear(pending, count, elapsed);
        }

        public void Stop(AudioService service)
        {
            if (service != null)
                for (int i = 0; i < active.Length; i++)
                    service.Stop(active[i]);
            System.Array.Clear(active, 0, active.Length);
            System.Array.Clear(pending, 0, count);
            count = 0;
        }
    }
}
