using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;

[CreateAssetMenu(fileName = "SimulationRules", menuName = "Simulation/Rules")]
public sealed partial class SimulationRules : ScriptableObject
{
    public enum EpsilonSchedule { Exponential = 0, PlateauByFitness = 1 }

    private static RulesFrame _frame;
    public static ref readonly RulesFrame Frame => ref _frame;

    [System.NonSerialized] private bool frameDirty;

    public static void CaptureFrame()
    {
        var rules = Active;
        _frame = new RulesFrame(rules);
        rules.frameDirty = false;
    }

    internal void PublishFrame(bool openingWindow)
    {
        if (ReferenceEquals(this, _active) && (openingWindow || frameDirty)) CaptureFrame();
    }

    public static DiagnosticInputs Diagnostics => new(Active);

    public readonly struct DiagnosticInputs
    {
        private readonly SimulationRules rules;
        internal DiagnosticInputs(SimulationRules rules) => this.rules = rules;
        public string Name => rules.name;
        public string SystemFlagsLabel() => rules.SystemFlagsLabel();
        public bool GradientConflictEnabled => rules.GradientConflictEnabled;
        public bool BuildingsEnabled => rules.BuildingsEnabled;
        public System.ReadOnlySpan<string> BiosphereElements => rules.BiosphereElements;
        public System.ReadOnlySpan<CritterSpeciesRule> CritterSpecies => rules.CritterSpecies;
        public int QuorumSize => rules.QuorumSize;
        public float CodexMinColonyStore => rules.CodexMinColonyStore;
        public float StressHighThreshold => rules.StressHighThreshold;
        public float HelpBalanceTau => rules.HelpBalanceTau;
        public float CoverageExploredThreshold => rules.CoverageExploredThreshold;
        public int EconomyGoodCount => rules.EconomyGoodCount;
        public EconomyGood GoodAt(int index) => rules.GoodAt(index);
        public bool BountiesEnabled => rules.BountiesEnabled;
        public bool KnowledgeTradeEnabled => rules.KnowledgeTradeEnabled;
        public bool CaravansEnabled => rules.CaravansEnabled;
        public bool LoansEnabled => rules.LoansEnabled;
        public bool PeddlersEnabled => rules.PeddlersEnabled;
    }

    public static void Bind(SimulationRules rules)
    {
        _active = rules;
        if (rules == null)
        {
            _frame = default;
            return;
        }
        rules.UpgradeSkillDefaults();
        CaptureFrame();
    }

    public float DeathPenaltyMul(DeathCause cause)
        => deathPenaltyByCause != null && (uint)cause < (uint)deathPenaltyByCause.Length ? deathPenaltyByCause[(int)cause] : 1f;

    private static readonly float[] PlanMinBuf = new float[PlanCatalog.Count];
    private static readonly float[] PlanMaxBuf = new float[PlanCatalog.Count];
    private static readonly float[] CasteAffinityLogBuf = new float[(int)Caste.Count * PlanCatalog.Count];
    private static readonly float[] UtilityWeightsBuf = new float[PlanCatalog.Count * UtilityFeatures.Count];
    private static readonly int[]   PlanCasteDomainBuf = new int[PlanCatalog.Count];

    private float[] FillPlanSeconds(float[] source, float fallback, float[] target)
    {
        for (int p = 0; p < target.Length; p++)
            target[p] = source != null && p < source.Length ? source[p] : fallback;
        return target;
    }

    // One row per caste. The row is as wide as the asset was written: a plan added later has no column there and gets the neutral 1.
    private float[] FillCasteAffinityLog()
    {
        var t = CasteAffinityLogBuf;
        int width = casteAffinity != null ? casteAffinity.Length / (int)Caste.Count : 0;
        for (int c = 0; c < (int)Caste.Count; c++)
        for (int p = 0; p < PlanCatalog.Count; p++)
            t[c * PlanCatalog.Count + p] = math.log(math.max(p < width ? casteAffinity[c * width + p] : 1f, 1e-3f));
        return t;
    }

    private float[] FillUtilityWeights()
    {
        var t = UtilityWeightsBuf;
        for (int i = 0; i < t.Length; i++)
            t[i] = utilityWeights != null && i < utilityWeights.Length ? utilityWeights[i] : 0f;
        return t;
    }

    private int[] FillPlanCasteDomain()
    {
        var t = PlanCasteDomainBuf;
        for (int i = 0; i < t.Length; i++)
            t[i] = planCasteDomain != null && i < planCasteDomain.Length ? planCasteDomain[i] : -1;
        return t;
    }

