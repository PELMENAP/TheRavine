using System;
using System.Threading;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Unity.Netcode;

using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.EntityControl.Virology;
using TheRavine.SFX.Audio;
using TheRavine.EntitySystem.Critters;

public partial class EntityManager : MonoBehaviour, ICritterObserverSource
{
    
    [Header("Prefabs")]
    [SerializeField] private GameObject entityPrefab;
    [SerializeField] private EntityTuning tuning;

    [Header("Population")]
    [SerializeField] private int   initialCount  = 20;
    [SerializeField] private int   maxPopulation = 200;
    [SerializeField] private float spawnRadius   = 100f;

    [Header("Colonies")]
    [SerializeField] private Transform[] colonyOrigins;
    [SerializeField] private ExperimentScenario scenario;
    private Vector3 _scenarioOrigin;
    private readonly FoodZone[] _foodZones = new FoodZone[ExperimentScenario.MaxFoodZones];

    [Header("Brain")]
    [SerializeField] private int lstmHidden  = 32;
    [SerializeField] private string savedModelName = "shared_brain";

    [Header("Diagnostics")]
    [SerializeField] private int  _entityCount;
    [SerializeField] private int  _foodCount;
    [SerializeField] private float _avgEntropy;

    [Header("Rules")]
    [SerializeField] private SimulationRules rules;
    [SerializeField] private SkillAtlas skillAtlas;

    [Header("Debug")]
    [SerializeField] private ColonyDebugSettings debugSettings;

    [Header("Speech audio")]
    [SerializeField] private bool speechAudio = true;
    [SerializeField, Min(0f)] private float agentAudioStride = 1.6f;
    [SerializeField] private bool speechLabels = true;

    [Header("Snapshot stream")]
    [SerializeField] private bool  snapshotStream = true;
    [SerializeField, Min(0.02f)] private float snapshotInterval = 0.1f;
    [SerializeField, Min(1f)] private float snapshotRadius = 320f;
    [SerializeField, Min(1)] private int snapshotAgentsPerTick = 256;
    [SerializeField, Min(0f)] private float puppetSmoothing = 12f;
    private AgentSnapshotStream _snapshots;
    private AgentPuppets _puppets;
    // Art of a caravan; a plain block stands in while empty.
    [SerializeField] private GameObject caravanPrefab;
    private CaravanSnapshotStream _caravanStream;
    private CaravanViews _caravanViews;
    [Header("Overhead transit")]
    [SerializeField] private GameObject transitCarriagePrefab;
    [SerializeField] private GameObject transitPolePrefab;
    [SerializeField] private Material transitWireMaterial;
    [SerializeField] private Material transitPoleMaterial;
    private TransitService _transit;
    private TransitSnapshotStream _transitStream;
    private TransitViews _transitViews;
    private IDisposable _transitSave;

    [Header("Visual culling")]
    [SerializeField] private bool cullOutsideActiveChunks = true;
    [SerializeField] private int  cullChunkMargin = 0;
    [SerializeField] private float cullAxisMargin = 8f;
    [SerializeField, Min(0f)] private float labelRadius = 48f;
    [SerializeField, Range(0f, 0.5f)] private float labelHysteresis = 0.15f;
    [SerializeField, Min(0.1f)] private float agentBoundsRadius = 1.5f;
    [SerializeField, Min(0.1f)] private float agentBoundsHeight = 3.5f;
    [SerializeField, Min(0f)] private float agentFootMargin = 0.5f;
    [SerializeField, Min(16)] private int parallelCullThreshold = 64;
    private AgentVisibility visibility;
    private MapGenerator _map;
    private FireEvent _fire;
    private int _fireStepSeen = -1;
    private WildWindEvent _wind;
    private int _windStepSeen = -1;
    private WeatherEvent _weather;
    private int _weatherStepSeen = -1;
    private int _tornadoStepSeen = -1;

#if UNITY_EDITOR
    [Header("Nest views")]
    [SerializeField] private NestDebugView nestViewPrefab;
    private readonly NestDebugView.Group nestViews = new();
#endif

    private InfectionCoordinator _infection;
    private ColonyFood           _food;
    private EvolutionService     _evolution;
    private ColonyPopulation     _population;
    private readonly EnergyLedger _ledger = new();
    private WarmthField _warmth;
    private SimulationLog _simulationLog;
    private AnomalyDetector _anomalies;
    private HelpLog _helpLog;
    private HandleLog _handleLog;
    private KnowledgeSystem _knowledge;
    private double _nextSimulationLogTime;
    private double _lastWarmthDecayTime;
    private int _energyConsumers;
    public float[] WorldVariance { get; private set; }
    public WarmthField HeatField => _warmth;
    public bool CrittersRunning => _food?.Critters != null;
    public EnergyLedger Energy => _ledger;
    public bool EnergySamplingRequired => _energyConsumers > 0 || ColonyDebugSettings.Active.SimulationLogEnabled
        || (_codex != null && _codex.NeedsEnergySamples);
    private WorldCodexService _codex;
    private ColonyLegislator _legislator;
    private WorldEconomy _economy;
    private ColonyTrader _trader;
    private IDisposable _economySave;
    private IDisposable _codexSave;
    private IDisposable _brainSave;
    private IDisposable _entropySave;
    private double _nextEntropyVirusTime;
    private SharedBrainPool _brainPool;
    private double _lastCodexTime;
    public WorldCodexService Codex => _codex;

    public void RegisterEnergyConsumer() => _energyConsumers++;
    public void UnregisterEnergyConsumer() => _energyConsumers = Math.Max(_energyConsumers - 1, 0);
    public EvolutionService Evolution => _evolution;

    [SerializeField] private int _transmissions;
    [SerializeField] private int _recombinations;
    [SerializeField] private int _superinfectionBlocks;
    [SerializeField] private float _avgFitness;

    [SerializeField] private bool useSavedBrain;

    private float   _nextGenerationTime;

    private readonly EntitySpatialGrid _grid = new();
    public EntitySpatialGrid Grid => _grid;

    public int MaxPopulation => maxPopulation;
    public int AgentCount => _entities.Count;
    public int PuppetCount => _puppets != null ? _puppets.Count : 0;
    public event Action<EntityModel> OnEntitySpawned;
    public event Action<EntityModel> OnEntityDied;

    private void RaiseSpawned(EntityModel model) => OnEntitySpawned?.Invoke(model);
    private void RaiseDied(EntityModel model)    => OnEntityDied?.Invoke(model);

    private ColonyRegistry _colonies;
    public ColonyRegistry Colonies => _colonies;

    private InstinctSystem _instincts;
    private SurveySystem _survey;
    private ActiveRowList _activeRows;
    private readonly BatchMap _batchMap = new(64);
    private BoidSystem _boids;
    private readonly PlayerPresence _players = new();
    public PlayerPresence Players => _players;
    private UtilityPriorSystem   _utility;
    private CasteThresholdSystem _thresholds;
    private SkillGraphStore _skills;
    private SkillGraphSolver _skillSolver;
    private float _lastSkillSweep;
    private int _skillSweepCursor;
    private SpeechBus            _speech;
    private AgentExperimentLogs _experimentLogs;
    private BehaviourDescriptorLog _descriptors;
    private BehaviourMotifLog _motifs;
    private ColonyCanvas _canvas;
    public ColonyCanvas Canvas => _canvas;
    private NoveltyProgressSystem _noveltyProgress;
    private LifeEventLog _lifeLog;
    public SpeechBus Speech => _speech;
    private ColonyState _wild;
    private int _firstExtraColony = int.MaxValue;
    private float  _lastColonyTime;
    public InstinctSystem Instincts => _instincts;

    private readonly List<EntityModel> _entities = new();
    public List<EntityModel> Entities => _entities;

    public ChunkFoodIndex FoodIndex => _food != null ? _food.Index : null;
    public TheRavine.EntitySystem.Biosphere.BiosphereSystem Biosphere => _food?.Biosphere;

    [SerializeField] private float simulationTimeScale = 1f;

    private EntityModel[] _tickSnapshot = Array.Empty<EntityModel>();
    private int[] _cycleSlots;
    private int _tickCount;
    private int _tickCursor;
    private bool _windowOpen;
    private bool _simulationStarted;
    private double _tickStartTime;
    private double _nextFitnessStatsTime;
    private double _nextEnergySampleTime;
    private double _nextSoilFeedTime;
    private double _nextBuildingSweepTime;
    private double _nextStoneSweepTime;
    private SoilShaderFeed _soilFeed;
    private GrassTrampleField _trample;
    private TickWindowBudget _tickBudget;
    private UrgentTickQueue _urgent;

    private static readonly ProfilerMarker LogMarker = new("EntityManager.SimulationLogSample");
    private static readonly ProfilerMarker TickAgentsMarker  = new("EntityManager.TickAgents");
    private static readonly ProfilerMarker SnapshotMarker    = new("EntityManager.RebuildTickSnapshot");
    private static readonly ProfilerMarker BatchMarker       = new("EntityManager.RunTickBatch");
    private static readonly ProfilerMarker CloseWindowMarker = new("EntityManager.CloseTickWindow");
    private static readonly ProfilerMarker SkillSweepMarker  = new("EntityManager.SkillDecaySweep");
    private static readonly ProfilerMarker NestsMarker       = new("EntityManager.TickNests");
    private static readonly ProfilerMarker TreadMarker       = new("EntityManager.StampAndTreadAgents");
    private static readonly ProfilerMarker FireHeatMarker    = new("EntityManager.ApplyFireHeat");
    private static readonly ProfilerMarker WildWindMarker    = new("EntityManager.ApplyWildWind");

    public EntityModel GetRandomEntity()
        => _entities.Count == 0 ? null : _entities[RavineRandom.RangeInt(0, _entities.Count)];

    public bool SeedProbeStrain(EntityModel target, ProteinAction[] recipe)
        => _infection != null && _infection.SeedRecipe(target, recipe);

    // A founder of a colony that drew a template starts from the template's building genes; the other genes stay as random as before.
    private static EntityBrainContext FounderContext(ColonyState colony, FounderBuildingTemplate template)
    {
        if (template == null) return null;
        var genes = GeneticParameters.Default;
        template.WriteFounder(ref genes);
        return colony.Brain.CreateContext(genes);
    }

    public EntityModel SpawnEntity(Vector3 position, ColonyState colony, EntityBrainContext inheritedCtx = null, EntityModel parent = null)
    {
        if (_population != null) return _population.SpawnEntity(position, colony, inheritedCtx, parent);
        inheritedCtx?.Dispose();
        return null;
    }

    public bool SpawnChild(EntityModel parent) => _population != null && _population.SpawnChild(parent);

    private void UpdateDiagnostics()
    {
        _evolution.UpdateFitnessStats();
        _entityCount = _entities.Count;
        _foodCount   = _food.FoodCount;
        _avgEntropy  = _evolution.AvgEntropy;
        _avgFitness  = _evolution.AvgFitness;
    }

    public void EvolveGenotypes()
    {
        if (_tickCursor != 0 || _evolution == null) return;
        _evolution.Evolve();
    }

    [ContextMenu("Seed Random Strain")]
    private void SeedRandomStrain() => _infection?.SeedRandomStrain(_entities, 12);

