using System;
using UnityEngine;

namespace TheRavine.SFX.Audio
{
    [Serializable]
    public sealed class VoiceBudgetSettings
    {
        [Min(0)] public int headroom = 4;
        [Range(0f, 0.5f)] public float replaceMargin = 0.05f;
        [Min(0)] public int prewarm = 24;
        public VoiceCategoryRule[] rules = DefaultRules();

        public static VoiceCategoryRule[] DefaultRules() => new[]
        {
            new VoiceCategoryRule(VoiceCategory.Ui, 3, 6, 2, 0.9f),
            new VoiceCategoryRule(VoiceCategory.Music, 2, 4, 0, 0.8f),
            new VoiceCategoryRule(VoiceCategory.Speech, 4, 8, 0, 0.7f),
            new VoiceCategoryRule(VoiceCategory.World, 6, 16, 2, 0.5f),
            new VoiceCategoryRule(VoiceCategory.Cluster, 2, 6, 0, 0.4f),
            new VoiceCategoryRule(VoiceCategory.Ambience, 3, 14, 0, 0.3f),
        };
    }
}
