using UnityEngine;
using TheRavine.SFX.Audio;

namespace TheRavine.SFX.AmbientSounds
{
    public sealed class ParametricAmbience
    {
        private AmbienceGate wind;
        private AmbienceGate fire;
        private AudioHandle windVoice;
        private AudioHandle fireVoice;
        private Vector3 firePosition;
        private Vector3 fireGoal;
        private float averageWind;
        private bool hasAverageWind;

        public float WindLevel => wind.Level;
        public float FireLevel => fire.Level;
        public bool WindOn => wind.On;
        public bool FireOn => fire.On;

        public void Evaluate(AmbientLibrary library, IAmbientEnvironment environment, bool hasListener, Vector3 listener,
            float interval = 0.25f)
        {
            WindLoop windLoop = library.Wind;
            bool canPlayWind = windLoop.Clip != null && hasListener;
            float windValue = 0f;
            if (canPlayWind && environment != null && environment.TryReadWind(listener, out float speed, out float exposure))
            {
                if (!hasAverageWind) averageWind = speed;
                hasAverageWind = true;
                float gust = Mathf.Max(0f, speed - averageWind);
                averageWind = Mathf.Lerp(averageWind, speed, 1f - Mathf.Exp(-interval / Mathf.Max(0.1f, windLoop.GustMemory)));
                windValue = Mathf.Clamp01(Mathf.Lerp(gust, speed, exposure) / Mathf.Max(0.1f, windLoop.FullSpeed));
            }
            else hasAverageWind = false;
            wind.Evaluate(windValue, windLoop.OnThreshold, windLoop.OffThreshold);

            FireLoop fireLoop = library.Fire;
            float fireValue = 0f;
            if (fireLoop.Clip != null && hasListener && environment != null &&
                environment.TryReadFire(listener, fireLoop.Radius, out Vector3 center, out float distance))
            {
                fireValue = Mathf.Clamp01(1f - distance / Mathf.Max(0.1f, fireLoop.Radius));
                fireGoal = center;
                if (!fire.Active) firePosition = center;
            }
            fire.Evaluate(fireValue, fireLoop.OnThreshold, fireLoop.OffThreshold);
        }

        public void Advance(float dt, AmbientLibrary library, AudioService service)
        {
            if (service == null) return;

            WindLoop windLoop = library.Wind;
            wind.Advance(dt, windLoop.Attack, windLoop.Release);
            if (wind.Active && windLoop.Clip != null)
            {
                if (!windVoice.IsValid)
                {
                    var config = AudioPlayConfig.Default(windLoop.Clip);
                    config.Volume = 0f;
                    config.Loop = true;
                    config.Category = VoiceCategory.Ambience;
                    windVoice = service.Play(AudioChannel.SFX, config);
                }
                if (windVoice.IsValid)
                    windVoice.Source.volume = wind.Level * windLoop.Volume;
            }
            else if (windVoice.IsValid)
            {
                service.Stop(windVoice);
                windVoice = default;
            }

            FireLoop fireLoop = library.Fire;
            fire.Advance(dt, fireLoop.Attack, fireLoop.Release);
            if (fire.Active && fireLoop.Clip != null)
            {
                firePosition = Vector3.Lerp(firePosition, fireGoal, 1f - Mathf.Exp(-dt * 3f));
                if (!fireVoice.IsValid)
                {
                    var config = AudioPlayConfig.Default(fireLoop.Clip);
                    config.Volume = 0f;
                    config.Loop = true;
                    config.Is3D = true;
                    config.Position = firePosition;
                    config.MinDistance = 2f;
                    config.MaxDistance = fireLoop.Radius;
                    config.Category = VoiceCategory.Ambience;
                    fireVoice = service.Play(AudioChannel.SFX, config);
                }
                if (fireVoice.IsValid)
                {
                    fireVoice.Source.volume = fire.Level * fireLoop.Volume;
                    fireVoice.Source.transform.position = firePosition;
                }
            }
            else if (fireVoice.IsValid)
            {
                service.Stop(fireVoice);
                fireVoice = default;
            }
        }

        public void Stop(AudioService service)
        {
            if (service != null)
            {
                service.Stop(windVoice);
                service.Stop(fireVoice);
            }
            windVoice = default;
            fireVoice = default;
            wind.Reset();
            hasAverageWind = false;
            fire.Reset();
        }
    }
}