    private void Update()
    {
        if (session == null) return;
        SimulationClock.Advance(Time.deltaTime * simulationTimeScale);
        _speech?.ClearAudible();

        if (!TheRavine.Base.WorldAuthority.IsAuthority)
        {
            TickPuppets();
            TickCaravanViews();
            TickTransitViews();
            return;
        }

        if (_simulationStarted)
        {
            double now = SimulationClock.TimeD;
            _economy?.Tick(now, _map);
            if (_economy == null && _transit != null) _transit.Step(SimulationClock.DeltaTime);
            if (now >= _nextFitnessStatsTime)
            {
                UpdateDiagnostics();
                _nextFitnessStatsTime = now + SimulationRules.Active.FitnessStatsInterval;
            }
            if (now >= _nextEnergySampleTime)
            {
                DecayWarmth(now);
                if (EnergySamplingRequired) SampleEnergy();
                _nextEnergySampleTime = now + SimulationRules.Frame.EcologyTickInterval;
            }
            if (now >= _nextBuildingSweepTime)
            {
                _nextBuildingSweepTime = now + SimulationRules.Frame.BuildingSweepInterval;
                BuildingUpkeep.Sweep(_colonies, _map, now, in SimulationRules.Frame);
            }
            if (now >= _nextStoneSweepTime)
            {
                _nextStoneSweepTime = now + SimulationRules.Active.StoneSweepInterval;
                if (ServiceLocator.Services.TryGet(out ObjectSystem objects))
                    StoneWorks.Sweep(_colonies, _map, objects.infoRegistry, in SimulationRules.Frame);
            }
            if (_soilFeed != null && now >= _nextSoilFeedTime)
            {
                _soilFeed.Update(FoodIndex, _map);
                _nextSoilFeedTime = now + SimulationRules.Frame.EcologyTickInterval;
            }
            if (ColonyDebugSettings.Active.SimulationLogEnabled && now + SimulationRules.Frame.EcologyTickInterval >= _nextSimulationLogTime)
                _food?.Biosphere?.RequestElementMass();
            if (ColonyDebugSettings.Active.SimulationLogEnabled && now >= _nextSimulationLogTime)
            {
                using var sample = LogMarker.Auto();
                _simulationLog ??= new SimulationLog(scenario != null ? scenario.name : null, SimulationRules.Diagnostics.SystemFlagsLabel(), scenario, _anomalies, _scenarioOrigin);
                _simulationLog.SampleNavigation(now, _planner.Navigation, _entities);
                _simulationLog.Sample(now, _colonies, _entities.Count, _ledger, _evolution, _speech, _descriptors, _entities, maxPopulation, _motifs, _canvas, _food?.Biosphere, FoodIndex, _food?.Critters, _economy, _knowledge);
                _nextSimulationLogTime = now + ColonyDebugSettings.Active.SimulationLogIntervalSeconds;
            }
            if (now >= _tickStartTime)
            {
                long tickStart = _simulationLog != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
                TickAgents(SimulationClock.DeltaTime);
                _simulationLog?.NoteTick(System.Diagnostics.Stopwatch.GetTimestamp() - tickStart);
            }
            ApplyFireHeat();
            ApplyWildWind();
            ApplyLightning();
            ApplyTornado();
            TickEntropyViruses(now);
        }

        _speech.Flush(_grid, SimulationClock.TimeD);
        _planner.Flush();
        _motion.Step(agentAudioStride);
        StampAndTreadAgents(SimulationClock.DeltaTime);
        if (simulationOnly) return;
        if (GraphicsDeviceAvailability.HasDevice) visibility.Update();
        TickSnapshots();
        TickCaravanViews();
        TickTransitViews();
    }

    private void TickSnapshots()
    {
        if (!snapshotStream) return;

        _snapshots ??= new AgentSnapshotStream(_capacity);
        _snapshots.Tick(SimulationClock.TimeD, _motion, _entities, snapshotInterval, snapshotRadius, snapshotAgentsPerTick);
    }

    private void TickPuppets()
    {
        if (!snapshotStream) return;

        NetworkManager network = NetworkManager.Singleton;
        if (network == null || !network.IsListening || !network.IsClient || network.IsServer) return;

        _puppets ??= new AgentPuppets(entityPrefab, transform, _capacity);
        _puppets.Tick(SimulationClock.TimeD, SimulationClock.DeltaTime, puppetSmoothing);
    }

    private void TickCaravanViews()
    {
        if (!SimulationRules.Active.CaravansEnabled && !SimulationRules.Active.PeddlersEnabled) return;

        bool authority = TheRavine.Base.WorldAuthority.IsAuthority;
        if (_caravanViews == null && !Application.isBatchMode) _caravanViews = new CaravanViews(caravanPrefab, transform);
        if (authority)
        {
            if (_economy != null)
                (_caravanStream ??= new CaravanSnapshotStream()).Tick(SimulationClock.TimeD, _economy.Caravans, _economy.Peddlers, _caravanViews,
                    snapshotInterval, snapshotRadius, _colonies);
        }
        else _caravanViews?.Listen();
        _caravanViews?.Tick(SimulationClock.TimeD, SimulationClock.DeltaTime, puppetSmoothing);
    }

    private void TickTransitViews()
    {
        SimulationRules active = SimulationRules.Active;
        if (!active.TransitEnabled) return;

        bool authority = TheRavine.Base.WorldAuthority.IsAuthority;
        if (_transitViews == null && !Application.isBatchMode)
            _transitViews = new TransitViews(transitCarriagePrefab, transitPolePrefab, transitWireMaterial, transitPoleMaterial, transform);
        if (authority)
        {
            if (_transit != null)
            {
                _transitViews?.SetNetwork(_transit.Network);
                (_transitStream ??= new TransitSnapshotStream()).Tick(SimulationClock.TimeD, _transit, _transitViews,
                    active.TransitSnapshotInterval, active.TransitSnapshotRadius);
            }
        }
        else _transitViews?.Listen();
        _transitViews?.Tick(SimulationClock.TimeD, SimulationClock.DeltaTime, puppetSmoothing);
    }

    private void SetupTransit(bool founded, TheRavine.Base.WorldRegistry registry)
    {
        SimulationRules active = SimulationRules.Active;
        if (!active.TransitEnabled) return;

        _transit = _economy != null ? _economy.Transit : new TransitService(null, active);
        session.Registrations.Register(_transit);

        TheRavine.Base.TransitSave savedTransit = registry != null && registry.HasLoadedWorld
            ? registry.GetCurrentState().transit
            : null;
        if (!founded && savedTransit != null)
        {
            if (!_transit.Restore(savedTransit, xz => TransitNetwork.SampleWorldGroundY(_map, xz), xz => TransitNetwork.SampleWorldWaterY(_map, xz)))
                RavineLog.Warning("[EntityManager] Saved transit contract is invalid; rebuilding from current colonies");
        }

        if (!_transit.Seeded || !_transit.HasLoop)
        {
            int civil = _colonies.CivilCount;
            if (civil > 0)
            {
                var ids = new int[civil];
                var nests = new float2[civil];
                int k = 0;
                for (int i = 0; i < _colonies.Count; i++)
                {
                    var c = _colonies[i];
                    if (c.IsWild) continue;
                    ids[k] = c.ColonyId;
                    nests[k] = c.Nest.Position;
                    k++;
                }
                using var scratch = new ChunkData();
                long cachedChunkKey = 0L;
                bool hasCachedChunk = false;
                var stopHeights = new Dictionary<long, float>();
                TransitNetwork network = TransitNetwork.BuildFromColonies(
                    ids, nests,
                    active.TransitStopDistance,
                    active.TransitStopCandidates,
                    active.TransitPoleSpacing,
                    active.TransitPoleHeight,
                    active.TransitPoleBaseClearance,
                    active.TransitWireSag,
                    xz =>
                    {
                        bool ok = EvaluateStopCandidate(scratch, ref cachedChunkKey, ref hasCachedChunk, xz, out float stopY);
                        if (ok && math.isfinite(stopY)) stopHeights[SiteKey(xz)] = stopY;
                        return ok;
                    },
                    xz => stopHeights.TryGetValue(SiteKey(xz), out float cachedStopY)
                        ? cachedStopY
                        : TransitNetwork.SampleWorldGroundY(_map, xz),
                    xz => TransitNetwork.SampleWorldWaterY(_map, xz),
                    active.TransitLineHeightMultiplier,
                    active.TransitPoleEmbedDepth);
                _transit.Seed(network);
            }
        }

        if (!founded && _economy != null && _transit.HasLoop)
            _economy.Caravans.ReattachTransit();

        if (registry != null && registry.HasLoadedWorld && ServiceLocator.Services.TryGet(out TheRavine.Base.AutosaveCoordinator autosave))
            _transitSave = autosave.SubscribeBeforeSave(() => CaptureTransit(registry));
    }

    private void CaptureTransit(TheRavine.Base.WorldRegistry registry)
    {
        if (_transit == null || !TheRavine.Base.WorldAuthority.IsAuthority || !registry.HasLoadedWorld) return;
        TheRavine.Base.TransitSave save = _transit.Capture();
        registry.UpdateState(state => state.transit = save);
    }

    private void StampAndTreadAgents(float dt)
    {
        if (dt <= 0f || _motion.Count == 0) return;
        var food = FoodIndex;
        bool hasTrample = (_trample != null && !_trample.IsDisposed) || ServiceLocator.Services.TryGet(out _trample);
        if (!hasTrample && food == null) return;

        StampAndTreadAgents(_entities, _motion, food, hasTrample ? _trample : null, dt);
    }

    internal static void StampAndTreadAgents(List<EntityModel> entities, MotionSystem motion, ChunkFoodIndex food, GrassTrampleField trample, float dt)
    {
        using var sample = TreadMarker.Auto();
        var positions = motion.Positions;
        var active = motion.ActiveSlots;
        int count = math.min(entities.Count, positions.Length);
        float4 bounds = trample != null ? trample.StampBounds : default;
        long runKey = long.MinValue;
        ChunkData runChunk = null;

        // Motion slots are swap-backed. Walk manager rows in order so shared soil sees the same sequence of writes.
        int words = (count + 63) >> 6;
        for (int word = 0; word < words; word++)
        for (ulong remaining = active[word]; remaining != 0; remaining &= remaining - 1)
        {
            int i = (word << 6) + math.tzcnt(remaining);
            if (i >= count) break;
            float speedSq = math.lengthsq(motion.VelocityBySlot(i));
            if (!(speedSq > 0f)) continue;
            var e = entities[i];
            if (e == null || e.IsDisposed || e.IsDeathPending) continue;

            float2 p = positions[i].xz;
            bool stamp = trample != null && p.x >= bounds.x && p.y >= bounds.y && p.x <= bounds.z && p.y <= bounds.w;
            if (!stamp && food == null) continue;
            float maxEnergy = e.Stats.MaxEnergy;
            float speed = math.sqrt(speedSq);

            if (stamp) trample.StampCreature(p, speed, maxEnergy, dt);
            if (food != null) e.GroundSpeedMul = food.TreadMoving(p, speed, maxEnergy, dt, ref runKey, ref runChunk);
        }
    }

    private void ApplyFireHeat()
    {
        FireEvent fire = _fire;
        if (fire == null || fire.IsDisposed || fire.StepIndex == _fireStepSeen) return;
        _fireStepSeen = fire.StepIndex;
        if (fire.BurningCount == 0) return;
        ApplyFireHeat(fire, _entities, _motion.Positions, SimulationRules.Frame.FireSenseRadius);
    }

    internal static void ApplyFireHeat(FireEvent fire, List<EntityModel> entities, NativeArray<float3> positions, int senseCells)
    {
        using var sample = FireHeatMarker.Auto();
        if (!positions.IsCreated) return;
        int count = math.min(entities.Count, positions.Length);

        float step = fire.LastStep;
        float4 bounds = fire.HeatBounds;
        float sense = senseCells * MapGenerator.TerrainScale;
        float4 reach = new float4(bounds.x - sense, bounds.y - sense, bounds.z + sense, bounds.w + sense);
        // The perception grid is a tick-window snapshot. Motion positions are current at this step.
        for (int i = 0; i < count; i++)
        {
            float2 p = positions[i].xz;
            if (p.x < reach.x || p.y < reach.y || p.x > reach.z || p.y > reach.w) continue;
            EntityModel e = entities[i];
            if (e.IsDisposed || e.IsDeathPending) continue;
            if (sense > 0f && fire.TryFindNearestBurning(p, senseCells, out float2 source, out float distance))
                e.ReportHazard(source, 1f - distance / sense);

            if (p.x < bounds.x || p.y < bounds.y || p.x > bounds.z || p.y > bounds.w) continue;
            float damage = fire.HeatDamageAt(p) * step;
            if (damage > 0f) e.TakeDamage(damage, null, DeathCause.Burn);
        }
    }

    private void ApplyWildWind()
    {
        WildWindEvent wind = _wind;
        if (wind == null || wind.IsDisposed || !wind.Active || wind.StepIndex == _windStepSeen) return;
        _windStepSeen = wind.StepIndex;
        ApplyWildWind(wind, _entities, _motion.Positions);
    }

