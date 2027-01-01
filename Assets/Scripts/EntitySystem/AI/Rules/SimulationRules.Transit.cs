using Unity.Mathematics;
using UnityEngine;

public sealed partial class SimulationRules
{
    public const int MaxTransitStops = ColonyRegistry.MaxColonies;
    public const int MaxTransitCarriages = ColonyRegistry.MaxColonies;
    private const float MaxTransitCoordinate = 1_000_000f;
    private const long MaxTransitMoney = 1_000_000_000L;

    // Off by default in code to preserve existing scenes and tests; enable on the SimulationRules asset when desired.
    [SerializeField] private bool transitEnabled;

    // Colony spawn square [-halfExtent, +halfExtent]^2 and stop placement around each nest.
    [SerializeField] private float transitSpawnHalfExtent = 10000f;
    [SerializeField] private float transitStopDistance = 100f;
    [SerializeField] private int transitStopCandidates = 16;
    [SerializeField] private float transitMinColonySpacing = 250f;

    // Overhead pole and hanging wire geometry.
    [SerializeField] private float transitPoleSpacing = 100f;
    [SerializeField] private float transitPoleHeight = 14f;
    // Height multiplier for intermediate line poles; stops stay at transitPoleHeight so carriages descend to board.
    [SerializeField] private float transitLineHeightMultiplier = 4f;
    [SerializeField] private float transitPoleBaseClearance = 2f;
    // How far below ground/seabed each pole mast extends so underwater and sloped poles never float at the water surface.
    [SerializeField] private float transitPoleEmbedDepth = 30f;
    [SerializeField] private float transitWireSag = 3.5f;
    [SerializeField] private int transitWireCount = 2;
    [SerializeField] private float transitWireSeparation = 0.5f;
    [SerializeField] private float transitWireThickness = 0.12f;
    // Vertical drop from the overhead wire anchor to the trolleybus body/roof attachment point (tuned to Trolleybus.fbx bounds).
    [SerializeField] private float transitCarriageHangOffset = 2.6f;

    // Authoritative trolleybus simulation.
    [SerializeField] private float transitSpeed = 25f;
    [SerializeField] private float transitDwellSeconds = 12f;
    [SerializeField] private float transitStopRadius = 6f;
    [SerializeField] private float transitMinHeadway = 40f;
    [SerializeField] private int transitCarriageCapacity = 8;
    [SerializeField] private long transitFare = 0L;
    [SerializeField] private long transitUpkeepPerMinute = 0L;

    // Replication and view culling.
    [SerializeField] private float transitSnapshotInterval = 0.1f;
    [SerializeField] private float transitSnapshotRadius = 800f;
    [SerializeField] private float transitWireDrawDistance = 1600f;

    public bool TransitEnabled => transitEnabled;
    public float TransitSpawnHalfExtent => transitSpawnHalfExtent;
    public float TransitStopDistance => transitStopDistance;
    public int TransitStopCandidates => transitStopCandidates;
    public float TransitMinColonySpacing => transitMinColonySpacing;
    public float TransitPoleSpacing => transitPoleSpacing;
    public float TransitPoleHeight => transitPoleHeight;
    public float TransitLineHeightMultiplier => transitLineHeightMultiplier;
    public float TransitLinePoleHeight => transitPoleHeight * transitLineHeightMultiplier;
    public float TransitPoleBaseClearance => transitPoleBaseClearance;
    public float TransitPoleEmbedDepth => transitPoleEmbedDepth;
    public float TransitWireSag => transitWireSag;
    public int TransitWireCount => transitWireCount;
    public float TransitWireSeparation => transitWireSeparation;
    public float TransitWireThickness => transitWireThickness;
    public float TransitCarriageHangOffset => transitCarriageHangOffset;
    public float TransitSpeed => transitSpeed;
    public float TransitDwellSeconds => transitDwellSeconds;
    public float TransitStopRadius => transitStopRadius;
    public float TransitMinHeadway => transitMinHeadway;
    public int TransitCarriageCapacity => transitCarriageCapacity;
    public long TransitFare => transitFare;
    public long TransitUpkeepPerMinute => transitUpkeepPerMinute;
    public float TransitSnapshotInterval => transitSnapshotInterval;
    public float TransitSnapshotRadius => transitSnapshotRadius;
    public float TransitWireDrawDistance => transitWireDrawDistance;

    private void ValidateTransit()
    {
        transitSpawnHalfExtent = FiniteClamp(transitSpawnHalfExtent, 100f, MaxTransitCoordinate, 10000f);
        transitStopDistance = FiniteClamp(transitStopDistance, 1f, transitSpawnHalfExtent * 0.5f, 100f);
        transitStopCandidates = Mathf.Clamp(transitStopCandidates, 1, 128);
        // Stops lie at transitStopDistance from their nests, so colonies must stay strictly further than twice that apart.
        float minSpacingFloor = 2f * transitStopDistance + 1f;
        transitMinColonySpacing = FiniteClamp(transitMinColonySpacing, minSpacingFloor, transitSpawnHalfExtent, math.max(minSpacingFloor, 250f));

        transitPoleSpacing = FiniteClamp(transitPoleSpacing, 5f, 1000f, 100f);
        transitPoleHeight = FiniteClamp(transitPoleHeight, 2f, 200f, 14f);
        transitLineHeightMultiplier = FiniteClamp(transitLineHeightMultiplier, 1f, 16f, 4f);
        transitPoleBaseClearance = FiniteClamp(transitPoleBaseClearance, 0f, 50f, 2f);
        transitPoleEmbedDepth = FiniteClamp(transitPoleEmbedDepth, 0f, 200f, 30f);
        transitWireSag = FiniteClamp(transitWireSag, 0f, transitPoleHeight * 0.8f, 3.5f);
        transitWireCount = Mathf.Clamp(transitWireCount, 1, 4);
        transitWireSeparation = FiniteClamp(transitWireSeparation, 0f, 10f, 0.5f);
        transitWireThickness = FiniteClamp(transitWireThickness, 0.01f, 1f, 0.12f);
        transitCarriageHangOffset = FiniteClamp(transitCarriageHangOffset, 0f, transitPoleHeight, 2.6f);

        transitSpeed = FiniteClamp(transitSpeed, 0.1f, 500f, 25f);
        transitDwellSeconds = FiniteClamp(transitDwellSeconds, 0f, 600f, 12f);
        transitStopRadius = FiniteClamp(transitStopRadius, 0.5f, 100f, 6f);
        transitMinHeadway = FiniteClamp(transitMinHeadway, 0f, 5000f, 40f);
        transitCarriageCapacity = Mathf.Clamp(transitCarriageCapacity, 1, 64);
        transitFare = System.Math.Clamp(transitFare, 0L, MaxTransitMoney);
        transitUpkeepPerMinute = System.Math.Clamp(transitUpkeepPerMinute, 0L, MaxTransitMoney);

        transitSnapshotInterval = FiniteClamp(transitSnapshotInterval, 0.02f, 10f, 0.1f);
        transitSnapshotRadius = FiniteClamp(transitSnapshotRadius, 10f, 10000f, 800f);
        transitWireDrawDistance = FiniteClamp(transitWireDrawDistance, 50f, 20000f, 1600f);
    }

    private static float FiniteClamp(float value, float min, float max, float fallback)
    {
        if (!math.isfinite(value)) return fallback;
        return Mathf.Clamp(value, min, max);
    }
}