    private ulong BuildEndogenousForbiddenMask()
    {
        ulong mask = 0UL;
        if (endogenousForbidden == null) return mask;
        for (int i = 0; i < endogenousForbidden.Length; i++)
        {
            int a = (int)endogenousForbidden[i];
            if ((uint)a < 64u) mask |= 1UL << a;
        }
        return mask;
    }

    private FixedList512Bytes<float3> BuildBoidPlanMul()
    {
        var list = new FixedList512Bytes<float3>();
        for (int p = 0; p <= PlanCatalog.Count; p++)
            list.Add(planBoidMul != null && p < planBoidMul.Length ? (float3)planBoidMul[p] : new float3(1f));
        return list;
    }

    // Force of the reflex with bit b of InstinctBits: column b / 4, row b % 4 (InstinctBits.Slot).
    private float4x4 BuildWillForce()
    {
        var table = float4x4.zero;
        int count = willForce != null ? math.min(willForce.Length, InstinctBits.Count) : 0;
        for (int b = 0; b < count; b++) table[b >> 2][b & 3] = math.saturate(willForce[b]);
        return table;
    }
    public float ColonyChannelTau(int channel)
        => colonyChannelTau != null && (uint)channel < (uint)colonyChannelTau.Length
            ? colonyChannelTau[channel]
            : colonyChannelDefaultTau;
    public int   EpsilonScheduleMode => (int)epsilonScheduleMode;

    public float BiomeFertility(int biome) => BiomeValue(biomeFertility, biome, 1f);
    public float BiomeToxicity(int biome)  => BiomeValue(biomeToxicity, biome, 0f);

    private FoodTraits FoodTraitsFor(FoodKind kind) => new FoodTraits
    {
        Toxicity = KindValue(foodToxicity, kind),
        Size     = KindValue(foodSize, kind),
        Meat     = KindValue(foodMeat, kind),
    };

    private static float KindValue(float[] table, FoodKind kind)
        => table != null && (uint)kind < (uint)table.Length ? table[(int)kind] : 0f;

    private static float BiomeValue(float[] table, int biome, float fallback)
    {
        if (table == null || table.Length == 0) return fallback;
        int i = biome < 0 ? 0 : biome & 3;
        return i < table.Length ? table[i] : fallback;
    }

    public const float LearningRateFloor = 1e-6f;
    public const int   MaxObjectSenseRadius = 8;
    public const int   MaxFireSenseRadius = 32;
    public const float MinAgentTickInterval = 1e-3f;
    public const int   SpeechVocab = 16;
    public const int   SpeechLen = 2;
    public const int   SpeechInbox = 4;
    public const int   SpeechTokenBits = 4;
    public const int   SpeechContextBits = 6;
    public const int   SpeechCreditRing = 256;
    public const int   SpeechCreditListeners = 8;
    public const int   PredispositionSize = 3;
    private const int  PredispositionLayoutCheck = 1 / (PredispositionSize == GeneticParameters.PredispositionCount ? 1 : 0);
    public const int   SpeechShuffleRing = 64;
    private const int  SpeechLayoutCheck = 1 / (SpeechLen * SpeechTokenBits <= 16 && SpeechVocab == 1 << SpeechTokenBits && (SpeechInbox & (SpeechInbox - 1)) == 0 && SpeechContextBits <= 8 ? 1 : 0);