    internal static void ApplyWildWind(WildWindEvent wind, List<EntityModel> entities, NativeArray<float3> positions)
    {
        using var sample = WildWindMarker.Auto();
        if (!positions.IsCreated) return;
        int count = math.min(entities.Count, positions.Length);

        float step = wind.LastStep;
        for (int i = 0; i < count; i++)
        {
            float3 p = positions[i];
            if (!wind.InBand(p.y)) continue;
            EntityModel e = entities[i];
            if (e.IsDisposed || e.IsDeathPending) continue;
            wind.ReportCreature(p);
            float damage = wind.DamageAt(p) * step;
            if (damage > 0f) e.TakeDamage(damage, null, DeathCause.Wind);
        }
    }

    private static void OnLightningPresented(WeatherStrike strike)
    {
        AmbientSystem.Instance?.QueueThunder((Vector3)strike.Position, strike.Strength, strike.Ground != 0, MapGenerator.chunkSize);
        if (strike.Ground != 0) TheRavine.EntityControl.WorldContactAudio.SubmitAct(SoundCue.LightningHit, (Vector3)strike.Position);
    }

    private void OnWeatherObjectDestroyed(long packed, int level)
    {
        if (SimulationRules.Frame.BuildingsEnabled && _colonies != null)
            BuildingWorks.NoteTaken(_colonies, packed, level, 0, in SimulationRules.Frame);
    }

    private void TickEntropyViruses(double now)
    {
        if (now < _nextEntropyVirusTime) return;
        var sim = SimulationRules.Active;
        _nextEntropyVirusTime = now + math.max(sim.EntropyVirusIntervalSeconds, 1f);
        float entropy = TheRavine.Base.WorldEntropy.Current;
        if (entropy <= sim.EntropyVirusThreshold || _entities.Count == 0) return;

        float factor = TheRavine.Base.WorldEntropy.Ramp(entropy, sim.EntropyVirusThreshold);
        if (RavineRandom.RangeFloat() < sim.EntropyVirusChance * math.min(factor, 2f))
            _infection?.SeedRandomStrain(_entities, sim.EntropyVirusCodons);
    }

    private static void CaptureEntropy(TheRavine.Base.WorldRegistry registry)
    {
        if (!TheRavine.Base.WorldAuthority.IsAuthority || !registry.HasLoadedWorld) return;
        float entropy = TheRavine.Base.WorldEntropy.Current;
        registry.UpdateState(state => state.entropy = entropy);
    }

    [ContextMenu("Entropy +0.25")]
    private void RaiseEntropyDebug() => TheRavine.Base.WorldEntropy.Add(0.25f);

    private void ApplyLightning()
    {
        WeatherEvent weather = _weather;
        if (weather == null || weather.IsDisposed || weather.StepIndex == _weatherStepSeen) return;
        _weatherStepSeen = weather.StepIndex;
        if (weather.StepGroundStrikes == 0) return;

        NativeArray<float3> positions = _motion.Positions;
        if (!positions.IsCreated) return;
        int posLen = positions.Length;

        float sense = SimulationRules.Frame.FireSenseRadius * MapGenerator.TerrainScale;
        float4 bounds = weather.StrikeBounds;
        float4 reach = new float4(bounds.x - sense, bounds.y - sense, bounds.z + sense, bounds.w + sense);
        for (int i = 0; i < _entities.Count; i++)
        {
            if ((uint)i >= (uint)posLen) continue;
            EntityModel e = _entities[i];
            if (e.IsDisposed || e.IsDeathPending) continue;

            float2 p = positions[i].xz;
            if (p.x < reach.x || p.y < reach.y || p.x > reach.z || p.y > reach.w) continue;
            if (sense > 0f && weather.TryFindNearestStrike(p, sense, out float2 source, out float distance))
                e.ReportHazard(source, 1f - distance / sense);

            float damage = weather.LightningDamageAt(p);
            if (damage > 0f) e.TakeDamage(damage, null, DeathCause.Lightning);
        }
    }

    private void ApplyTornado()
    {
        WeatherEvent weather = _weather;
        if (weather == null || weather.IsDisposed || weather.StepIndex == _tornadoStepSeen) return;
        _tornadoStepSeen = weather.StepIndex;
        if (weather.TornadoCount == 0) return;

        NativeArray<float3> positions = _motion.Positions;
        if (!positions.IsCreated) return;
        int posLen = positions.Length;

        float sense = weather.Rules.tornadoSenseRadius;
        for (int i = 0; i < _entities.Count; i++)
        {
            if ((uint)i >= (uint)posLen) continue;
            EntityModel e = _entities[i];
            if (e.IsDisposed || e.IsDeathPending) continue;

            float3 p = positions[i];
            if (weather.TryFindNearestTornado(p.xz, sense, out float2 source, out float distance))
                e.ReportHazard(source, 1f - distance / sense);

            float damage = weather.TornadoDamageAt(p);
            if (damage > 0f) e.TakeDamage(damage, null, DeathCause.Wind);
        }
    }

    private void DecayWarmth(double now)
    {
        float dt = (float)(now - _lastWarmthDecayTime);
        _lastWarmthDecayTime = now;
        float keep = dt > 0f ? math.exp(-SimulationRules.Frame.WarmthDecayPerSecond * dt) : 1f;
        _ledger.Flows.WarmthDecay += BuildingShield.Decay(_warmth, _colonies, keep, in SimulationRules.Frame);
        float rate = SimulationRules.Frame.FuelBurnPerSecond;
        float burned = _warmth.Burn(rate > 0f ? rate * dt : _warmth.Reserve);
        _ledger.Flows.FuelBurn += burned;
        _ledger.Flows.WarmthEmit += burned;
    }

    private void SampleEnergy()
    {
        float body = 0f;
        for (int i = 0; i < _entities.Count; i++)
        {
            var e = _entities[i];
            if (!e.IsDisposed) body += e.BodyEnergy + e.HeldEnergy + e.MealPending;
        }

        float nest = 0f;
        for (int c = 0; c < _colonies.Count; c++) nest += _colonies[c].Nest.Storage;

        _food?.CompletePending();
        float food = 0f, corpses = 0f, soil = 0f;
        var index = FoodIndex;
        if (index != null) index.SumEnergy(out food, out corpses, out soil);

        index?.TakeStreamFlows(ref _ledger.Flows);
        _ledger.StockDetritus = _food?.Biosphere?.DetritusStock ?? 0f;
        _ledger.StockFuel = _warmth.Reserve;
        _ledger.Sample(body, nest, food, corpses, soil, _warmth.Total, _food?.Biosphere?.EnergyStock ?? 0f,
            _food?.Critters?.EnergyStock ?? 0f, _economy?.Caravans.FoodInTransit ?? 0f);
        _codex?.NoteEnergy(in _ledger.Last);
    }

    int ICritterObserverSource.ObserverCount => _entities.Count + _players.Count;

    int ICritterObserverSource.CollectObservers(NativeArray<float2> buffer, int max)
    {
        int n = 0;
        for (int i = 0; i < _entities.Count && n < max; i++) buffer[n++] = _entities[i].Position2D;
        for (int i = 0; i < _players.Count && n < max; i++) buffer[n++] = _players.PositionAt(i);
        return n;
    }

    private MovePlanner _planner;
    private float _lastNestTime;

    public static void ReportThreat(ColonyState colony, Vector3 position, float magnitude)
    {
        if (colony == null) return;
        var p = new Unity.Mathematics.float2(position.x, position.z);
        colony.Nest.Mark(ColonyChannel.Danger, p, magnitude);
        colony.Nest.RaiseAlarm(magnitude);
    }
    private MotionSystem _motion;
    private int _capacity;
    public MotionSystem Motion => _motion;

    private sealed class SimulationSession : IDisposable
    {
        private readonly EntityManager owner;
        internal readonly ServiceContainer.RegistrationScope Registrations = new(ServiceLocator.Services);
        private readonly UniTaskCompletionSource finished = new();
        private CancellationTokenSource startup;
        private bool disposed;
        internal SimulationRules Applied;
        internal SpeechAudioPlayer Audio;
        internal SpeechLabelFeed Labels;
        internal bool MotifsBound, EnvironmentBound;

        internal SimulationSession(EntityManager owner) => this.owner = owner;

        internal void Open()
        {
            // Reserve the world before touching any shared buffers or rule bindings.
            if (SimulationRules.IsBound || !ServiceLocator.Services.Register(this))
                throw new InvalidOperationException("Another simulation already owns this world");
            owner.session = this;
            owner.InitializeServices();
        }

        internal async UniTask StartAsync()
        {
            if (disposed) return;
            startup = CancellationTokenSource.CreateLinkedTokenSource(owner.destroyCancellationToken);
            try { await owner.InitializeSimulationAsync(startup.Token); }
            catch (OperationCanceledException) when (startup.IsCancellationRequested) { }
            catch (Exception ex) { owner.FailStartup(ex); }
            finally
            {
                startup.Dispose();
                startup = null;
                finished.TrySetResult();
            }
        }

        internal UniTask StopStartupAsync()
        {
            if (startup == null) return UniTask.CompletedTask;
            startup.Cancel();
            return finished.Task;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            startup?.Cancel();
            try
            {
                owner.ShutdownSimulation();
            }
            finally
            {
                Registrations.Dispose();
                if (Applied != null)
                {
                    if (SimulationRules.IsBound && ReferenceEquals(SimulationRules.Active, Applied))
                        ContextSlabs.DisposeAll();
                    Applied.ReleaseOwnedVariant();
                }
                ServiceLocator.Services.Unregister(this);
                owner.session = null;
            }
        }
    }

    private SimulationSession session;
    private bool simulationOnly = false;

    private void Awake()
    {
        if (rules == null)
        {
            enabled = false;
            RavineLog.Error($"[EntityManager] SimulationRules asset is not assigned to '{name}': agent simulation is disabled");
            return;
        }
        try { new SimulationSession(this).Open(); }
        catch (Exception ex) { FailStartup(ex); }
    }

    private void FailStartup(Exception ex)
    {
        enabled = false;
        if (session != null)
        {
            if (_checkpointRegistry != null) _checkpointRegistry.ReportLoadError(ex.Message);
            session.Dispose();
        }
        RavineLog.Error($"EntityManager startup failed: {ex.Message}");
    }

