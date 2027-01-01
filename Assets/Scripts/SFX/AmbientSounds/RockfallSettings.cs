using System;
using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    [Serializable]
    public sealed class RockfallSettings
    {
        public AudioClip[] Clips;
        [Range(0f, 1f)] public float Volume = 0.55f;
        [Min(2f)] public float Radius = 180f;
        [Min(1f)] public float MinInterval = 45f;
        [Min(1f)] public float MaxInterval = 140f;
        [Tooltip("Share of the interval that is left in the heaviest rain")]
        [Range(0.05f, 1f)] public float RainInterval = 0.35f;
    }
}
