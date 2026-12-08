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
            public float Gain;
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

        public void Enqueue(ThunderSettings settings, Vector3 position, Vector3 listener, float strength, bool grounded)
        {
            if (settings == null || settings.Volume <= 0f) return;
            float distance = Vector3.Distance(position, listener);
            if (float.IsNaN(distance) || float.IsInfinity(distance)) return;
            bool near = grounded && distance <= settings.CloseDistance;
            AudioClip clip = near ? settings.Close : settings.Distant;
            if (clip == null) clip = near ? settings.Distant : settings.Close;
            if (clip == null) return;

            var strike = new Strike
            {
                Clip = clip,
                Position = position,
                Gain = settings.Volume * Mathf.Lerp(settings.MinimumGain, 1f, 1f - distance / Mathf.Max(1f, settings.FadeDistance))
                    * Mathf.Lerp(0.7f, 1f, strength),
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

        public void Update(AudioService service, Vector3 listener)
        {
            if (count == 0 || AudioListener.pause) return;
            double now = AudioSettings.dspTime;
            int played = 0;
            while (played < count && pending[played].Due <= now)
            {
                ref readonly Strike strike = ref pending[played];
                var config = AudioPlayConfig.Default(strike.Clip);
                config.Volume = strike.Gain;
                config.Category = VoiceCategory.Ambience;
                config.Protection = VoiceProtection.Critical;
                config.Score = 0.9f;
                Vector3 direction = strike.Position - listener;
                direction.y = 0f;
                config.StereoPan = Vector3.Dot(direction.normalized, ViewOrientation.YawRotation * Vector3.right) * 0.65f;

                AudioHandle handle = service.Play(AudioChannel.SFX, config);
                if (!handle.IsValid) break;
                for (int i = 0; i < active.Length; i++)
                {
                    if (active[i].IsValid) continue;
                    active[i] = handle;
                    break;
                }
                played++;
            }
            if (played == 0) return;
            count -= played;
            System.Array.Copy(pending, played, pending, 0, count);
            System.Array.Clear(pending, count, played);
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