    private void InitializeServices()
    {
        ColonyDebugSettings.Bind(debugSettings);
        if (ServiceLocator.Services.TryGet(out TheRavine.Base.WorldRegistry activeWorld) && activeWorld.HasLoadedWorld
            && TheRavine.Base.WorldRegistry.TryGetSafeWorldDirectory(activeWorld.GetCurrentWorldId(), out string worldDir))
        {
            NeuralModelStorage.SetWorldDirectory(worldDir);
            TheRavine.Base.WorldEntropy.Set(activeWorld.GetCurrentState().entropy);
        }
        else
        {
            NeuralModelStorage.ClearWorldDirectory();
            TheRavine.Base.WorldEntropy.Reset();
        }
#if UNITY_EDITOR
        if (TryGetComponent<TheRavine.EntityControl.ExperimentWorld>(out var experiment))
        {
            simulationOnly = true;
            NeuralModelStorage.SetWorldDirectory(experiment.directory);
        }
#endif
        if (!simulationOnly) visibility = new AgentVisibility(this);
        session.Applied = ResolveRules().CreateLawApplied();
        session.Applied.ApplyWorldFeatures(WorldFeatures());
        SimulationRules.Bind(session.Applied);
        VirologyRuntime.Initialize();
        _capacity = maxPopulation + math.max(0, SimulationRules.Active.PredatorCount);
        ReserveSnapshot(_capacity, ref _tickSnapshot, ref _cycleSlots, _batchMap);
        if (_entities.Capacity < _capacity) _entities.Capacity = _capacity;
        ContextSlabs.Reserve(_capacity);
        _motion = new MotionSystem(_capacity);
        session.Registrations.Register(_motion);
        _instincts = new InstinctSystem(_capacity);
        _survey    = new SurveySystem(_capacity);
        _activeRows = new ActiveRowList(_capacity);
        _boids     = new BoidSystem(_capacity);
        _utility    = new UtilityPriorSystem(_capacity);
        _thresholds = new CasteThresholdSystem(_capacity);
        SkillAtlas.Bind(skillAtlas);
        _skills      = new SkillGraphStore(_capacity, SkillAtlas.Active.Count);
        _skillSolver = new SkillGraphSolver();
        session.Registrations.Register(_skills);
        _speech     = new SpeechBus(_capacity, _entities);
        SpeechMetrics.Reset();
        TheRavine.EntityControl.Virology.VirologyEvents.Reset();
        session.Registrations.Register(_thresholds);
        session.Registrations.Register(_speech);
        _noveltyProgress = new NoveltyProgressSystem(_capacity);
        session.Registrations.Register(_noveltyProgress);
        bool logging = ColonyDebugSettings.Active.SimulationLogEnabled;
        _experimentLogs = AgentExperimentLogs.Create(_capacity,
            logging && ColonyDebugSettings.Active.BehaviourDescriptorsEnabled,
            logging ? ColonyDebugSettings.Active.MotifTopK : 0);
        _descriptors = _experimentLogs?.Descriptors;
        _motifs = _experimentLogs?.Motifs;
        if (_descriptors != null) session.Registrations.Register(_descriptors);
        if (_motifs != null) session.Registrations.Register(_motifs);
        if (logging) _canvas = new ColonyCanvas();
        if (logging && SimulationRules.Active.HandleEnabled)
        {
            _handleLog = new HandleLog();
            session.Registrations.Register(_handleLog);
        }
        if (SimulationRules.Active.HelpLogEnabled)
        {
            _helpLog = new HelpLog(_capacity, SimulationRules.Active.HelpLogSize);
            session.Registrations.Register(_helpLog);
        }
        if (SimulationRules.Active.KnowledgeEnabled)
        {
            _knowledge = new KnowledgeSystem(_capacity);
            session.Registrations.Register(_knowledge);
        }
        if (!simulationOnly && speechAudio && FindAnyObjectByType<SpeechAudioPlayer>() == null)
        {
            session.Audio = gameObject.AddComponent<SpeechAudioPlayer>();
            session.Audio.Bind(_speech);
        }
        if (!simulationOnly && speechLabels && FindAnyObjectByType<SpeechLabelFeed>() == null)
        {
            session.Labels = gameObject.AddComponent<SpeechLabelFeed>();
            session.Labels.Bind(_speech);
        }
        session.Registrations.Register(_grid);
        session.Registrations.Register(_players);
        session.Registrations.Register(_ledger);
        _warmth = new WarmthField(SimulationRules.Active.WarmthCellSize, SimulationRules.Active.WarmthBuckets);
        session.Registrations.Register(_warmth);
        _colonies = new ColonyRegistry();
        session.Registrations.Register(_colonies);
        if (ColonyDebugSettings.Active.SimulationLogEnabled)
        {
            var sim = SimulationRules.Active;
            _anomalies = new AnomalyDetector(sim.AnomalyPairCapacity, sim.AnomalyLoopWindow, sim.AnomalyReliefPairThreshold, sim.AnomalyMinInvestment);
            _anomalies.Bind();
        }
        CreateCodex();
        CreateEconomy();
        if (TheRavine.Base.WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet(out TheRavine.Base.WorldRegistry registry) && registry.HasLoadedWorld)
        {
            registry.RegisterPopulation(CapturePopulation);
            _checkpointRegistry = registry;
            if (ServiceLocator.Services.TryGet(out TheRavine.Base.AutosaveCoordinator autosave))
            {
                _brainSave = autosave.SubscribeBeforeSave(SaveBrainsForWorldAsync);
                _entropySave = autosave.SubscribeBeforeSave(() => CaptureEntropy(registry));
            }
        }
        _planner = new MovePlanner(_motion);
        _planner.BindColonies(_colonies);
        session.Registrations.Register(_planner);
        NeuralModelStorage.RegisterFactory(new SharedBrainSnapshotFactory());
        _infection = new InfectionCoordinator((uint)UnityEngine.Random.Range(1, int.MaxValue));
        session.Registrations.Register(_infection.Service);
        _food       = new ColonyFood(_ledger) { CritterObservers = this, Colonies = _colonies };
        if (!simulationOnly) _soilFeed = new SoilShaderFeed();
    }

    private void InitializePopulation()
    {
        _evolution  = new EvolutionService(_entities, _colonies, (uint)UnityEngine.Random.Range(1, int.MaxValue), _skills);
        _population = new ColonyPopulation(entityPrefab, transform, tuning, maxPopulation, _capacity, spawnRadius,
            _entities, _colonies, _wild, _food, _evolution, _grid, _motion, _instincts, _utility, _thresholds, _skills, _boids, _ledger, _speech, !snapshotStream, _experimentLogs, _noveltyProgress, _helpLog, _knowledge);
        _population.SimulationOnly = simulationOnly;
        _evolution.Grid = _grid;
        _evolution.Players = _players;
        session.Registrations.Register(_population);
        _population.ColonyFactory = AddRuntimeColony;
        _population.SurveyBud = EvaluateSite;
        _population.Spawned += RaiseSpawned;
        if (ColonyDebugSettings.Active.LifeLogEnabled)
        {
            _lifeLog = new LifeEventLog();
            _population.LifeLog = _lifeLog;
        }
        _population.Died    += RaiseDied;
        _urgent = new UrgentTickQueue(_capacity);
        _population.TickUrgent += _urgent.Enqueue;
    }

    private void CreateCodex()
    {
        _codex = new WorldCodexService(SimulationRules.Active, _ledger, new EntityCodexPurse(_colonies, _entities));
        _codex.Anomalies = _anomalies;
        _legislator = new ColonyLegislator(_codex);
        session.Registrations.Register(_codex);

        if (ServiceLocator.Services.TryGet(out TheRavine.Base.WorldRegistry registry) && registry.HasLoadedWorld)
        {
            var saved = registry.GetCurrentState().codex;
            if (saved != null && !_codex.Restore(saved))
                RavineLog.Warning("[EntityManager] Saved codex is invalid or from another rule set: the world starts with an empty codex");

            if (ServiceLocator.Services.TryGet(out TheRavine.Base.AutosaveCoordinator autosave))
                _codexSave = autosave.SubscribeBeforeSave(() => CaptureCodex(registry));
        }

        _codex.StepAtBoundary(0f, false, 0, 0);
    }

    private void CaptureCodex(TheRavine.Base.WorldRegistry registry)
    {
        if (_codex == null || !TheRavine.Base.WorldAuthority.IsAuthority || !registry.HasLoadedWorld) return;

        var save = new TheRavine.Base.CodexSave();
        _codex.Capture(save);
        registry.UpdateState(state => state.codex = save);
    }

    private void CreateEconomy()
    {
        var active = SimulationRules.Active;
        if (!active.EconomyEnabled) return;
        _economy = new WorldEconomy(_colonies, active);
        session.Registrations.Register(_economy);
        _trader = new ColonyTrader(_economy, _ledger, active, IsPlantFood, _warmth);
        _economyWorld = new EconomyWorld(this);
        _economy.Lessons.World = _economyWorld;
        _economy.News.World = _economyWorld;
        _economy.Caravans.World = _economyWorld;
        _economy.Peddlers.World = _economyWorld;
        _economy.Caravans.Energy = _ledger;
        _economy.Loans.CreatureHome = id => _economyWorld.TryCreature(id, out EntityModel creature) ? creature.Colony : null;
        _economy.IsPlantFood = IsPlantFood;
        _economy.DealsStepped = _economyWorld.Invalidate;

        if (ServiceLocator.Services.TryGet(out TheRavine.Base.WorldRegistry registry) && registry.HasLoadedWorld)
        {
            _economy.Shadows.Allowed = true;
            if (!_economy.Load(registry.GetCurrentState().economy))
                RavineLog.Warning("[EntityManager] Saved economy is invalid: the world starts with an empty economy");
            else if (_economy.PartsRejected)
                RavineLog.Warning("[EntityManager] Part of the saved economy is invalid: it starts empty");

            if (ServiceLocator.Services.TryGet(out TheRavine.Base.AutosaveCoordinator autosave))
                _economySave = autosave.SubscribeBeforeSave(() => CaptureEconomy(registry));
        }
        else _economy.Load(null);
    }

    // A saved wallet whose creature is not in the restored population goes to the vault.
    private void SettleWallets()
    {
        if (_economy == null) return;
        var alive = new System.Collections.Generic.HashSet<int>();
        for (int i = 0; i < _entities.Count; i++) alive.Add(_entities[i].EntityId);
        _economy.SettleCreatures(alive.Contains);
    }

    internal static bool IsPlantFood(int objectId)
    {
        if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return false;
        ObjectInfo info = objects.infoRegistry.Get(objectId);
        return info != null && info.IsFood && info.FoodKind == FoodKind.Plant;
    }

    private void CaptureEconomy(TheRavine.Base.WorldRegistry registry)
    {
        if (_economy == null || !_economy.Bound || !TheRavine.Base.WorldAuthority.IsAuthority || !registry.HasLoadedWorld) return;

        var save = _economy.Capture();
        bool hosting = _economy.TryHostBalance(out long money);
        registry.UpdateState(state =>
        {
            state.economy = save;
            if (hosting) state.currency = (int)Math.Min(money, int.MaxValue);
        });
    }

    private void CreateColonies(ChunkFoodIndex foodIndex)
    {
        if (scenario != null && scenario.ColonyCount > 0)
        {
            for (int i = 0; i < scenario.ColonyCount; i++)
            {
                var nest = scenario.NestPosition(i, transform.position);
                AddColony(new Vector3(nest.x, transform.position.y, nest.y));
            }
        }
        else
        {
            int n = colonyOrigins != null ? colonyOrigins.Length : 0;
            for (int i = 0; i < n; i++)
                if (colonyOrigins[i] != null) AddColony(colonyOrigins[i].position);

            if (_colonies.Count == 0) AddColony(transform.position);
        }

        _firstExtraColony = _colonies.Count;
        AddExtraColonies(foodIndex);
        if (SimulationRules.Active.PredatorCount > 0) _wild = AddColony(transform.position, true);
    }

    private void AddExtraColonies(ChunkFoodIndex foodIndex)
    {
        var rules = SimulationRules.Active;
        _regionsEnabled = scenario == null && rules.ExtraCivilColonies > 0 && WorldAuthority.IsAuthority;
        if (!_regionsEnabled) return;
        int existing = _colonies.Count;
        int limit = math.min(math.min(initialCount, maxPopulation), ColonyRegistry.MaxColonies - (rules.PredatorCount > 0 ? 1 : 0));
        int count = math.clamp(rules.ExtraCivilColonies, 0, math.max(0, limit - existing));
        var sites = new float2[existing + count];
        for (int i = 0; i < existing; i++) sites[i] = _colonies[i].Nest.Position;
        using var scratch = new ChunkData();
        _surveyChunk = scratch;
        for (int i = 0; i < existing; i++)
        {
            var home = _colonies[i];
            if (EvaluateSite(home.Nest.Position) <= 0) continue;
            home.Harvest = _yield;
            home.Cold = _cold;
        }
        int placed = rules.TransitEnabled
            ? ColonySites.ChooseSquare(sites, existing, count, _map != null ? _map.Seed : 0,
                rules.TransitSpawnHalfExtent, math.max(rules.MinColonySpacing, rules.TransitMinColonySpacing),
                rules.ExtraColonyCandidates, EvaluateSite)
            : ColonySites.ChooseBand(sites, existing, count, _map != null ? _map.Seed : 0,
                rules.SettlementInnerRadius, rules.ExtraColonyRadius, rules.MinColonySpacing, rules.ExtraColonyCandidates, EvaluateSite);
        for (int i = existing; i < existing + placed; i++)
        {
            var p = sites[i];
            var colony = AddColony(new Vector3(p.x, transform.position.y, p.y));
            SetResources(colony, rules);
        }
        _surveyChunk = null;
        if (placed < rules.ExtraCivilColonies)
            RavineLog.Warning($"[EntityManager] Extra colonies: placed {placed} of {rules.ExtraCivilColonies}, capacity {count}, missing data {_missingSites}");
    }

