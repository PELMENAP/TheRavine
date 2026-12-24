using UnityEngine;
using TheRavine.SFX.Audio;

namespace TheRavine.SFX.AmbientSounds
{
    public sealed class ParametricAmbience
    {
        private AmbienceGate wind;
        private AmbienceGate fire;
        private AmbienceGate tornado;
        private AmbienceGate wildWind;
        private AudioHandle windVoice;
        private AudioHandle fireVoice;
        private AudioHandle tornadoVoice;
        private AudioHandle wildWindVoice;
        private Vector3 firePosition;
        private Vector3 fireGoal;
        private Vector3 tornadoPosition;
        private Vector3 tornadoGoal;
        private Vector3 wildWindPosition;
        private Vector3 wildWindGoal;
        private float averageWind;
        private bool hasAverageWind;

        public float WindLevel => wind.Level;
        public float FireLevel => fire.Level;
        public float TornadoLevel => tornado.Level;
        public float WildWindLevel => wildWind.Level;
        public bool WindOn => wind.On;
        public bool FireOn => fire.On;
        public bool TornadoOn => tornado.On;
        public bool WildWindOn => wildWind.On;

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

            VortexLoop tornadoLoop = library.Tornado;
            float tornadoValue = 0f;
            if (ResolveClip(tornadoLoop, windLoop) != null && hasListener && environment != null &&
                environment.TryReadTornado(listener, tornadoLoop.Radius, out Vector3 tCenter, out float tDistance, out float tStrength))
            {
                tornadoValue = Mathf.Clamp01((1f - tDistance / Mathf.Max(0.1f, tornadoLoop.Radius)) * Mathf.Clamp01(tStrength));
                tornadoGoal = tCenter;
                if (!tornado.Active) tornadoPosition = tCenter;
            }
            tornado.Evaluate(tornadoValue, tornadoLoop.OnThreshold, tornadoLoop.OffThreshold);

            VortexLoop wildLoop = library.WildWind;
            float wildValue = 0f;
            if (ResolveClip(wildLoop, windLoop) != null && hasListener && environment != null &&
                environment.TryReadWildWind(listener, wildLoop.Radius, out Vector3 wCenter, out float wDistance))
            {
                wildValue = Mathf.Clamp01(1f - wDistance / Mathf.Max(0.1f, wildLoop.Radius));
                wildWindGoal = wCenter;
                if (!wildWind.Active) wildWindPosition = wCenter;
            }
            wildWind.Evaluate(wildValue, wildLoop.OnThreshold, wildLoop.OffThreshold);
        }

        private static AudioClip ResolveClip(VortexLoop loop, WindLoop windLoop)
            => loop.Clip != null ? loop.Clip : (loop.UseWindFallback ? windLoop.Clip : null);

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
                {
                    windVoice.Source.volume = wind.Level * windLoop.Volume;
                    windVoice.Source.pitch = Mathf.Lerp(0.9f, 1.18f, wind.Level);
                }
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
                    config.MinDistance = 4f;
                    config.MaxDistance = fireLoop.Radius;
                    config.Category = VoiceCategory.Ambience;
                    fireVoice = service.Play(AudioChannel.SFX, config);
                }
                if (fireVoice.IsValid)
                {
                    fireVoice.Source.volume = fire.Level * fireLoop.Volume;
                    fireVoice.Source.pitch = Mathf.Lerp(0.94f, 1.08f, fire.Level);
                    fireVoice.Source.transform.position = firePosition;
                }
            }
            else if (fireVoice.IsValid)
            {
                service.Stop(fireVoice);
                fireVoice = default;
            }

            AdvanceVortex(dt, library.Tornado, windLoop, ref tornado, ref tornadoVoice, ref tornadoPosition, tornadoGoal, service, 0.55f);
            AdvanceVortex(dt, library.WildWind, windLoop, ref wildWind, ref wildWindVoice, ref wildWindPosition, wildWindGoal, service, 0.42f);
        }

        private static void AdvanceVortex(float dt, VortexLoop loop, WindLoop windLoop, ref AmbienceGate gate,
            ref AudioHandle voice, ref Vector3 position, Vector3 goal, AudioService service, float score)
        {
            AudioClip clip = ResolveClip(loop, windLoop);
            gate.Advance(dt, loop.Attack, loop.Release);
            if (gate.Active && clip != null)
            {
                position = Vector3.Lerp(position, goal, 1f - Mathf.Exp(-dt * 4f));
                float basePitch = loop.Clip != null ? 1f : loop.FallbackPitch;
                if (!voice.IsValid)
                {
                    var config = AudioPlayConfig.Default(clip);
                    config.Volume = 0f;
                    config.Pitch = basePitch;
                    config.Loop = true;
                    config.Is3D = true;
                    config.Position = position;
                    config.MinDistance = Mathf.Max(6f, loop.Radius * 0.1f);
                    config.MaxDistance = loop.Radius;
                    config.LinearRolloff = true;
                    config.Category = VoiceCategory.Ambience;
                    config.Protection = VoiceProtection.Protected;
                    config.Score = score;
                    voice = service.Play(AudioChannel.SFX, config);
                }
                if (voice.IsValid)
                {
                    voice.Source.volume = gate.Level * loop.Volume;
                    voice.Source.pitch = basePitch * Mathf.Lerp(0.92f, 1.15f, gate.Level);
                    voice.Source.transform.position = position;
                }
            }
            else if (voice.IsValid)
            {
                service.Stop(voice);
                voice = default;
            }
        }

        public void Stop(AudioService service)
        {
            if (service != null)
            {
                service.Stop(windVoice);
                service.Stop(fireVoice);
                service.Stop(tornadoVoice);
                service.Stop(wildWindVoice);
            }
            windVoice = default;
            fireVoice = default;
            tornadoVoice = default;
            wildWindVoice = default;
            wind.Reset();
            hasAverageWind = false;
            fire.Reset();
            tornado.Reset();
            wildWind.Reset();
        }
    }
}