    private void OnValidate()
    {
        frameDirty = true;
        skillInputScale = skillInputScale >= 0f ? math.min(skillInputScale, 10f) : 0f;
        if (!(minLearningRate >= LearningRateFloor)) minLearningRate = LearningRateFloor;
        if (!(lrDecayPerSecond >= 0f)) lrDecayPerSecond = 0f;
        if (!(agentTickInterval >= MinAgentTickInterval)) agentTickInterval = MinAgentTickInterval;
        if (!(optimizerBaseLearningRate >= LearningRateFloor)) optimizerBaseLearningRate = LearningRateFloor;
        if (!(optimizerWeightDecay >= 0f)) optimizerWeightDecay = 0f;
        plasticityUtilityDecay = plasticityUtilityDecay >= 0f ? math.min(plasticityUtilityDecay, 1f) : 0f;
        if (!(plasticityDormantRatio >= 0f)) plasticityDormantRatio = 0f;
        if (plasticityMaturity < 0) plasticityMaturity = 0;
        if (plasticityCheckInterval < 1) plasticityCheckInterval = 1;
        plasticityRecycleShare = plasticityRecycleShare >= 0f ? math.min(plasticityRecycleShare, 1f) : 0f;
        if (maxRing < 1) maxRing = 1;
        if (!(slopeMaxDeg > 0f)) slopeMaxDeg = 1f;
        if (!(relSpan > 0f)) relSpan = 1f;
        if (densityRadiusNear < 1) densityRadiusNear = 1;
        if (densityRadiusMid < 1) densityRadiusMid = 1;
        if (densityRadiusFar < 1) densityRadiusFar = 1;
        if (relativeHeightRadius < 1) relativeHeightRadius = 1;
        if (!(stressNestRecoveryMul >= 1f)) stressNestRecoveryMul = 1f;
        if (!(stressPerceptionNoise >= 0f)) stressPerceptionNoise = 0f;
        if (!(foreignHarmStress >= 0f)) foreignHarmStress = 0f;
        if (!(startleStress >= 0f)) startleStress = 0f;
        if (!(startleCooldown >= 0f)) startleCooldown = 0f;
        if (!(familiarityTau > 0f)) familiarityTau = 1e-3f;
        familiarityGift = familiarityGift >= 0f ? math.min(familiarityGift, 1f) : 0f;
        familiarityCalm = familiarityCalm >= 0f ? math.min(familiarityCalm, 1f) : 0f;
        if (!(familiarityHuntMul >= 0f)) familiarityHuntMul = 0f;
        if (!(familiarityNearMul >= 1f)) familiarityNearMul = 1f;
        if (!(familiarityForgetTau > 0f)) familiarityForgetTau = 1e-3f;
        if (!(familiarityGrudge >= 0f)) familiarityGrudge = 0f;
        if (!(curiosityEnergyGain >= 0f)) curiosityEnergyGain = 0f;
        curiosityEnergyFloor = curiosityEnergyFloor >= 0f ? math.min(curiosityEnergyFloor, 0.99f) : 0f;
        if (!(curiosityRarityWeight >= 0f)) curiosityRarityWeight = 0f;
        if (!(quorumMinDistance >= 0f)) quorumMinDistance = 0f;
        if (!(quorumSlopeLimit > 0f)) quorumSlopeLimit = 1e-3f;
        if (!(quorumDepressionMul >= 0f)) quorumDepressionMul = 0f;
        if (!(quorumFoodNorm > 0f)) quorumFoodNorm = 1e-3f;
        if (!(soldierRunSpeedMul > 0f)) soldierRunSpeedMul = 1f;
        if (!(predatorFearMul >= 0f)) predatorFearMul = 0f;
        if (!(predatorPackSpread >= 0f)) predatorPackSpread = 0f;
        if (!(pressureTau > 0f)) pressureTau = 1e-3f;
        if (!(pressureFromDamage >= 0f)) pressureFromDamage = 0f;
        if (!(pressureFromKill >= 0f)) pressureFromKill = 0f;
        if (!(pressureSoldierGain >= 0f)) pressureSoldierGain = 0f;
        pressureQuorumRelief = pressureQuorumRelief >= 0f ? math.min(pressureQuorumRelief, 1f) : 0f;
        if (!(packRadius >= 0f)) packRadius = 0f;
        if (!(packRate >= 0f)) packRate = 0f;
        if (!(soldierDetectMul > 0f)) soldierDetectMul = 1f;
        if (!(nestExitRadiusMul >= 1f)) nestExitRadiusMul = 1f;
        soilReturnFraction = soilReturnFraction >= 0f ? math.min(soilReturnFraction, 1f) : 0f;
        if (!(soilPerDepletion >= 0f)) soilPerDepletion = 0f;
        if (!(compactionPerSecond >= 0f)) compactionPerSecond = 0f;
        if (!(compactionHalfLife > 0f)) compactionHalfLife = 1f;
        if (!(compactionSpeedMul > 0f)) compactionSpeedMul = 1f;
        if (!(compactionBodyEnergy > 0f)) compactionBodyEnergy = 1f;
        if (!(compactionReferenceSpeed > 0f)) compactionReferenceSpeed = 1f;
        basalEmitFraction  = basalEmitFraction >= 0f ? math.min(basalEmitFraction, 1f) : 0f;
        warmthDrawFraction = warmthDrawFraction >= 0f ? math.min(warmthDrawFraction, 1f) : 0f;
        if (!(warmthCellSize > 0f)) warmthCellSize = 1f;
        if (warmthBuckets < 1) warmthBuckets = 1;
        if (taskCapacity < 1) taskCapacity = 1;
        if (!(taskExpirySeconds > 0f)) taskExpirySeconds = 1f;
        if (!(taskMergeRadius >= 0f)) taskMergeRadius = 0f;
        if (!(taskRadius >= 0f)) taskRadius = 0f;
        if (!(taskBudget > 0f)) taskBudget = 1f;
        if (!(taskReward >= 0f)) taskReward = 0f;
        if (!(taskPostCooldown >= 0f)) taskPostCooldown = 0f;
        if (!(taskWarmthLow > 0f)) taskWarmthLow = 1f;
        if (!(taskStorageLow > 0f)) taskStorageLow = 1f;
        if (!(warmthDecayPerSecond >= 0f)) warmthDecayPerSecond = 0f;
        if (!(warmthBiomassBonus >= 0f)) warmthBiomassBonus = 0f;
        if (!(warmthBiomassRef > 0f)) warmthBiomassRef = 1f;
        if (!(warmthAltitudeDrop >= 0f)) warmthAltitudeDrop = 0f;
        if (!(warmthAltitudeMaxLoss >= 0f)) warmthAltitudeMaxLoss = 0f;
        if (!(warmthAmbientDrainMul >= 0f)) warmthAmbientDrainMul = 0f;
        if (!(warmthAmbientDrainMin > 0f)) warmthAmbientDrainMin = 0.1f;
        if (!(warmthAmbientDrainMax >= warmthAmbientDrainMin)) warmthAmbientDrainMax = warmthAmbientDrainMin;

        if (!(ltcTauMin > 0f)) ltcTauMin = DelayedPerceptron.TauEpsilon;
        if (!(ltcTauMax >= ltcTauMin)) ltcTauMax = float.MaxValue;
        if (!(nurseLeashRate >= 0f)) nurseLeashRate = 0f;
        if (!(nurseryRate >= 0f)) nurseryRate = 0f;
        if (!(tetherRate >= 0f)) tetherRate = 0f;
        if (!(nightHomeRate >= 0f)) nightHomeRate = 0f;
        objectSenseRadius = math.clamp(objectSenseRadius, 0, MaxObjectSenseRadius);
        fireSenseRadius = math.clamp(fireSenseRadius, 0, MaxFireSenseRadius);
        if (!(objectReach >= 0f)) objectReach = 0f;
        if (!(agentEditRate >= 0f)) agentEditRate = 0f;
        if (!(agentEditBurst >= 0f)) agentEditBurst = 0f;
        if (agentEditsPerFrame < 0) agentEditsPerFrame = 0;
        if (!(heldObjectSpeedMul > 0f)) heldObjectSpeedMul = 1f;
        if (!(handleMaxWeight >= 0f)) handleMaxWeight = 0f;
        if (!(objectWeightPerCell >= 0f)) objectWeightPerCell = 0f;
        if (!(objectWeightPerStone >= 0f)) objectWeightPerStone = 0f;
        if (!(objectWeightNorm > 0f)) objectWeightNorm = 1f;
        if (!(objectRevisitSeconds >= 0f)) objectRevisitSeconds = 0f;
        if (!(handleXpMinDistance >= 0f)) handleXpMinDistance = 0f;
        if (!(heldFlameHeatPerSecond >= 0f)) heldFlameHeatPerSecond = 0f;
        if (!(dangerDirectionMinMass >= 0f)) dangerDirectionMinMass = 0f;
        linkedCrossoverFraction = linkedCrossoverFraction >= 0f ? (linkedCrossoverFraction <= 1f ? linkedCrossoverFraction : 1f) : 0f;
        ValidateSkills();
        ValidateCodex();
        ValidateSystems();
        ValidateSocial();
        ValidateCulture();
        ValidateBiosphere();
        ValidateCritters();
        ValidateLineage();
        ValidateChronicle();
        ValidateCombat();
        ValidateCraft();
        ValidateMining();
        ValidateKnowledge();
        ValidateBuildings();
        ValidateSpatial();
        ValidateEconomy();
        ValidateShadowMarket();
        ValidateTransit();
    }

    private static SimulationRules _active;

    public static SimulationRules Active
    {
        get
        {
            if (_active == null) ThrowNotBound();
            return _active;
        }
    }

    private static void ThrowNotBound() =>
        throw new System.InvalidOperationException(
            "SimulationRules asset is not bound: assign a SimulationRules asset to EntityManager.rules (Assets/Scripts/EntitySystem/AI/SimulationRules.asset)");
}
