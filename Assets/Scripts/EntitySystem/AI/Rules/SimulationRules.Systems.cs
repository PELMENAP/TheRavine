using UnityEngine;

public sealed partial class SimulationRules
{
    [SerializeField, FrameField] private bool stressSourcesEnabled = true;
    [SerializeField, FrameField] private bool socialReliefEnabled = true;
    [SerializeField, FrameField] private bool helpLogEnabled;
    [SerializeField, FrameField] private bool sheltersEnabled = true;
    [SerializeField, FrameField] private bool maskStressInput;
    [SerializeField, FrameField] private bool maskTaskSignal;
    [SerializeField, FrameField] private bool stressContagionEnabled = true;
    [SerializeField, FrameField] private bool playerStressEnabled = true;


    [SerializeField] private float stressHighThreshold = 0.6f;
    [SerializeField] private float coverageExploredThreshold = 0.02f;
    [SerializeField] private float anomalyLoopWindow = 30f;
    [SerializeField] private float anomalyReliefPairThreshold = 1f;
    [SerializeField] private float anomalyMinInvestment = 1e-3f;
    [SerializeField] private int anomalyPairCapacity = 256;
    [SerializeField, FrameField] private float stressContagionRate = 0.08f;
    [SerializeField, FrameField] private float stressContagionRadius = 8f;

    public bool StressSourcesEnabled => stressSourcesEnabled;
    public bool SocialReliefEnabled => socialReliefEnabled;
    public bool HelpLogEnabled => helpLogEnabled;
    public bool SheltersEnabled => sheltersEnabled;
    public bool MaskStressInput => maskStressInput;
    public bool MaskTaskSignal => maskTaskSignal;
    public bool StressContagionEnabled => stressContagionEnabled;
    public bool PlayerStressEnabled => playerStressEnabled;
    public float StressContagionRate => stressContagionRate;
    public float StressContagionRadius => stressContagionRadius;


    public float StressHighThreshold => stressHighThreshold;
    public float CoverageExploredThreshold => coverageExploredThreshold;
    public float AnomalyLoopWindow => anomalyLoopWindow;
    public float AnomalyReliefPairThreshold => anomalyReliefPairThreshold;
    public float AnomalyMinInvestment => anomalyMinInvestment;
    public int AnomalyPairCapacity => anomalyPairCapacity;

    public void ApplyWorldFeatures(TheRavine.Base.WorldConfiguration config)
    {
        // Older configurations keep the authored rules. New ordinary worlds have their own population setting.
        if (config.startingSettlements >= 0)
        {
            if (extraCivilColonies == 0 || config.startingSettlements == 0)
                extraCivilColonies = System.Math.Clamp(config.startingSettlements, 0, ColonyRegistry.MaxColonies - 2);
            extraColonyRadius = settlementOuterRadius;
            farColonyStorageGrowthRate = settlementHarvestRate;
        }
        stressSourcesEnabled = config.featureStressSources;
        socialReliefEnabled = config.featureSocialRelief;
        stressContagionEnabled = config.featureStressContagion;
        playerStressEnabled = config.featurePlayerStress;
        sheltersEnabled = config.featureShelters;
        knowledgeEnabled = config.featureKnowledge;
        mateLociEnabled = config.featureMateLoci;
        fissionEnabled = config.featureFission;
        buildingsEnabled = config.featureBuildings;
        transplantTrainGuests = config.featureTransplantTrainGuests;
        periodicGenotypeOverwrite = config.featurePeriodicGenotype;
        if (config.featureEconomy) OpenEconomy();
    }

    // Money and all that is dealt in it. The slot machine stays a flag of its own.
    private void OpenEconomy()
    {
        economyEnabled = true;
        bountiesEnabled = true;
        caravansEnabled = true;
        knowledgeTradeEnabled = true;
        loansEnabled = true;
    }

    public string SystemFlagsLabel()
    {
        var sb = new System.Text.StringBuilder(96);
        AppendFlag(sb, "stress_sources", stressSourcesEnabled);
        AppendFlag(sb, "social_relief", socialReliefEnabled);
        AppendFlag(sb, "help_log", helpLogEnabled);
        AppendFlag(sb, "shelters", sheltersEnabled);
        AppendFlag(sb, "mask_stress_input", maskStressInput);
        AppendFlag(sb, "mask_task_signal", maskTaskSignal);
        AppendFlag(sb, "stress_contagion", stressContagionEnabled);
        AppendFlag(sb, "player_stress", playerStressEnabled);
        AppendFlag(sb, "mate_loci", mateLociEnabled);
        AppendFlag(sb, "knowledge", knowledgeEnabled);
        AppendFlag(sb, "life_levers", lifeLeversEnabled);
        if (sb.Length > 0) sb.Append(' ');
        sb.Append(ColonyDebugSettings.Active.FlagsLabel());
        return sb.ToString();
    }

    private static void AppendFlag(System.Text.StringBuilder sb, string name, bool on)
    {
        if (sb.Length > 0) sb.Append(' ');
        sb.Append(name).Append('=').Append(on ? '1' : '0');
    }

    private void ValidateSystems()
    {
        stressHungerRate = Mathf.Max(stressHungerRate, 0f);
        stressHungerThreshold = Mathf.Clamp01(stressHungerThreshold);
        stressColdRate = Mathf.Max(stressColdRate, 0f);
        lonelinessRadius = Mathf.Max(lonelinessRadius, 0f);
        lonelinessWindow = Mathf.Max(lonelinessWindow, 0f);
        stressLonelyRate = Mathf.Max(stressLonelyRate, 0f);
        stressTaskFailure = Mathf.Max(stressTaskFailure, 0f);
        stressSmoothTau = Mathf.Max(stressSmoothTau, 0f);
        stressStressedEnter = Mathf.Clamp01(stressStressedEnter);
        stressStressedExit = Mathf.Clamp(stressStressedExit, 0f, stressStressedEnter);
        stressHighEnter = Mathf.Clamp(stressHighEnter, stressStressedEnter, 1f);
        stressHighExit = Mathf.Clamp(stressHighExit, stressStressedEnter, stressHighEnter);
        stressDrainMul = Mathf.Max(stressDrainMul, 0f);
        stressRadiusShrink = Mathf.Clamp01(stressRadiusShrink);
        stressDiscountMul = Mathf.Max(stressDiscountMul, 0f);
        stressLrMul = Mathf.Max(stressLrMul, 0f);
        stressLrFloor = Mathf.Clamp01(stressLrFloor);
        stressAbandonChance = Mathf.Clamp01(stressAbandonChance);
        stressHighThreshold = Mathf.Clamp01(stressHighThreshold);
        coverageExploredThreshold = Mathf.Max(coverageExploredThreshold, 0f);
        anomalyLoopWindow = Mathf.Max(anomalyLoopWindow, 0f);
        anomalyReliefPairThreshold = Mathf.Max(anomalyReliefPairThreshold, 0f);
        anomalyMinInvestment = Mathf.Max(anomalyMinInvestment, 0f);
        anomalyPairCapacity = Mathf.Clamp(anomalyPairCapacity, 16, 4096);
        stressContagionRate = Mathf.Max(stressContagionRate, 0f);
        stressContagionRadius = Mathf.Max(stressContagionRadius, 0f);
    }
}