    private TerrainSensor _nestSensor;

    // The nest's own place scored as a nest site, from the terrain and the nest food field; a nest whose terrain is not loaded keeps its last score.
    private void RefreshNestScore(ColonyState colony)
    {
        if (colony.IsWild || _map == null) return;
        _nestSensor ??= new TerrainSensor(_map);
        ref readonly var r = ref SimulationRules.Frame;
        var nest = colony.Nest;
        if (ColonySites.TryQuality(in r, _nestSensor, _map, nest.Position, nest.FieldAt(ColonyChannel.Food, nest.Position), out float quality))
            colony.SetNestScore(quality);
    }

    private void ApplyScenarioFood(ChunkFoodIndex foodIndex)
    {
        if (foodIndex == null) return;
        _scenarioOrigin = transform.position;
        int count = scenario != null ? scenario.BuildZones(_scenarioOrigin, _foodZones) : 0;
        foodIndex.SetFoodZones(_foodZones, count);
    }

    private ColonyState AddColony(Vector3 position, bool wild = false, TheRavine.Base.PopulationSnapshot.Colony? saved = null,
        ColonyArm? arm = null, CrossoverMode? crossover = null)
    {
        EnsureBrainPool();
        int slot;
        if (saved.HasValue && saved.Value.BrainSlot >= 0)
        {
            slot = _brainPool.NormalizeSlot(saved.Value.BrainSlot);
            _brainPool.AdvancePast(slot);
        }
        else
        {
            slot = _brainPool.AllocateSlot();
        }

        var brain = _brainPool[slot];
        var colony = _colonies.Add(new Unity.Mathematics.float2(position.x, position.z),
            brain, _capacity, wild, saved, arm, crossover, slot, ownsBrain: false);
        _brainPool.ConfigureSlotOnce(slot, colony.Arm, colony.Genome);
        _skills.PublishColony(colony.Index, colony.SkillTopology);
        return colony;
    }

    private void EnsureBrainPool()
    {
        _brainPool ??= new SharedBrainPool(SimulationRules.Active.SharedBrainCount, InputVectorizer.VectorSize, lstmHidden,
            SimulationRules.Active.WideSocialExecutor);
    }

    // A colony founded by a bud: everything a start colony gets, after the simulation started.
    private ColonyState AddRuntimeColony(Unity.Mathematics.float2 site, ColonyArm arm, CrossoverMode crossover)
    {
        var colony = AddColony(new Vector3(site.x, transform.position.y, site.y), false, null, arm, crossover);
        colony.Harvest = _yield;
        colony.Cold = _cold;
#if UNITY_EDITOR
        if (ColonyDebugSettings.Active.ShowNestViews) nestViews.Add(this, nestViewPrefab, colony);
#endif
        return colony;
    }

