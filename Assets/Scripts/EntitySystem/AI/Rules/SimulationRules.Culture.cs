using System;
using UnityEngine;
using Unity.Mathematics;

[Serializable]
public struct TransplantEntry
{
    public float time;
    public int fromColonyId;
    public int toColonyId;
    public int count;
}

public sealed partial class SimulationRules
{
    [SerializeField] private TransplantEntry[] transplantSchedule = Array.Empty<TransplantEntry>();
    [SerializeField] private bool transplantTrainGuests = true;

    public ReadOnlySpan<TransplantEntry> TransplantSchedule => transplantSchedule;
    public bool TransplantTrainGuests => transplantTrainGuests;

    [SerializeField] private int extraCivilColonies;
    [SerializeField, Min(0)] private float settlementInnerRadius = 600f;
    [SerializeField, Min(1)] private float settlementRegionSize = 768f;
    [SerializeField, Min(1)] private int settlementFounders = 8;
    [SerializeField, Min(0)] private float settlementFuel = 60f;
    [SerializeField, Min(0)] private float settlementStone = 12f;
    [SerializeField, Min(0)] private float budPressureSeconds = 120f;
    [SerializeField, Min(0)] private float coldFuelRate = 0.1f;
    [SerializeField, Min(1)] private int settlementSurveyCells = 1024;
    [SerializeField, Min(1)] private int settlementFoodTarget = 6;
    public int SettlementSurveyCells => math.max(1, settlementSurveyCells);
    public int SettlementFoodTarget => math.max(1, settlementFoodTarget);
    public float SettlementInnerRadius => settlementInnerRadius;
    public float SettlementRegionSize => math.max(settlementRegionSize, 2 * MinColonySpacing + MapGeneratorSize);
    private const float MapGeneratorSize = TheRavine.Generator.MapGenerator.chunkSize;
    public int SettlementFounders => math.max(1, settlementFounders);
    public float SettlementFuel => settlementFuel;
    public float SettlementStone => settlementStone;
    public float BudPressureSeconds => budPressureSeconds;
    public float ColdFuelRate => coldFuelRate;
    [SerializeField] private float minColonySpacing = 60f;
    [SerializeField] private float extraColonyRadius = 200f;
    [SerializeField] private float settlementOuterRadius = 900f;
    [SerializeField] private float settlementHarvestRate = 0.8f;
    [SerializeField] private int extraColonyCandidates = 32;

    [SerializeField] private ReseedMode reseedMode = ReseedMode.CloneBest;
    [SerializeField] private float reseedWeightSigma = 0.05f;
    [SerializeField] private bool fissionEnabled = true;
    [SerializeField] private int fissionMembers = 24;
    [SerializeField] private float fissionShare = 0.5f;

    [Tooltip("A civil colony whose members agree on a site clearly better than its nest buds a daughter colony there; members also vote outside the Migrate plan.")]
    [SerializeField, FrameField] private bool buddingEnabled = true;
    [Tooltip("Off: the quorum never sets QuorumReady, so MoveNest is never chosen; votes and budding work as before.")]
    [SerializeField, FrameField] private bool nestRelocationEnabled = true;
    [Tooltip("A site must score this much above the nest's own score to be voted for outside Migrate, and to be budded to.")]
    [SerializeField, FrameField, Range(0f, 1f)] private float buddingScoreMargin = 0.15f;
    [SerializeField, FrameField] private int buddingMinAdults = 24;
    [Tooltip("Adults at which the score margin is gone and the cooldown is down to buddingCrowdCooldown of its length; both ease from buddingMinAdults on.")]
    [SerializeField, FrameField] private int buddingCrowdAdults = 50;
    [SerializeField, Range(0f, 1f)] private float buddingCrowdCooldown = 0.25f;
    [Tooltip("Closest a daughter nest may stand to any civil nest, and a relocated nest to any other one.")]
    [SerializeField, FrameField] private float buddingMinDistance = 60f;
    [SerializeField] private float buddingMinStorage = 40f;
    [Tooltip("Seconds between two buds of one colony.")]
    [SerializeField] private float buddingCooldown = 600f;
    [Tooltip("Civil colonies a bud may add; the registry holds at most ColonyRegistry.MaxColonies including the wild one.")]
    [SerializeField] private int buddingMaxCivilColonies = 32;
    [SerializeField, Range(0f, 1f)] private float buddingShare = 0.4f;
    [SerializeField, Range(0f, 1f)] private float buddingStorageShare = 0.4f;
    [Tooltip("With budding on, an extinct slot waits this long (after colonyRespawnDelay) for a bud before the ordinary reseed.")]
    [SerializeField] private float buddingSlotWait = 120f;

