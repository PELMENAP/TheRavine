using System;
using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    [Serializable]
    public sealed class ThunderSettings
    {
        public AudioClip Close;
        public AudioClip Rolling;
        public AudioClip Distant;
        [Range(0f, 1f)] public float Volume = 0.74f;
        [Min(1f)] public float CloseDistance = 165f;
        [Min(1f)] public float DistantRollDistance = 450f;
        [Min(1f)] public float FadeDistance = 1000f;
    }
}
