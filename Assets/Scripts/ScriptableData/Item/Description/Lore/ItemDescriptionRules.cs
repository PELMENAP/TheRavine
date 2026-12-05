using System;

namespace TheRavine.Lore
{
    [Serializable]
    public struct LensLabel
    {
        public string lens;
        public string label;
    }

    [Serializable]
    public sealed class ItemDescriptionRules
    {
        public float expertThreshold = 0.8f;
        public float familiarThreshold = 0.5f;
        public float heardThreshold = 0.2f;

        public float doubtDryThreshold = 0.8f;
        public float doubtHintThreshold = 0.5f;
        public float doubtQuestionThreshold = 0.2f;

        public int maxFacets = 2;
        public int cacheSize = 64;

        public string[] hedges = { "maybe", "probably", "I guess" };
        public string[] connectors = { "Also:", "Besides:", "And:" };
        public string[] rumorSources =
        {
            "in nest-memory,",
            "they say,",
            "among townsfolk,",
            "to believers,",
            "as the old ones tell it,"
        };
        public string[] purposeQuestions =
        {
            "What is this thing even for?",
            "What would anyone do with this thing?",
            "Is this thing meant for something?"
        };
        public string[] existentialQuestions =
        {
            "Why does a thing like this exist at all?",
            "What is the point of any thing?",
            "Why is there anything rather than nothing?"
        };
        public LensLabel[] lensLabels =
        {
            new LensLabel { lens = LoreVocabulary.Hungry, label = "To a hungry belly" },
            new LensLabel { lens = LoreVocabulary.Wary, label = "To a wary eye" },
            new LensLabel { lens = LoreVocabulary.Curious, label = "To a curious paw" },
            new LensLabel { lens = LoreVocabulary.Handy, label = "To a handy paw" },
            new LensLabel { lens = LoreVocabulary.Elder, label = "To an elder" }
        };
        public string neutralLensLabel = "To one who looks";

        public const int TierExpert = 3;
        public const int TierFamiliar = 2;
        public const int TierHeard = 1;
        public const int TierLayman = 0;

        public const int DoubtDry = 3;
        public const int DoubtHint = 2;
        public const int DoubtQuestions = 1;
        public const int DoubtExistential = 0;

        public int ExpertiseTier(float expertise)
        {
            if (expertise >= expertThreshold) return TierExpert;
            if (expertise >= familiarThreshold) return TierFamiliar;
            if (expertise >= heardThreshold) return TierHeard;
            return TierLayman;
        }

        public int DoubtTier(float doubt)
        {
            if (doubt >= doubtDryThreshold) return DoubtDry;
            if (doubt >= doubtHintThreshold) return DoubtHint;
            if (doubt >= doubtQuestionThreshold) return DoubtQuestions;
            return DoubtExistential;
        }

        public string LensLabelFor(string lens)
        {
            if (lensLabels != null && !string.IsNullOrEmpty(lens))
            {
                for (int i = 0; i < lensLabels.Length; i++)
                {
                    if (string.Equals(lensLabels[i].lens, lens, StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(lensLabels[i].label))
                        return lensLabels[i].label;
                }
            }
            return string.IsNullOrWhiteSpace(neutralLensLabel) ? "To one who looks" : neutralLensLabel;
        }
    }
}
