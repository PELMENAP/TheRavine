using System;
using UnityEngine;

namespace TheRavine.SFX.Audio
{
    [Serializable]
    public sealed class SoundCueEntry
    {
        public SoundCue Cue;
        public SoundSurface Surface;
        public AudioClip[] Clips;
        [Min(0f)] public float Gain = 1f;
        [Min(0.1f)] public float PitchMin = 0.95f;
        [Min(0.1f)] public float PitchMax = 1.05f;
        [Range(-1f, 1f)] public float SizePitch;
        [Range(-1f, 1f)] public float SizeGain;
        [Range(-1f, 1f)] public float SpeedPitch;
        [Range(-1f, 1f)] public float SpeedGain;

        public bool HasClips
        {
            get
            {
                if (Clips == null) return false;
                for (int i = 0; i < Clips.Length; i++)
                    if (Clips[i] != null) return true;
                return false;
            }
        }

        public AudioClip Pick(int roll)
        {
            if (Clips == null || Clips.Length == 0) return null;
            int start = roll % Clips.Length;
            if (start < 0) start += Clips.Length;
            for (int i = 0; i < Clips.Length; i++)
            {
                AudioClip clip = Clips[(start + i) % Clips.Length];
                if (clip != null) return clip;
            }
            return null;
        }
    }

    [Serializable]
    public sealed class SoundCueProfile
    {
        public SoundCue Cue;
        [Min(1f)] public float Radius = 24f;
        [Range(0f, 1f)] public float Priority = 0.5f;
        [Range(0f, 1f)] public float IntensityFloor = 0.35f;
        [Min(0f)] public float Cooldown = 0.15f;
        public SoundCue Family;
        public bool IgnoreLevel;

        public SoundCue FamilyOrSelf => Family != SoundCue.None ? Family : Cue;

        public static SoundCueProfile Default(SoundCue cue)
        {
            var profile = new SoundCueProfile { Cue = cue };
            switch (cue)
            {
                case SoundCue.Footstep:
                    profile.Radius = 18f;
                    profile.Priority = 0.35f;
                    profile.Cooldown = 0.18f;
                    break;
                case SoundCue.Land:
                    profile.Radius = 24f;
                    profile.Priority = 0.55f;
                    profile.IntensityFloor = 0.1f;
                    profile.Cooldown = 0.25f;
                    break;
                case SoundCue.BodyImpact:
                    profile.Radius = 30f;
                    profile.Priority = 0.8f;
                    profile.Cooldown = 0.15f;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.Gather:
                    profile.Radius = 20f;
                    profile.Priority = 0.6f;
                    profile.Cooldown = 0.2f;
                    break;
                case SoundCue.PlaceBlock:
                    profile.Radius = 24f;
                    profile.Priority = 0.65f;
                    profile.Cooldown = 0.2f;
                    break;
                case SoundCue.WaterRipple:
                    profile.Radius = 14f;
                    profile.Priority = 0.4f;
                    profile.IntensityFloor = 0.12f;
                    profile.Cooldown = 0.32f;
                    break;
            }
            return profile;
        }
    }

    public struct SoundCueChoice
    {
        public int Entry;
        public SFXType Legacy;
        public float Gain;
        public bool IsLegacy => Entry < 0;
    }

    public struct SoundCuePlay
    {
        public AudioClip Clip;
        public float Volume;
        public float Pitch;
        public float Radius;
        public float Raw;
        public SoundCue Cue;
    }
}
