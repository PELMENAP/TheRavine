using System;
using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    [Serializable]
    public sealed class BirdCallSettings
    {
        public AudioClip[] Clips;
        [Range(0f, 1f)] public float Volume = 0.78f;
        [Min(2f)] public float Radius = 120f;
        [Min(1f)] public float NearDistance = 28f;
        [Min(0.1f)] public float MinInterval = 2.5f;
        [Min(0.1f)] public float MaxInterval = 6f;
        [Range(0f, 1f)] public float NightActivity = 0.12f;
        [Range(0f, 1f)] public float WindActivityLoss = 0.75f;
    }
}
