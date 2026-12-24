using System;
using UnityEngine;
using TheRavine.SFX.Audio;

namespace TheRavine.SFX.AmbientSounds
{
    [Serializable]
    public class AmbienceLoop
    {
        public AudioClip Clip;
        [Range(0f, 1f)] public float Volume = 0.5f;
        [Tooltip("Metres to the source at which it falls silent. Zero is a sound without a place, heard all around.")]
        [Min(0f)] public float Radius;
        [Range(0f, 360f)] public float Spread = 60f;
        [Range(0f, 1f)] public float OnThreshold = 0.05f;
        [Range(0f, 1f)] public float OffThreshold = 0.02f;
        [Min(0.05f)] public float Attack = 1.5f;
        [Min(0.05f)] public float Release = 3f;
    }

    // One loop that follows a value of the world. The value already holds the distance, so the source itself only gives the direction.
    public struct AmbienceLoopVoice
    {
        private const float FollowRate = 3f;

        private AmbienceGate gate;
        private AudioHandle voice;
        private Vector3 position;
        private Vector3 goal;

        public float Level => gate.Level;
        public bool On => gate.On;

        public void Evaluate(AmbienceLoop loop, float value, Vector3 center = default)
        {
            if (value > 0f)
            {
                goal = center;
                if (!gate.Active) position = center;
            }
            gate.Evaluate(loop.Clip != null ? Mathf.Clamp01(value) : 0f, loop.OnThreshold, loop.OffThreshold);
        }

        public void Advance(float dt, AmbienceLoop loop, float score, AudioService service)
        {
            gate.Advance(dt, loop.Attack, loop.Release);
            if (!gate.Active || loop.Clip == null)
            {
                Release(service);
                return;
            }

            position = Vector3.Lerp(position, goal, 1f - Mathf.Exp(-dt * FollowRate));
            if (!voice.IsValid)
            {
                var config = AudioPlayConfig.Default(loop.Clip);
                config.Volume = 0f;
                config.Loop = true;
                config.Category = VoiceCategory.Ambience;
                config.Score = score;
                if (loop.Radius > 0f)
                {
                    config.Is3D = true;
                    config.Position = position;
                    config.MinDistance = loop.Radius;
                    config.MaxDistance = loop.Radius * 2f;
                    config.LinearRolloff = true;
                    config.Spread = loop.Spread;
                }
                voice = service.Play(AudioChannel.SFX, config);
            }
            if (!voice.IsValid) return;
            voice.Source.volume = gate.Level * loop.Volume;
            if (loop.Radius > 0f) voice.Source.transform.position = position;
        }

        public void Stop(AudioService service)
        {
            Release(service);
            gate.Reset();
        }

        private void Release(AudioService service)
        {
            if (voice.IsValid && service != null) service.Stop(voice);
            voice = default;
        }
    }
}