    [Tooltip("A colony with too few members for too long joins the nearest one: a member per colony window walks over, the last one takes the storage and the money.")]
    [SerializeField] private bool colonyMergeEnabled = true;
    [Tooltip("A colony with fewer members than this is too small.")]
    [SerializeField] private int colonyMergeMembers = 5;
    [Tooltip("Seconds a colony stays too small before it gives up.")]
    [SerializeField] private float colonyMergeDelay = 180f;
    [Tooltip("Seconds after its founding in which a colony is not judged.")]
    [SerializeField] private float colonyMergeGrace = 600f;

    [Tooltip("Fixed pool of shared neural brains distributed round-robin across civil colonies (and wild if pooled).")]
    [SerializeField] private int sharedBrainCount = 3;

    [Header("Colony development stages")]
    [Tooltip("New colonies can start at different stages of progress (extinct/degrading ones are assumed to have died out).")]
    [SerializeField] private bool colonyStagesEnabled = true;
    [SerializeField] private int colonyMaxStartStage = 4;
    [SerializeField] private int colonyStageMemberBonus = 4;
    [SerializeField] private float colonyStageStoragePerStage = 25f;
    [SerializeField] private int colonyStageRecipesPerStage = 2;
    [SerializeField] private int colonyStageSitesPerStage = 1;

    [Header("Far colony simulation")]
    [Tooltip("Colonies outside active range step coarsely without running shared brain inference.")]
    [SerializeField] private bool farColonySimEnabled = true;
    [SerializeField] private float farColonyActiveRadius = 320f;
    [SerializeField] private float farColonyHysteresis = 48f;
    [SerializeField] private float farColonyTickInterval = 5f;
    [SerializeField] private float farColonyStorageGrowthRate = 0.8f;
    [SerializeField] private float farColonyMaxStorageMul = 2f;
    [SerializeField] private float farColonySiteBuildRate = 0.1f;

    public int SharedBrainCount => sharedBrainCount;
    public bool ColonyStagesEnabled => colonyStagesEnabled;
    public int ColonyMaxStartStage => colonyMaxStartStage;
    public int ColonyStageMemberBonus => colonyStageMemberBonus;
    public float ColonyStageStoragePerStage => colonyStageStoragePerStage;
    public int ColonyStageRecipesPerStage => colonyStageRecipesPerStage;
    public int ColonyStageSitesPerStage => colonyStageSitesPerStage;
    public bool FarColonySimEnabled => farColonySimEnabled;
    public float FarColonyActiveRadius => farColonyActiveRadius;
    public float FarColonyHysteresis => farColonyHysteresis;
    public float FarColonyTickInterval => farColonyTickInterval;
    public float FarColonyStorageGrowthRate => farColonyStorageGrowthRate;
    public float FarColonyMaxStorageMul => farColonyMaxStorageMul;
    public float FarColonySiteBuildRate => farColonySiteBuildRate;

    public ReseedMode ReseedMode => reseedMode;
    public float ReseedWeightSigma => reseedWeightSigma;
    public bool FissionEnabled => fissionEnabled;
    public int FissionMembers => fissionMembers;
    public float FissionShare => fissionShare;
    public bool BuddingEnabled => buddingEnabled;
    public bool NestRelocationEnabled => nestRelocationEnabled;
    public float BuddingScoreMargin => buddingScoreMargin;
    public int BuddingMinAdults => buddingMinAdults;
    public int BuddingCrowdAdults => buddingCrowdAdults;
    public float BuddingCrowdCooldown => buddingCrowdCooldown;
    public float BuddingMinDistance => buddingMinDistance;
    public float BuddingMinStorage => buddingMinStorage;
    public float BuddingCooldown => buddingCooldown;
    public int BuddingMaxCivilColonies => buddingMaxCivilColonies;
    public float BuddingShare => buddingShare;
    public float BuddingStorageShare => buddingStorageShare;
    public float BuddingSlotWait => buddingSlotWait;
    public bool ColonyMergeEnabled => colonyMergeEnabled;
    public int ColonyMergeMembers => colonyMergeMembers;
    public float ColonyMergeDelay => colonyMergeDelay;
    public float ColonyMergeGrace => colonyMergeGrace;

