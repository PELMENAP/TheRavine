using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public sealed partial class SimulationRules
{
    public readonly partial struct RulesFrame
    {
        public float BiomeFertility(int biome) => BiomeValue(BiomeFertilityTable, biome, 1f);
        public float BiomeToxicity(int biome)  => BiomeValue(BiomeToxicityTable, biome, 0f);
        public FoodTraits TraitsOf(FoodKind kind) => kind switch
        {
            FoodKind.Toxic => FoodTraitsToxic,
            FoodKind.Large => FoodTraitsLarge,
            FoodKind.Meat  => FoodTraitsMeat,
            _              => FoodTraitsPlant,
        };
    }

    private readonly struct FrameDerived
    {
        public readonly int GradientConflictInterval;
        public readonly float NoveltyFastRate;
        public readonly float NoveltySlowRate;
        public readonly float RareActionChance;
        public readonly float SpeechLoudness;
        public readonly float SpeechMinRadiusFraction;
        public readonly float SpeechAttenuationExp;
        public readonly float SpeechFreshSeconds;
        public readonly float SpeechSyllableSeconds;
        public readonly float SpeechCooldown;
        public readonly float SpeechCreditWindow;
        public readonly float SpeechCreditBaselineAlpha;
        public readonly float SpeechDecodeLossWeight;
        public readonly float SpeechMuteFraction;
        public readonly int SpeechMeaningMinSamples;
        public readonly int SpeechMeaningWindow;
        public readonly float SpeechMeaningMinShare;
        public readonly float SpeechMeaningMinLift;
        public readonly float SpeechMeaningKeep;
        public readonly int EpsilonScheduleMode;
        public readonly float ActionTraceInvLogNorm;
        public readonly int AlarmCryToken;
        public readonly ulong EndogenousForbiddenMask;
        public readonly FixedList512Bytes<float3> BoidPlanMul;
        public readonly float4x4 WillForce;
        public readonly float3 BoidNightMul;
        public readonly float QuorumMaxDistance;
        public readonly FoodTraits FoodTraitsPlant;
        public readonly FoodTraits FoodTraitsToxic;
        public readonly FoodTraits FoodTraitsLarge;
        public readonly FoodTraits FoodTraitsMeat;
        public readonly int ObjectSenseRadius;
        public readonly float ObjectFuelHeatPerUnit;
        public readonly int FireSenseRadius;
        public readonly float[] PlanMinSecondsByPlan;
        public readonly float[] PlanMaxSecondsByPlan;
        public readonly float[] CasteAffinityLog;
        public readonly float[] UtilityWeights;
        public readonly int[] PlanCasteDomain;
        public readonly TheRavine.EntitySystem.Biosphere.BiosphereParams Biosphere;
        public readonly TheRavine.EntitySystem.Critters.CritterParams Critters;

        public FrameDerived(SimulationRules r)
        {
            Biosphere = r.BuildBiosphereParams();
            Critters = r.BuildCritterParams();
            GradientConflictInterval = math.max(r.gradientConflictInterval, 1);
            NoveltyFastRate = math.saturate(r.noveltyFastRate);
            NoveltySlowRate = math.saturate(r.noveltySlowRate);
            RareActionChance = math.saturate(r.rareActionChance);
            SpeechLoudness = math.clamp(r.speechLoudness, 0, 255);
            SpeechMinRadiusFraction = math.saturate(r.speechMinRadiusFraction);
            SpeechAttenuationExp = math.max(r.speechAttenuationExp, 0f);
            SpeechFreshSeconds = math.max(r.speechFreshSeconds, 1e-3f);
            SpeechSyllableSeconds = math.max(r.speechSyllableSeconds, 1e-3f);
            SpeechCooldown = math.max(r.speechCooldown, 0f);
            SpeechCreditWindow = math.max(r.speechCreditWindow, 0f);
            SpeechCreditBaselineAlpha = math.saturate(r.speechCreditBaselineAlpha);
            SpeechDecodeLossWeight = math.max(r.speechDecodeLossWeight, 0f);
            SpeechMuteFraction = math.saturate(r.speechMuteFraction);
            SpeechMeaningMinSamples = math.max(r.speechMeaningMinSamples, 1);
            SpeechMeaningWindow = math.max(r.speechMeaningWindow, math.max(r.speechMeaningMinSamples, 1) * 2);
            SpeechMeaningMinShare = math.saturate(r.speechMeaningMinShare);
            SpeechMeaningMinLift = math.max(r.speechMeaningMinLift, 1f);
            SpeechMeaningKeep = math.clamp(r.speechMeaningKeep, 0f, 1f);
            EpsilonScheduleMode = (int)r.epsilonScheduleMode;
            ActionTraceInvLogNorm = 1f / math.log(1f + math.max(r.actionTraceHorizon, 1e-3f));
            AlarmCryToken = math.clamp(r.alarmCryToken, 0, SpeechVocab - 1);
            EndogenousForbiddenMask = r.BuildEndogenousForbiddenMask();
            BoidPlanMul = r.BuildBoidPlanMul();
            WillForce = r.BuildWillForce();
            BoidNightMul = r.boidNightMul;
            QuorumMaxDistance = math.max(r.quorumMinDistance, r.quorumMaxDistance);
            FoodTraitsPlant = r.FoodTraitsFor(FoodKind.Plant);
            FoodTraitsToxic = r.FoodTraitsFor(FoodKind.Toxic);
            FoodTraitsLarge = r.FoodTraitsFor(FoodKind.Large);
            FoodTraitsMeat = r.FoodTraitsFor(FoodKind.Meat);
            ObjectSenseRadius = math.clamp(r.objectSenseRadius, 0, MaxObjectSenseRadius);
            ObjectFuelHeatPerUnit = math.max(0f, r.objectFuelHeatPerUnit);
            FireSenseRadius = math.clamp(r.fireSenseRadius, 0, MaxFireSenseRadius);
            PlanMinSecondsByPlan = r.FillPlanSeconds(r.planMinSecondsByPlan, r.planMinSeconds, PlanMinBuf);
            PlanMaxSecondsByPlan = r.FillPlanSeconds(r.planMaxSecondsByPlan, r.planMaxSeconds, PlanMaxBuf);
            CasteAffinityLog = r.FillCasteAffinityLog();
            UtilityWeights = r.FillUtilityWeights();
            PlanCasteDomain = r.FillPlanCasteDomain();
        }
    }
}
