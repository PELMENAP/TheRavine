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
        [Tooltip("Metres of full loudness, from there it fades evenly to silence at the radius. Zero: a quiet sound that drops quickly.")]
        [Min(0f)] public float NearDistance;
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
                    profile.Radius = 30f;
                    profile.Priority = 0.35f;
                    profile.Cooldown = 0.18f;
                    break;
                case SoundCue.Land:
                    profile.Radius = 40f;
                    profile.Priority = 0.55f;
                    profile.IntensityFloor = 0.1f;
                    profile.Cooldown = 0.25f;
                    break;
                case SoundCue.BodyImpact:
                    profile.Radius = 55f;
                    profile.Priority = 0.8f;
                    profile.Cooldown = 0.15f;
                    profile.Family = SoundCue.Damage;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.Gather:
                    profile.Radius = 32f;
                    profile.Priority = 0.6f;
                    profile.Cooldown = 0.2f;
                    break;
                case SoundCue.PlaceBlock:
                    profile.Radius = 38f;
                    profile.Priority = 0.65f;
                    profile.Cooldown = 0.2f;
                    break;
                case SoundCue.WaterRipple:
                    profile.Radius = 22f;
                    profile.Priority = 0.3f;
                    profile.IntensityFloor = 0.05f;
                    profile.Cooldown = 0.48f;
                    break;
                case SoundCue.Attack:
                    profile.Radius = 52f;
                    profile.Priority = 0.72f;
                    profile.IntensityFloor = 0.25f;
                    profile.Cooldown = 0.18f;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.Damage:
                    profile.Radius = 55f;
                    profile.Priority = 0.85f;
                    profile.IntensityFloor = 0.3f;
                    profile.Cooldown = 0.22f;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.Burn:
                    profile.Radius = 45f;
                    profile.Priority = 0.78f;
                    profile.IntensityFloor = 0.25f;
                    profile.Cooldown = 0.45f;
                    profile.Family = SoundCue.Damage;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.WindHit:
                    profile.Radius = 60f;
                    profile.NearDistance = 8f;
                    profile.Priority = 0.82f;
                    profile.IntensityFloor = 0.25f;
                    profile.Cooldown = 0.35f;
                    profile.Family = SoundCue.Damage;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.LightningHit:
                    profile.Radius = 90f;
                    profile.NearDistance = 15f;
                    profile.Priority = 0.95f;
                    profile.IntensityFloor = 0.5f;
                    profile.Cooldown = 0.2f;
                    profile.Family = SoundCue.Damage;
                    profile.IgnoreLevel = true;
                    break;
                case SoundCue.Eat:
                    profile.Radius = 22f;
                    profile.Priority = 0.45f;
                    profile.Cooldown = 0.6f;
                    break;
                case SoundCue.Breath:
                    profile.Radius = 14f;
                    profile.Priority = 0.3f;
                    profile.Cooldown = 3f;
                    break;
                case SoundCue.Break:
                    profile.Radius = 42f;
                    profile.Priority = 0.65f;
                    profile.Cooldown = 0.2f;
                    break;
                case SoundCue.Build:
                    profile.Radius = 45f;
                    profile.Priority = 0.65f;
                    profile.Cooldown = 0.3f;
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
        public float NearDistance;
        public float Raw;
        public SoundCue Cue;
    }
}