    public int ExtraCivilColonies => extraCivilColonies;
    public float MinColonySpacing => minColonySpacing;
    public float ExtraColonyRadius => extraColonyRadius;
    public int ExtraColonyCandidates => extraColonyCandidates;

    private void ValidateCulture()
    {
        extraCivilColonies = math.clamp(extraCivilColonies, 0, ColonyRegistry.MaxColonies - 2);
        if (!(minColonySpacing >= 0f)) minColonySpacing = 0f;
        if (!(extraColonyRadius >= 0f)) extraColonyRadius = 0f;
        extraColonyCandidates = math.clamp(extraColonyCandidates, 1, 1024);
        transplantSchedule ??= Array.Empty<TransplantEntry>();
        for (int i = 0; i < transplantSchedule.Length; i++)
        {
            if (!(transplantSchedule[i].time >= 0f)) transplantSchedule[i].time = 0f;
            if (transplantSchedule[i].count < 0) transplantSchedule[i].count = 0;
        }
        sharedBrainCount = math.clamp(sharedBrainCount, 1, ColonyRegistry.MaxColonies);
        colonyMaxStartStage = math.clamp(colonyMaxStartStage, 0, 8);
        colonyStageMemberBonus = math.max(colonyStageMemberBonus, 0);
        if (!(colonyStageStoragePerStage >= 0f)) colonyStageStoragePerStage = 0f;
        colonyStageRecipesPerStage = math.max(colonyStageRecipesPerStage, 0);
        colonyStageSitesPerStage = math.clamp(colonyStageSitesPerStage, 0, TheRavine.Base.PopulationSnapshot.MaxSitesPerColony);
        if (!(farColonyActiveRadius >= 0f)) farColonyActiveRadius = 0f;
        if (!(farColonyHysteresis >= 0f)) farColonyHysteresis = 0f;
        if (!(farColonyTickInterval >= 0.5f)) farColonyTickInterval = 0.5f;
        if (!(farColonyStorageGrowthRate >= 0f)) farColonyStorageGrowthRate = 0f;
        if (!(farColonyMaxStorageMul >= 0f)) farColonyMaxStorageMul = 0f;
        if (!(farColonySiteBuildRate >= 0f)) farColonySiteBuildRate = 0f;
        if (!(reseedWeightSigma >= 0f)) reseedWeightSigma = 0f;
        if (fissionMembers < 2) fissionMembers = 2;
        fissionShare = math.saturate(fissionShare);
        buddingScoreMargin = math.saturate(buddingScoreMargin);
        buddingMinAdults = math.max(buddingMinAdults, 2);
        buddingCrowdAdults = math.max(buddingCrowdAdults, buddingMinAdults + 1);
        buddingCrowdCooldown = math.saturate(buddingCrowdCooldown);
        if (!(buddingMinDistance >= 0f)) buddingMinDistance = 0f;
        colonyMergeMembers = math.max(colonyMergeMembers, 0);
        if (!(colonyMergeDelay >= 0f)) colonyMergeDelay = 0f;
        if (!(colonyMergeGrace >= 0f)) colonyMergeGrace = 0f;
        if (!(buddingMinStorage >= 0f)) buddingMinStorage = 0f;
        if (!(buddingCooldown >= 0f)) buddingCooldown = 0f;
        buddingMaxCivilColonies = math.clamp(buddingMaxCivilColonies, 1, ColonyRegistry.MaxColonies - 1);
        buddingShare = math.saturate(buddingShare);
        buddingStorageShare = math.saturate(buddingStorageShare);
        if (!(buddingSlotWait >= 0f)) buddingSlotWait = 0f;
    }
}