    public float ViewerDistance(float2 position)
    {
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < _players.Count; i++)
            if (_players.BodyAt(i)?.IsDead != true) nearest = math.min(nearest, math.distancesq(_players.PositionAt(i), position));
        // A server without viewers keeps its authored origin active.
        if (float.IsPositiveInfinity(nearest))
            nearest = math.distancesq(new float2(transform.position.x, transform.position.z), position);
        return math.sqrt(nearest);
    }

    private bool IsNearViewer(float2 position, bool wasFar = true)
        => !ColonyApproximator.Far(ViewerDistance(position), wasFar, SimulationRules.Active);

    private void UpdateColonyLod(double now)
    {
        var rules = SimulationRules.Active;
        if (_colonies == null) return;
        ObjectInfoRegistry registry = null;
        for (int c = 0; c < _colonies.Count; c++)
        {
            var colony = _colonies[c];
            if (colony.IsWild) continue;
            bool wasFar = colony.IsFar;
            bool nowFar = !IsNearViewer(colony.Nest.Position, wasFar);
            if (wasFar || nowFar) ColonyApproximator.UpdateRange(colony, nowFar, now, rules, _ledger);
            if (nowFar || colony.Sites == null) continue;
            if (wasFar)
            {
                colony.PendingSites = true;
                colony.WaitingForChunkVersion = null;
            }
            if (!colony.PendingSites || _map == null || colony.WaitingForChunkVersion == _map.ChunkSetVersion) continue;
            if (registry == null && ServiceLocator.Services.TryGet(out ObjectSystem objects)) registry = objects.infoRegistry;
            if (registry != null) ColonyDevelopment.MaterializeSites(colony, _map, registry, now);
        }
    }

    [ContextMenu("Save Brain")]
    private void SaveBrain() => SaveBestBrainAsync().Forget();

    [ContextMenu("Load Brain")]
    private void LoadBrain() => LoadBrainAsync(destroyCancellationToken).Forget();

    private string BrainModelName(bool wideSocial) => wideSocial ? savedModelName + "_wide_social" : savedModelName;

    private string ColonyModelName(ColonyState colony)
        => NeuralModelStorage.ColonyFileName(BrainModelName(colony.Brain.WideSocialExecutor), colony.ColonyId);

    private UniTask SaveBrainsForWorldAsync(CancellationToken token)
    {
        if (!_simulationStarted || _brainPool == null || !TheRavine.Base.WorldAuthority.IsAuthority)
            return UniTask.CompletedTask;
        return _brainPool.SaveAsync(BrainModelName(SimulationRules.Active.WideSocialExecutor), token);
    }

    private async UniTaskVoid SaveBestBrainAsync()
    {
        if (_brainPool == null) return;
        await _brainPool.SaveAsync(BrainModelName(SimulationRules.Active.WideSocialExecutor), destroyCancellationToken);
    }

    private async UniTask LoadBrainAsync(CancellationToken token)
    {
        EnsureBrainPool();
        string baseName = BrainModelName(SimulationRules.Active.WideSocialExecutor);
        await _brainPool.LoadAsync(baseName, _colonies, _entities, token);
    }

    private void Start()
    {
        if (session != null) session.StartAsync().Forget();
    }

    public UniTask StopStartupAsync() => session?.StopStartupAsync() ?? UniTask.CompletedTask;

    private async UniTask InitializeSimulationAsync(CancellationToken token)
    {
        if (await DelaySimulation(SimulationRules.Active.StartupDelaySeconds, token)) return;
        token.ThrowIfCancellationRequested();

        var (mapCancelled, map) = await ServiceLocator.WaitUntilServiceReady<MapGenerator>(token).SuppressCancellationThrow();
        if (mapCancelled || token.IsCancellationRequested) return;
        _motion.Inject(map);
        _map = map;
        SeasonClockSource.BindMotifs();
        session.MotifsBound = true;

        var (foodCancelled, foodIndex) = await ServiceLocator.WaitUntilServiceReady<ChunkFoodIndex>(token).SuppressCancellationThrow();
        if (foodCancelled || token.IsCancellationRequested) return;
        _food.Bind(foodIndex, SimulationClock.Time);
        foodIndex.Handled = _handleLog;

        if (map.Events != null)
        {
            map.Events.Season = SeasonClockSource.Instance;
            _fire = map.Events.Fire;
            _wind = map.Events.Wind;
            _weather = map.Events.Weather;
            if (_weather != null)
            {
                if (!simulationOnly) _weather.LightningPresented += OnLightningPresented;
                _weather.ObjectDestroyed += OnWeatherObjectDestroyed;
            }
        }

        if (!simulationOnly) BindWorldAudio(map);

        if (!TheRavine.Base.WorldAuthority.IsAuthority || !isActiveAndEnabled) return;
        var registry = _checkpointRegistry;
        if (registry != null && !registry.OwnsPopulation(CapturePopulation)) return;
        var saved = registry?.LoadedPopulation;
        try
        {
            EnsureBrainPool();
            _siteFood = foodIndex;
            _players.Refresh();
            if (saved == null) CreateColonies(foodIndex);
            else RestoreColonies(saved);
            ApplyScenarioFood(foodIndex);
            InitializePopulation();
            _economy?.Bind(saved == null);
            SetupTransit(saved == null, registry);
            _population.Economy = _economy;
            if (_economy != null) _food.Caravans = _economy.Caravans;
            bool worldBrains = registry != null && registry.HasLoadedWorld;
            if (worldBrains || useSavedBrain)
            {
                try { await LoadBrainAsync(token); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { RavineLog.Warning($"[EntityManager] Using initialized brain: {ex.Message}"); }
            }
            if (token.IsCancellationRequested || this == null || !isActiveAndEnabled || (registry != null && !registry.OwnsPopulation(CapturePopulation))) return;
            if (saved != null)
            {
                RestoreAgents(saved);
                SettleWallets();
            }
            else
            {
                var simRules = SimulationRules.Active;
                ServiceLocator.Services.TryGet(out ObjectSystem stageObjects);
                var stageRegistry = stageObjects != null ? stageObjects.infoRegistry : null;
                double now = SimulationClock.TimeD;
                var extraByColony = new int[_colonies.Count];
                for (int c = 0; c < _colonies.Count; c++)
                {
                    var colony = _colonies[c];
                    if (colony.IsWild) continue;
                    int stage = ColonyDevelopment.DrawStage(simRules);
                    float beforeStage = colony.Nest.Storage;
                    ColonyDevelopment.ApplyStage(colony, stage, simRules, stageRegistry, now, out extraByColony[c]);
                    _ledger.Flows.FoodSpawn += colony.Nest.Storage - beforeStage;
                    ColonyApproximator.UpdateRange(colony, !IsNearViewer(colony.Nest.Position), now, simRules, _ledger);
                    if (!colony.IsFar)
                        ColonyDevelopment.MaterializeSites(colony, _map, stageRegistry, now);
                }

                if (scenario != null && scenario.ColonyCount > 0 && scenario.FoundersPerColony > 0)
                {
                    for (int c = 0; c < _colonies.Count; c++)
                    {
                        var colony = _colonies[c];
                        if (colony.IsWild) continue;
                        var template = simRules.DrawFounderBuilding();
                        int count = scenario.FoundersPerColony + extraByColony[c];
                        for (int i = 0; i < count; i++) SpawnEntity(_population.RandomPosition(colony), colony, FounderContext(colony, template));
                    }
                }
                else
                {
                    var templates = new FounderBuildingTemplate[_population.CivilCount];
                    for (int c = 0; c < templates.Length; c++) templates[c] = simRules.DrawFounderBuilding();
                    for (int i = 0; i < initialCount; i++)
                    {
                        int c = i % _population.CivilCount;
                        var colony = _colonies[c];
                        SpawnEntity(_population.RandomPosition(colony), colony, FounderContext(colony, templates[c]));
                    }
                    for (int c = 0; c < _population.CivilCount; c++)
                    {
                        var colony = _colonies[c];
                        for (int k = 0; k < extraByColony[c]; k++)
                            SpawnEntity(_population.RandomPosition(colony), colony, FounderContext(colony, templates[c]));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            FailStartup(ex);
            return;
        }
        _population.StartPredatorClock(SimulationClock.TimeD);
        _lastColonyTime   = SimulationClock.Time;
        _lastCodexTime    = SimulationClock.TimeD;
#if UNITY_EDITOR
        if (ColonyDebugSettings.Active.ShowNestViews)
            for (int c = 0; c < _colonies.Count; c++) nestViews.Add(this, nestViewPrefab, _colonies[c]);
#endif

        _nextGenerationTime = SimulationClock.Time + SimulationRules.Frame.GenerationInterval;
        _lastNestTime       = SimulationClock.Time;

        _nextFitnessStatsTime = SimulationClock.TimeD;
        _nextEnergySampleTime = SimulationClock.TimeD;
        _nextSoilFeedTime     = SimulationClock.TimeD;
        _lastWarmthDecayTime  = SimulationClock.TimeD;
        _nextSimulationLogTime = SimulationClock.TimeD;
        _tickStartTime        = SimulationClock.TimeD + SimulationRules.Active.TickLoopWarmupSeconds;
        _simulationStarted    = true;
    }


    private static async UniTask<bool> DelaySimulation(float seconds, CancellationToken ct)
    {
        double until = SimulationClock.TimeD + seconds;
        do
        {
            if (await UniTask.Yield(PlayerLoopTiming.Update, ct).SuppressCancellationThrow()) return true;
        }
        while (SimulationClock.TimeD < until);
        return false;
    }

    private void TickAgents(float dt)
    {
        using var scope = TickAgentsMarker.Auto();
        _food.CompleteCritters();
        if (!SimulationRules.Frame.SpatialMemoryEnabled) _planner.Navigation.CancelAll();
        int count = _windowOpen ? _tickCount : _entities.Count;
        bool empty = !_windowOpen && count == 0;
        int batch = empty ? 0 : _tickBudget.Take(dt, SimulationRules.Frame.AgentTickInterval, count, count - _tickCursor);
        double now = SimulationClock.TimeD;
        if (_codex.StepAtBoundary((float)(now - _lastCodexTime), _windowOpen, count, batch))
            _lastCodexTime = now;

        if (empty)
        {
            _tickBudget.Reset();
            _population.ProcessPendingDeaths();
            _population.CheckExtinctions();
            _players.Refresh();
            ExploreRegion();
            UpdateColonyLod(SimulationClock.TimeD);
            _population.TickPredators();
            BeginColonyBatches();
            RunColonyDecisions();
            _population.FlushDeferredDisposals();
            _food.Tick();
            return;
        }

        if (batch > 0)
        {
            if (!_windowOpen)
            {
                RebuildTickSnapshot();
                _planner.Navigation.BeginWindow();
                _windowOpen = true;
            }

            PromoteUrgent(batch);

            int end = _tickCursor + batch;
            if (end > _tickCount) end = _tickCount;

            RunTickBatch(_tickCursor, end);

            _planner.Flush();
            _infection.Spread(_tickSnapshot, _tickCursor, end);

            _transmissions        = _infection.Transmissions;
            _recombinations       = _infection.Recombinations;
            _superinfectionBlocks = _infection.SuperinfectionBlocks;

            _tickCursor = end;
            if (_tickCursor >= _tickCount) CloseTickWindow();
        }

        _food.Tick();
    }

    private void PromoteUrgent(int batch) => TickPromotion.Promote(_tickSnapshot, ref _tickCount, _tickCursor, batch, _urgent);

    private void CloseTickWindow()
    {
        using var scope = CloseWindowMarker.Auto();
        _tickCursor = 0;
        _windowOpen = false;
        _speech.Flush(_grid, SimulationClock.TimeD);
        _population.ProcessPendingDeaths();
        _population.CheckExtinctions();
        _population.TickTransplants();
        _population.ProcessPendingJoins();
        _population.ProcessPendingBodies();
        _population.TickPredators();
        _brainPool?.ApplyPendingGradients();
        _food.PruneUnloaded();
        ExploreRegion();
        UpdateColonyLod(SimulationClock.TimeD);
        TickNests();
        TickColonies();
        if (scenario == null) _population.TickBudding();
        _population.TickMerging();
        _legislator.Tick(_colonies, SimulationClock.TimeD);
        _trader?.Tick(_colonies, SimulationClock.TimeD);
        SweepSkills();
        SolveSkills();
        if (!GraphicsDeviceAvailability.HasDevice) visibility?.Update();

        float now = SimulationClock.Time;
        if (now >= _nextGenerationTime)
        {
            if (SimulationRules.Frame.PeriodicGenotypeOverwrite) EvolveGenotypes();
            _nextGenerationTime = now + SimulationRules.Frame.GenerationInterval;
        }
    }

    private void SweepSkills()
    {
        int live = _entities.Count;
        float now = SimulationClock.Time;
        float dt = now - _lastSkillSweep;
        if (live == 0 || !(dt > 0f)) return;
        using var scope = SkillSweepMarker.Auto();
        ref readonly var r = ref SimulationRules.Frame;
        _lastSkillSweep = now;
        int length = math.clamp((int)math.ceil(live * dt / math.max(r.SkillSweepInterval, 1e-3f)), 1, live);
        if (_skillSweepCursor >= live) _skillSweepCursor = 0;
        _skills.ScheduleDecay(_skillSweepCursor, length, live, now, r.SkillDecayRate, r.SkillSavingsFloor).Complete();
        _skillSweepCursor = (_skillSweepCursor + length) % live;
    }

    private void SolveSkills()
    {
        double now = SimulationClock.TimeD;
        var active = SimulationRules.Active;
        var atlas = SkillAtlas.Active;
        for (int c = 0; c < _colonies.Count; c++)
        {
            var colony = _colonies[c];
            if (now < colony.NextSkillSolve) continue;
            colony.NextSkillSolve = now + active.SkillSolverInterval;
            _skillSolver.Step(colony, _entities, _skills, atlas, active);
        }
    }

    // A snapshot entry that takes part in a tick batch at all.
    public static bool IsTickable(EntityModel e) => e != null && !e.IsDisposed && !e.IsDeathPending;

    private void RunTickBatch(int start, int end)
    {
        using var scope = BatchMarker.Auto();
        BeginColonyBatches();
        _players.Refresh();

        // Survey: the agents that began a cycle get consecutive batch slots, so the job has no gaps.
        _batchMap.Begin(end - start);
        int cycles = 0;
        for (int i = start; i < end; i++)
        {
            var e = _tickSnapshot[i];
            if (!IsTickable(e) || (e.Colony != null && e.Colony.IsFar)) continue;
            if (!e.BeginCycle()) continue;
            _cycleSlots[cycles++] = i;

            BatchIdx slot = _batchMap.Next;
            if (_survey.Write(slot, in e.SurveyQuery)) _batchMap.Commit(i - start, slot);
        }

        int surveyRows = _batchMap.Count;
        if (surveyRows > 0) _survey.Run(_grid, surveyRows);

        // Only the agents that finished the cycle head and tail are scheduled, each persistent row once.
        _activeRows.Begin();
        for (int k = 0; k < cycles; k++)
        {
            int index = _cycleSlots[k];
            var e = _tickSnapshot[index];
            if (e == null || e.IsDisposed || !e.SurveyPending) continue;

            BatchIdx surveySlot = _batchMap.SlotOf(index - start);
            var agent = new AgentIdx(e.ManagerIndex);
            var survey = surveySlot.IsValid ? _survey.Output(surveySlot) : SurveyOutput.None;
            if (!e.ContinueCycle(in survey)) continue;

            _instincts.Write(agent, in e.InstinctInput);
            _utility.Write(agent, in e.UtilityInput);
            _activeRows.TryAdd(agent);
        }

        if (_activeRows.Count > 0)
        {
            JobHandle.CombineDependencies(_instincts.Schedule(_activeRows), _utility.Schedule(_activeRows)).Complete();
            int rows = _activeRows.Count;
            SchedulingCounters.Note(rows, rows, rows, surveyRows, _activeRows.Span, _activeRows.IsContiguous);
        }

        for (int k = 0; k < cycles; k++)
        {
            var e = _tickSnapshot[_cycleSlots[k]];
            if (e == null || e.IsDisposed || !e.CycleActive) continue;
            var agent = new AgentIdx(e.ManagerIndex);
            e.ApplyUtilityPrior(_utility.Output(agent));
            var output = _instincts.Output(agent);
            e.ApplyInstinct(in output);
            e.SubmitDecision(output.NeedsDecision != 0 && (output.Contest == 0 || e.AsksBrain) && !e.IsCommandRunning && !e.Plan.IsActive);
        }

        RunColonyDecisions();
        _population.FlushDeferredDisposals();

        for (int k = 0; k < cycles; k++)
        {
            var e = _tickSnapshot[_cycleSlots[k]];
            if (e == null || e.IsDisposed) continue;
            e.EndCycle();
            if (e.TryTakeReflexAnswer(out var answer)) _instincts.Answer(e.ManagerIndex, in answer);
        }
    }

    private void BeginColonyBatches()
    {
        _brainPool?.BeginDecisionBatches();
    }

    private void RunColonyDecisions()
    {
        _brainPool?.RunDecisions();
    }

    private void RunFlocking()
    {
        int n = _entities.Count;
        for (int i = 0; i < n; i++)
        {
            var agent = _entities[i].BuildBoidAgent();
            _boids.Write(i, in agent);
        }

        _boids.Run(n);

        for (int i = 0; i < n; i++)
        {
            var output = _boids.Output(i);
            _entities[i].SetFlock(in output);
        }
    }

    private void TickColonies()
    {
        var r = SimulationRules.Active;
        double now = SimulationClock.TimeD;
        float  dt  = SimulationClock.Time - _lastColonyTime;
        _lastColonyTime = SimulationClock.Time;

        for (int c = 0; c < _colonies.Count; c++)
        {
            var colony  = _colonies[c];
            if (colony.IsFar) continue;
            var members = colony.Members;
            colony.TickEma(dt);
            if (colony.IsWild)
            {
                UpdatePack(colony, members);
                continue;
            }

            for (int i = 0; i < members.Length; i++)
            {
                var e = _entities[members[i]];
                if (e.IsDisposed || e.IsDeathPending || e.IsJuvenile) continue;

                if (!e.CasteFixed)
                {
                    e.AssignCaste(ChooseCaste(colony, members.Length, e, false));
                    e.NextCasteReview = now + r.CasteReviewInterval;
                    continue;
                }

                if (now >= e.NextCasteReview)
                {
                    e.NextCasteReview = now + r.CasteReviewInterval;
                    colony.CasteCounts[(int)e.Caste]--;
                    var review = ChooseCaste(colony, members.Length, e, true);
                    colony.CasteCounts[(int)e.Caste]++;
                    if (review != e.Caste) e.AssignCaste(review);
                }

                var virology = e.Virology;
                if (virology == null || virology.Modifiers.CasteShift < r.CasteShiftThreshold) continue;
                if (now - e.LastCasteShift < r.CasteShiftCooldown) continue;

                e.LastCasteShift = now;
                e.AssignCaste((Caste)(((int)e.Caste + 1) % (int)Caste.Count));
            }

            var leader = colony.Leader;
            bool vacant = leader == null || leader.IsDisposed || leader.IsDeathPending;
            if (!vacant && now < colony.NextElection) continue;

            colony.NextElection = now + r.LeaderElectionInterval;
            colony.SetLeader(_population.ElectLeader(colony));
        }
    }

    private void UpdatePack(ColonyState colony, ReadOnlySpan<int> members)
    {
        float2 sum = float2.zero;
        int count = 0;
        for (int i = 0; i < members.Length; i++)
        {
            var e = _entities[members[i]];
            if (e.IsDisposed || e.IsDeathPending) continue;
            sum += e.Position2D;
            count++;
        }
        colony.SetPack(count > 0 ? sum / count : float2.zero, count);
    }

    private readonly float[] _casteWeights = new float[(int)Caste.Count];

    private Caste ChooseCaste(ColonyState colony, int members, EntityModel e, bool review)
    {
        var r    = SimulationRules.Active;
        var nest = colony.Nest;
        float inv = 1f / math.max(members - colony.JuvenileCount, 1);
        float4 th = _thresholds.Get(e.ManagerIndex);

        float age   = e.AgeFraction;
        float poly  = r.PolyethismStimulus;
        float young = age < r.NurseAgeEnd ? poly : 0f;
        float mid   = age >= r.NurseAgeEnd && age < r.WorkerAgeEnd ? poly : 0f;
        float old   = age >= r.WorkerAgeEnd ? poly : 0f;
        float winter = SeasonClock.WinterApproach(SimulationClock.Time) * r.PreWinterWorkerStimulus;

        float storage = math.saturate(nest.Storage / math.max(r.NestStorageNorm, 1e-3f));
        Stimulus(Caste.Soldier, math.saturate(nest.Alarm + nest.DangerAtNest + colony.Pressure * r.PressureSoldierGain) + old, th[(int)Caste.Soldier], colony, inv);
        Stimulus(Caste.Worker,  1f - storage + mid + winter,                   th[(int)Caste.Worker],  colony, inv);
        Stimulus(Caste.Scout,   math.saturate(nest.Hunger + (nest.HasFoodPeak ? 0f : r.CasteScoutNoFoodStimulus)) + old, th[(int)Caste.Scout], colony, inv);
        Stimulus(Caste.Nurse,   math.saturate(colony.JuvenileCount * r.CasteNurseGain / math.max(members, 1)) + young, th[(int)Caste.Nurse], colony, inv);

        float total = 0f, top = 0f;
        for (int c = 0; c < _casteWeights.Length; c++)
        {
            total += _casteWeights[c];
            top = math.max(top, _casteWeights[c]);
        }
        if (total <= 1e-6f) return review ? e.Caste : Caste.Worker;
        if (review && _casteWeights[(int)e.Caste] >= top * r.CasteSwitchMargin) return e.Caste;

        float pick = RavineRandom.RangeFloat(0f, total);
        for (int c = 0; c < _casteWeights.Length; c++)
        {
            pick -= _casteWeights[c];
            if (pick <= 0f) return (Caste)c;
        }
        return Caste.Worker;
    }

    private void Stimulus(Caste caste, float need, float threshold, ColonyState colony, float invAdults)
    {
        float s  = math.max(0f, need - colony.CasteCounts[(int)caste] * invAdults);
        float s2 = s * s;
        _casteWeights[(int)caste] = s2 / (s2 + threshold * threshold + 1e-6f);
    }

    private void TickNests()
    {
        using var scope = NestsMarker.Auto();
        float now = SimulationClock.Time;
        float dt  = now - _lastNestTime;
        _lastNestTime = now;

        var r = SimulationRules.Active;
        for (int c = 0; c < _colonies.Count; c++) if (!_colonies[c].IsFar) _colonies[c].Nest.BeginTick(dt);

        for (int c = 0; c < _colonies.Count; c++)
        {
            var colony  = _colonies[c];
            if (colony.IsFar) continue;
            var members = colony.Members;
            int atNest  = 0, restingAtNest = 0, hungryAtNest = 0, nursesAtNest = 0, far = 0;
            float fill  = 0f, diet = 0f, ghrelin = 0f;
            int   hungry = 0;
            float far2  = r.NestRadius * r.NestFarRadiusMul;
            far2 *= far2;
            float2 nestPos = colony.Nest.Position;
            for (int i = 0; i < members.Length; i++)
            {
                var e = _entities[members[i]];
                if (e.IsDisposed) continue;
                fill += e.Digestion.Fill;
                diet += e.Brain.Context.CoordMLP.Params.DietCarnivory;
                ghrelin += e.Ghrelin;
                if (e.IsHungry) hungry++;
                if (math.distancesq(e.Position2D, nestPos) > far2) far++;
                if (!e.IsAtNest) continue;
                atNest++;
                if (e.IsHungry) hungryAtNest++;
                if (e.Caste == Caste.Nurse && e.CasteFixed && !e.IsJuvenile) nursesAtNest++;
                if (e.Plan.Kind == PlanKind.Rest || (e.IsCommandRunning && e.LastAction == EntityAction.Rest)) restingAtNest++;
            }
            colony.Nest.HungryAtNest = hungryAtNest;
            colony.Nest.NursesAtNest = nursesAtNest;

            var foodIndex = FoodIndex;
            colony.Scarcity = colony.IsWild || foodIndex == null
                ? 0f
                : foodIndex.NestScarcity(nestPos, r.ScarcityChunkRadius);

            colony.Nest.EndTick(dt, atNest, colony.Scarcity, colony.Pressure);
            RefreshNestScore(colony);
            colony.RefreshQuorum();

            float inv = members.Length > 0 ? 1f / members.Length : 0f;
            colony.Stats.SampleMembers(fill * inv, restingAtNest * inv,
                math.saturate(colony.Nest.Storage / math.max(r.NestStorageNorm, 1e-3f)));
            colony.Stats.FarShare = far * inv;
            colony.Stats.SampleDiagnostics(diet * inv, ghrelin * inv, hungry * inv);
        }
    }

    public void SetEntityVisible(EntityModel model, bool visible)
    {
        if (model == null || model.IsDisposed) return;
        var culling = model.VisualCulling;
        if (culling == null) return;

        bool wasVisible = culling.IsVisible;
        culling.SetVisible(visible);
        if (visible && !wasVisible && culling.IsVisible) model.NotifyView();
    }

    public void SetEntitiesVisible(IReadOnlyList<EntityModel> targets, bool visible)
    {
        for (int i = 0; i < targets.Count; i++)
            SetEntityVisible(targets[i], visible);
    }

    // Between windows only. Urgent promotions can use the spare slots.
    public static void ReserveSnapshot(int count, ref EntityModel[] snapshot, ref int[] cycles, BatchMap batches)
    {
        int required = checked(count + (count >> 3) + 1);
        int capacity = snapshot.Length;
        if (capacity < required)
        {
            capacity = math.ceilpow2(math.max(64, required));
            snapshot = new EntityModel[capacity];
        }
        if (cycles == null || cycles.Length < capacity) cycles = new int[capacity];
        batches.EnsureCapacity(capacity);
    }

    private void RebuildTickSnapshot()
    {
        using var scope = SnapshotMarker.Auto();
        int count = _entities.Count;

        ReserveSnapshot(count, ref _tickSnapshot, ref _cycleSlots, _batchMap);

        for (int i = 0; i < count; i++)
        {
            var e = _entities[i];
            _tickSnapshot[i] = e;
            e.TickSlot = i;
        }

        if (_tickCount > count)
            Array.Clear(_tickSnapshot, count, _tickCount - count);

        _tickCount = count;

        _grid.Rebuild(_tickSnapshot, _tickCount, tuning.DetectionRadius, _motion.Positions);
        _speech.Flush(_grid, SimulationClock.TimeD);
        RunFlocking();
    }

    private sealed class AgentVisibility : IDisposable
    {
        private readonly EntityManager owner;
        internal AgentVisibility(EntityManager owner) => this.owner = owner;

        private Camera _cullCamera;
        private GlobalSettingsController _settingsCtrl;
        private TheRavine.Base.CameraFrustumState _agentFrustum;
        private NativeArray<int> _agentCullSlots;
        private NativeArray<byte> _agentCullPrev;
        private NativeArray<byte> _agentCullResults;
        private int _lastVisibilityFrame = -1;

        private static void SetEntityLabelNear(EntityModel model, bool near)
        {
            var culling = model.VisualCulling;
            if (culling == null) return;

            bool wasNear = culling.IsLabelNear;
            culling.SetLabelNear(near);
            if (near && !wasNear && culling.IsLabelShown) model.NotifyView();
        }

        private void EnsureAgentCullBuffers(int count)
        {
            if (_agentCullSlots.IsCreated && _agentCullSlots.Length >= count) return;
            int cap = math.ceilpow2(math.max(count, 64));
            ReleaseBuffers();
            _agentCullSlots = new NativeArray<int>(cap, Allocator.Persistent);
            _agentCullPrev = new NativeArray<byte>(cap, Allocator.Persistent);
            _agentCullResults = new NativeArray<byte>(cap, Allocator.Persistent);
        }

        internal void Update()
        {
            if (!owner.cullOutsideActiveChunks || owner._map == null) return;
            int currentFrame = Time.frameCount;
            Camera camera = Camera.main;
            bool cameraChanged = !ReferenceEquals(_cullCamera, camera);
            if (currentFrame == _lastVisibilityFrame && !cameraChanged) return;
            _lastVisibilityFrame = currentFrame;
            _cullCamera = camera;

            bool diag = TheRavine.Base.VisibilityDiagnostics.Enabled;
            long start = diag ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            if (diag) TheRavine.Base.VisibilityDiagnostics.EnsureFrame(currentFrame);
            if (TheRavine.Base.VisibilityDebugOverlay.IsEnabled) TheRavine.Base.VisibilityDebugOverlay.BeginFrame(currentFrame);

            if (camera != null)
            {
                if (TheRavine.Base.VisibilityRuntime.Effective.Agent3DCulling)
                    UpdateVisibility3D(camera, diag, cameraChanged);
                else
                    UpdateVisibilityByCamera(camera, diag, cameraChanged);
                if (diag)
                    TheRavine.Base.VisibilityDiagnostics.Current.CpuAgentCullMs +=
                        (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                return;
            }

            _agentFrustum.Update(null);
            bool hasViewer = owner._map.TryGetViewerChunk(out int vx, out int vz);
            int range = MapGenerator.chunkScale + owner.cullChunkMargin;

            for (int i = 0; i < owner._entities.Count; i++)
            {
                var e = owner._entities[i];
                if (e.IsDisposed || e.IsDeathPending) continue;
                bool visible = true;
                if (hasViewer)
                {
                    float2 p = e.Position2D;
                    visible = math.abs(MapGenerator.ChunkCoord(p.x) - vx) <= range
                           && math.abs(MapGenerator.ChunkCoord(p.y) - vz) <= range;
                }
                owner.SetEntityVisible(e, visible);
            }
        }

        private void UpdateVisibility3D(Camera cam, bool diag, bool cameraChanged)
        {
            int count = owner._entities.Count;
            if (count == 0) return;

            using var scope = TheRavine.Base.VisibilityDiagnostics.AgentCullMarker.Auto();
            ref readonly var cfg = ref TheRavine.Base.VisibilityRuntime.Config;
            ref readonly var eff = ref TheRavine.Base.VisibilityRuntime.Effective;

            float renderScale = 1f;
            if (_settingsCtrl == null) ServiceLocator.Services.TryGet(out _settingsCtrl);
            if (_settingsCtrl != null && _settingsCtrl.Graphics != null)
                renderScale = _settingsCtrl.Graphics.Current;
            _agentFrustum.Update(cam, renderScale);
            if (!_agentFrustum.Valid)
            {
                UpdateVisibilityByCamera(cam, diag, cameraChanged);
                return;
            }

            float radius = math.max(owner.agentBoundsRadius, 0.25f) + cfg.BoundsMargin * 0.25f;
            float height = math.max(owner.agentBoundsHeight, 0.5f) + cfg.AnimationMargin * 0.5f;
            float foot = math.max(owner.agentFootMargin, 0f);
            float maxDist = cfg.AgentPresentationDistance;
            float maxDistSq = maxDist > 0f ? maxDist * maxDist : 0f;
            float effLabelRadius = cfg.AgentLabelDistance > 0f ? cfg.AgentLabelDistance : owner.labelRadius;
            float effHysteresis = cfg.Hysteresis > 0f ? cfg.Hysteresis : owner.labelHysteresis;
            float3 camPos = _agentFrustum.Position;

            TheRavine.Base.TerrainHorizonOcclusion horizon = null;
            bool hasHorizon = eff.TerrainHorizonOcclusion && owner._map.TryGetTerrainHorizon(cam, out horizon);
            bool keepOffCameraShadows = eff.AgentOffCameraShadows && eff.ShadowPassPreserveOffCamera;
            bool debugVis = TheRavine.Base.VisibilityDebugOverlay.IsEnabled;

            NativeArray<float3> positions = owner._motion.Positions;
            int posLen = positions.Length;
            bool parallel = count >= owner.parallelCullThreshold && positions.IsCreated;
            if (parallel)
            {
                EnsureAgentCullBuffers(count);
                for (int i = 0; i < count; i++)
                {
                    var e = owner._entities[i];
                    _agentCullSlots[i] = e != null && !e.IsDisposed && !e.IsDeathPending ? e.ManagerIndex : -1;
                    _agentCullPrev[i] = !cameraChanged && e?.VisualCulling != null && e.VisualCulling.IsVisible ? (byte)1 : (byte)0;
                }

                new AgentVisibilityCuller.AgentFrustumJob
                {
                    Positions = positions,
                    ManagerIndices = _agentCullSlots,
                    WasVisible = _agentCullPrev,
                    Results = _agentCullResults,
                    Frustum = _agentFrustum.Frustum,
                    CameraPos = camPos,
                    Radius = radius,
                    FootMargin = foot,
                    Height = height,
                    MaxDistSq = maxDistSq,
                    Hysteresis = effHysteresis
                }.Schedule(count, 32).Complete();
            }

            int candidates = 0;
            int visibleBodies = 0;
            int rejected = 0;
            int occluded = 0;
            int labels = 0;
            int animations = 0;
            int shadowOnly = 0;

            for (int i = 0; i < count; i++)
            {
                var e = owner._entities[i];
                if (e == null || e.IsDisposed || e.IsDeathPending) continue;
                var culling = e.VisualCulling;
                if (culling == null) continue;
                candidates++;

                int slot = e.ManagerIndex;
                float3 pos = (uint)slot < (uint)posLen ? positions[slot] : (float3)e.Motor.Position();
                float3 boxMin = default;
                float3 boxMax = default;
                byte state;
                bool hasBox;

                if (parallel)
                {
                    state = _agentCullResults[i];
                    hasBox = false;
                }
                else
                {
                    state = AgentVisibilityCuller.ClassifyAgent(pos, radius, foot, height, in _agentFrustum.Frustum,
                        camPos, maxDistSq, effHysteresis, !cameraChanged && culling.IsVisible, out boxMin, out boxMax);
                    hasBox = true;
                }

                if (state == AgentVisibilityCuller.FlagVisible && hasHorizon)
                {
                    if (!hasBox)
                    {
                        boxMin = new float3(pos.x - radius, pos.y - foot, pos.z - radius);
                        boxMax = new float3(pos.x + radius, pos.y + height, pos.z + radius);
                        hasBox = true;
                    }
                    if (horizon.IsOccluded(boxMin, boxMax, cfg.AnimationMargin * 0.5f))
                        state = AgentVisibilityCuller.FlagOccluded;
                }

                if (debugVis && !hasBox)
                {
                    boxMin = new float3(pos.x - radius, pos.y - foot, pos.z - radius);
                    boxMax = new float3(pos.x + radius, pos.y + height, pos.z + radius);
                }

                if (state == AgentVisibilityCuller.FlagVisible)
                {
                    owner.SetEntityVisible(e, true);
                    bool near = AgentVisibilityCuller.IsLabelNear(pos, camPos, effLabelRadius, effHysteresis, !cameraChanged && culling.IsLabelNear);
                    SetEntityLabelNear(e, near);
                    visibleBodies++;
                    if (culling.IsLabelShown) labels++;
                    if (culling.HasActiveAnimation) animations++;
                    if (debugVis)
                        TheRavine.Base.VisibilityDebugOverlay.Record(boxMin, boxMax,
                            TheRavine.Base.VisibilityCullReason.Visible, TheRavine.Base.VisibilityCategory.Agent);
                }
                else
                {
                    if (keepOffCameraShadows && state != AgentVisibilityCuller.FlagDistanceCulled)
                    {
                        culling.SetShadowOnly(true);
                        shadowOnly++;
                        if (debugVis)
                            TheRavine.Base.VisibilityDebugOverlay.Record(boxMin, boxMax,
                                TheRavine.Base.VisibilityCullReason.ShadowOnly, TheRavine.Base.VisibilityCategory.Agent);
                    }
                    else
                    {
                        owner.SetEntityVisible(e, false);
                        if (debugVis)
                            TheRavine.Base.VisibilityDebugOverlay.Record(boxMin, boxMax,
                                state == AgentVisibilityCuller.FlagOccluded
                                    ? TheRavine.Base.VisibilityCullReason.TerrainOccluded
                                    : TheRavine.Base.VisibilityCullReason.FrustumCulled,
                                TheRavine.Base.VisibilityCategory.Agent);
                    }

                    if (state == AgentVisibilityCuller.FlagOccluded) occluded++;
                    else rejected++;
                }
            }

            if (diag)
            {
                ref var stats = ref TheRavine.Base.VisibilityDiagnostics.Current;
                stats.CandidateAgents = candidates;
                stats.VisibleAgentBodies = visibleBodies;
                stats.FrustumRejectedAgents = rejected;
                stats.OccludedAgents = occluded;
                stats.VisibleAgentLabels = labels;
                stats.ActiveVisualAnimations = animations;
                stats.ShadowOnlyAgentBodies = shadowOnly;
            }
        }

        private void UpdateVisibilityByCamera(Camera cam, bool diag, bool cameraChanged)
        {
            Vector3 cp = cam.transform.position;
            math.sincos(math.radians(cam.transform.eulerAngles.y), out float yawSin, out float yawCos);
            float2 forwardAxis = new float2(yawSin, yawCos);
            float2 rightAxis = new float2(yawCos, -yawSin);
            float margin = owner.cullAxisMargin;
            bool ortho = cam.orthographic;
            float orthoHalf = cam.orthographicSize * cam.aspect;
            float halfWidthPerDepth = math.tan(math.radians(cam.fieldOfView * 0.5f)) * cam.aspect;
            float height2 = cp.y * cp.y;
            bool labelLod = owner.labelRadius > 0f;
            float labelShow2 = owner.labelRadius * owner.labelRadius;
            float labelHide = owner.labelRadius * (1f + owner.labelHysteresis);
            float labelHide2 = labelHide * labelHide;
            float labelHeight2 = ortho ? 0f : height2;

            int candidates = 0;
            int visibleBodies = 0;
            int rejected = 0;
            int labels = 0;
            int animations = 0;

            for (int i = 0; i < owner._entities.Count; i++)
            {
                var e = owner._entities[i];
                if (e.IsDisposed || e.IsDeathPending) continue;
                candidates++;

                float2 p = e.Position2D;
                float2 rel = new float2(p.x - cp.x, p.y - cp.z);
                float forward = rel.x * forwardAxis.x + rel.y * forwardAxis.y;
                bool visible = forward >= -margin;
                if (visible)
                {
                    float halfWidth = ortho ? orthoHalf : math.sqrt(forward * forward + height2) * halfWidthPerDepth;
                    visible = math.abs(rel.x * rightAxis.x + rel.y * rightAxis.y) <= halfWidth + margin;
                }
                owner.SetEntityVisible(e, visible);

                if (!visible)
                {
                    rejected++;
                    continue;
                }
                visibleBodies++;
                var culling = e.VisualCulling;
                if (culling == null) continue;
                bool near = !labelLod || math.lengthsq(rel) + labelHeight2 <= (!cameraChanged && culling.IsLabelNear ? labelHide2 : labelShow2);
                SetEntityLabelNear(e, near);
                if (culling.IsLabelShown) labels++;
                if (culling.HasActiveAnimation) animations++;
            }

            if (diag)
            {
                ref var stats = ref TheRavine.Base.VisibilityDiagnostics.Current;
                stats.CandidateAgents = candidates;
                stats.VisibleAgentBodies = visibleBodies;
                stats.FrustumRejectedAgents = rejected;
                stats.VisibleAgentLabels = labels;
                stats.ActiveVisualAnimations = animations;
            }
        }

        public void Dispose()
        {
            _cullCamera = null;
            _settingsCtrl = null;
            ReleaseBuffers();
        }

        private void ReleaseBuffers()
        {
            if (_agentCullSlots.IsCreated) _agentCullSlots.Dispose();
            if (_agentCullPrev.IsCreated) _agentCullPrev.Dispose();
            if (_agentCullResults.IsCreated) _agentCullResults.Dispose();
        }
    }

    public void CompletePending() => _food?.CompletePending();

    public void DropCarriedObjects()
    {
        for (int i = 0; i < _entities.Count; i++)
        {
            var agent = _entities[i];
            if (!agent.IsDisposed && agent.HasHeldObject)
                agent.DropHeldObject(agent.IsDeathPending ? agent.DeathPosition : agent.Position2D);
        }
    }

    public void ReleaseServices()
    {
        enabled = false;
        session?.Dispose();
    }

    private void UnregisterServices()
    {
        if (session.EnvironmentBound) RippleStampSystem.OnSplash -= OnSplash;
        _checkpointRegistry?.ReleasePopulation(CapturePopulation);
        _checkpointRegistry = null;
        _codexSave?.Dispose();
        _economySave?.Dispose();
        _transitSave?.Dispose();
        _transitSave = null;
        _brainSave?.Dispose();
        _brainSave = null;
        _entropySave?.Dispose();
        _entropySave = null;
        session.Registrations.Dispose();
    }

    private void BindWorldAudio(MapGenerator map)
    {
        ServiceLocator.Services.TryGet(out WindField ambientWind);
        ServiceLocator.Services.TryGet(out ObjectSystem soundObjects);
        var probe = new TheRavine.EntityControl.WorldAmbienceProbe(map, soundObjects != null ? soundObjects.infoRegistry : null, _weather, _fire, ambientWind);
        session.EnvironmentBound = true;
        AmbientSystem.Instance?.SetEnvironment(probe);
        MusicSystem.Instance?.SetEnvironment(probe);
        RippleStampSystem.OnSplash += OnSplash;
    }

    private static void OnSplash(SplashEvent splash)
    {
        var director = WorldSoundDirector.Instance;
        if (director == null || !director.HasListener) return;
        var request = SoundRequest.Create(SoundCue.WaterRipple, splash.Position, splash.Energy)
            .WithSurface(SoundSurface.Water, 0);
        director.Submit(in request);
    }

    private static TheRavine.Base.WorldConfiguration WorldFeatures()
    {
        if (ServiceLocator.Services.TryGet(out TheRavine.Base.WorldRegistry registry) && registry.HasLoadedWorld)
            return registry.GetCurrentConfig();
        // Without a world the rules asset alone decides on the economy.
        return new TheRavine.Base.WorldConfiguration { featureEconomy = false, startingSettlements = -1 };
    }

    private SimulationRules ResolveRules()
    {
        if (rules == null) return null;
        if (!ServiceLocator.Services.TryGet(out TheRavine.Base.WorldRegistry registry) || !registry.HasLoadedWorld) return rules;

        var state = registry.GetCurrentState();
        float[] multipliers = state.rulesMultipliers;
        if (multipliers == null || multipliers.Length != (int)VarianceAxis.Count)
        {
            multipliers = rules.RollVariance(state.seed);
            registry.UpdateState(s => s.rulesMultipliers = multipliers);
        }

        WorldVariance = multipliers;
        return rules.CreateVariant(multipliers);
    }

    private void OnDestroy() => session?.Dispose();

    private void ShutdownSimulation()
    {
        if (session.MotifsBound) SeasonClockSource.UnbindMotifs();
        if (session.Audio != null) session.Audio.enabled = false;
        if (session.Labels != null) session.Labels.enabled = false;
        _simulationStarted = false;
        OnEntitySpawned = null;
        OnEntityDied = null;
        UnregisterServices();
        _population?.DiscardEntities();
        _soilFeed?.Dispose();
        if (_food?.Index != null && ReferenceEquals(_food.Index.Handled, _handleLog)) _food.Index.Handled = null;
        _food?.Dispose();
        _simulationLog?.Dispose();
        _anomalies?.Unbind();
        _puppets?.Dispose();
        _patterns = null;
        _caravanViews?.Dispose();
        _transitViews?.Dispose();
#if UNITY_EDITOR
        nestViews.Dispose();
#endif
        _fire = null;
        _wind = null;
        if (_weather != null)
        {
            _weather.LightningPresented -= OnLightningPresented;
            _weather.ObjectDestroyed -= OnWeatherObjectDestroyed;
        }
        TheRavine.Base.WorldEntropy.Reset();
        _weather = null;
        if (session.EnvironmentBound)
        {
            AmbientSystem.Instance?.SetEnvironment(null);
            MusicSystem.Instance?.SetEnvironment(null);
        }
        _infection?.Dispose();
        _population?.FlushDeferredDisposals();
        _population = null;
        _planner?.Dispose();
        _motion?.Dispose();
        visibility?.Dispose();
        _instincts?.Dispose();
        _survey?.Dispose();
        _activeRows?.Dispose();
        _boids?.Dispose();
        _utility?.Dispose();
        _thresholds?.Dispose();
        _skills?.Dispose();
        _speech?.Dispose();
        _noveltyProgress?.Dispose();
        _lifeLog?.Dispose();
        _experimentLogs?.Dispose();
        _helpLog?.Dispose();
        _grid.Dispose();
        _colonies?.Dispose();
        _brainPool?.Dispose();
        _brainPool = null;
        ColonyDebugSettings.Release();
        NeuralModelStorage.ClearWorldDirectory();
    }
}
