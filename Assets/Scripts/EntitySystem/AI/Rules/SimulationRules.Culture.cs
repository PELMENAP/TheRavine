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
    [SerializeField] private float minColonySpacing = 60f;
    [SerializeField] private float extraColonyRadius = 200f;
    [SerializeField] private int extraColonyCandidates = 32;

    [SerializeField] private ReseedMode reseedMode = ReseedMode.CloneBest;
    [SerializeField] private float reseedWeightSigma = 0.05f;
    [SerializeField] private bool fissionEnabled = true;
    [SerializeField] private int fissionMembers = 24;
    [SerializeField] private float fissionShare = 0.5f;

    [Tooltip("A civil colony whose members agree on a site clearly better than its nest buds a daughter colony there; members also vote outside the Migrate plan.")]
    [SerializeField, FrameField] private bool buddingEnabled;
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

    [SerializeField] private bool colonySpeechTableEnabled;
    [SerializeField] private bool brainDistanceEnabled;
    [SerializeField] private int brainDistanceMaxColonies = 32;

    [SerializeField] private int motifTopK;
    [SerializeField] private bool canvasExportEnabled;
    [SerializeField] private float canvasDecay = 0.9f;
    [SerializeField] private float canvasTerritorySpan;

    public int MotifTopK => motifTopK;
    public bool CanvasExportEnabled => canvasExportEnabled;
    public float CanvasDecay => canvasDecay;
    public float CanvasTerritorySpan => canvasTerritorySpan;

    public bool ColonySpeechTableEnabled => colonySpeechTableEnabled;
    public bool BrainDistanceEnabled => brainDistanceEnabled;
    public int BrainDistanceMaxColonies => brainDistanceMaxColonies;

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
        canvasDecay = math.clamp(canvasDecay, 0f, 0.999f);
        if (!(canvasTerritorySpan >= 0f)) canvasTerritorySpan = 0f;
        motifTopK = math.clamp(motifTopK, 0, BehaviourMotifLog.Slots);
        brainDistanceMaxColonies = math.clamp(brainDistanceMaxColonies, 2, ColonyRegistry.MaxColonies);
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
