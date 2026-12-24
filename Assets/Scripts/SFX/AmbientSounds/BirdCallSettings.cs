using System;
using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    [Serializable]
    public sealed class BirdCallSettings
    {
        public AudioClip[] Clips;
        [Range(0f, 1f)] public float Volume = 0.78f;
        [Min(2f)] public float Radius = 260f;
        [Min(1f)] public float NearDistance = 50f;
        [Min(0.1f)] public float MinInterval = 2.5f;
        [Min(0.1f)] public float MaxInterval = 6f;
        [Range(0f, 1f)] public float NightActivity = 0.12f;
        [Range(0f, 1f)] public float WindActivityLoss = 0.75f;
        [Header("Fire Alarm")]
        [Min(1)] public int AlarmVoices = 4;
        [Min(0.05f)] public float AlarmStagger = 0.18f;
        [Min(0.2f)] public float AlarmCooldown = 1.6f;
    }
}
