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
        private AmbienceLoopVoice stream;
        private AmbienceLoopVoice rain;
        private AmbienceLoopVoice blaze;
        private AmbienceLoopVoice foliage;
        private AmbienceLoopVoice crickets;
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
        public bool StreamOn => stream.On;
        public bool RainOn => rain.On;
        public bool BlazeOn => blaze.On;
        public bool FoliageOn => foliage.On;
        public bool CricketsOn => crickets.On;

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

            EvaluateSurroundings(library, hasListener ? environment : null, listener);
        }

        private void EvaluateSurroundings(AmbientLibrary library, IAmbientEnvironment environment, Vector3 listener)
        {
            bool present = environment != null;

            AmbienceLoop loop = library.Stream;
            float value = 0f;
            Vector3 center = default;
            if (present && loop.Clip != null && environment.TryReadWater(listener, loop.Radius, out center, out float distance, out float flow))
                value = SoundSalience.Attenuation(distance, loop.Radius) * Mathf.Lerp(library.StillWater, 1f, flow);
            stream.Evaluate(loop, value, center);

            loop = library.Blaze;
            value = 0f;
            if (present && loop.Clip != null && environment.TryReadBlaze(listener, loop.Radius, out center, out float cells))
                value = Mathf.InverseLerp(library.BlazeCells.x, library.BlazeCells.y, cells);
            blaze.Evaluate(loop, value, center);

            float wet = present ? Mathf.Clamp01(environment.ReadRain(listener)) : 0f;
            rain.Evaluate(library.Rain, wet);

            loop = library.Foliage;
            value = 0f;
            if (present && loop.Clip != null && environment.TryReadWind(listener, out float speed, out _))
                value = Mathf.Clamp01(speed / Mathf.Max(0.1f, library.Wind.FullSpeed)) * environment.ReadGreenery(listener);
            foliage.Evaluate(loop, value);

            loop = library.Crickets;
            value = 0f;
            if (present && loop.Clip != null)
                value = environment.ReadNightLife(listener) * (1f - wet) * (1f - library.CricketWindLoss * WindLevel);
            crickets.Evaluate(loop, value);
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

            stream.Advance(dt, library.Stream, 0.36f, service);
            blaze.Advance(dt, library.Blaze, 0.5f, service);
            rain.Advance(dt, library.Rain, 0.38f, service);
            foliage.Advance(dt, library.Foliage, 0.28f, service);
            crickets.Advance(dt, library.Crickets, 0.26f, service);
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
            stream.Stop(service);
            rain.Stop(service);
            blaze.Stop(service);
            foliage.Stop(service);
            crickets.Stop(service);
        }
    }
}
