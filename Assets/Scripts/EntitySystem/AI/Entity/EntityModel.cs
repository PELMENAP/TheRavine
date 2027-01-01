using UnityEngine;
using TheRavine.EntityControl;
using System;
using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.EntityControl.Virology;

public partial class EntityModel : IEntity, IFoodReceiver, TheRavine.EntitySystem.Biosphere.ICellGrazeReceiver
{
    public enum FitnessEvent { FoodEaten, Reproduced, DamageDealt }

    private const int ActionCount = ActionCatalog.Count;

    public StatsComponent Stats { get; private set; }
    public PerceptionComponent Perception { get; private set; }
    public BrainComponent Brain { get; private set; }
    public SpeechComponent Speech { get; private set; }
    public PointsOfInterestComponent Points { get; private set; }
    public VirologyComponent Virology { get; private set; }
    public DigestionComponent Digestion { get; private set; }
    public VisualCullingComponent VisualCulling { get; set; }

    private readonly ObservableValue<bool> _isActive = new(true);
    public IReadOnlyValue<bool> IsActive => _isActive;
    public event System.Action OnUpdate;
    public bool IsDisposed { get; private set; }
    public void Activate() => _isActive.Value = true;
    public void Deactivate() => _isActive.Value = false;

    public IEntityMotor Motor { get; private set; }
    public EntityTuning Tuning { get; private set; }
    public GameObject SelfObject { get; private set; }

    public ColonyState Colony { get; private set; }
    public int ColonyIndex => Colony != null ? Colony.Index : 0;
    public int ColonyId    => Colony != null ? Colony.ColonyId : 0;
    public int ColonySlot = -1;
    public NestState Nest { get; private set; }
    public MovePlanner Planner { get; private set; }
    public MortalityComponent Mortality { get; private set; }

    public int EntityId { get; private set; }
    public void AssignId(int id) => EntityId = id;
    public ParentRef Parent { get; private set; }
    public int MateId { get; private set; }
    public uint MateLoci { get; private set; }

    internal void SetLineage(int mateId, uint loci)
    {
        MateId   = mateId > 0 ? mateId : 0;
        MateLoci = loci;
    }
    public Caste Caste { get; private set; } = Caste.Worker;

    private InstinctInput _instinctInput;
    public ref readonly InstinctInput InstinctInput => ref _instinctInput;
    public uint InstinctLatches { get; private set; }
    private bool _eatFailed;
    public bool IsHungry => (InstinctLatches & InstinctBits.Hungry) != 0;
    public bool IsSated  => Digestion != null && Digestion.Fill >= Brain.Context.CoordMLP.Params.SatedFill;

    public float CarryFullFraction
    {
        get
        {
            float mul = Brain?.Context?.CoordMLP != null ? Brain.Context.CoordMLP.Params.CarryFullMul : 1f;
            return math.min(SimulationRules.Frame.CarryFullFraction * mul, 1f);
        }
    }

    public bool RestBlockedByHunger
    {
        get
        {
            ref readonly var g = ref Brain.Context.CoordMLP.Params;
            ref readonly var r = ref SimulationRules.Frame;
            if (r.MealForecastSeconds > 0f && Digestion != null && Digestion.Forecast(r.MealForecastSeconds,
                    true, Tuning.DigestionMul, r.BasalEnergyDrain * Tuning.BasalDrainMul, in r) > 0f) return false;
            return CreatureCore.RestBlockedByHunger(Stats.En, Stats.MaxEnergy, IsHungry, g.HungerOn, g.HungryRest);
        }
    }

    public int PlanMaxFailures
        => math.max(0, (int)math.round(SimulationRules.Frame.PlanMaxFailures * Brain.Context.CoordMLP.Params.PlanPatience));

    public int HuntMaxStrikes
        => math.max(1, (int)math.round(SimulationRules.Frame.HuntMaxStrikes * Brain.Context.CoordMLP.Params.HuntPersistence));

    private PlanRunner _plan;
    public PlanRunner Plan => _plan;
    private bool _hasThreat;
    private bool _targetWeak;
    public PlanHint PlanHints => ComputePlanHints(_hasThreat);

    public float Stress { get; private set; }
    private HelpLog _helpLog;
    public HelpLog Help => _helpLog;
    private float _stressSmooth;
    private float _aloneSeconds;
    private int _kinNear;
    private int _near;
    private int _alarmNear;
    public int StressLevel { get; private set; }
    public float StressSmooth => _stressSmooth;
    public float LonelySeconds => _aloneSeconds;
    public float StressEffect => CreatureCore.StressEffect(_stressSmooth, StressLevel, in SimulationRules.Frame);

    public void AddStress(float amount, ColonyStats.StressSource source = ColonyStats.StressSource.Threat)
    {
        float before = Stress;
        Stress = math.saturate(Stress + math.max(0f, amount) * Practice.StressGain);
        if (Stress > before) Colony?.Stats.RecordStress(source, Stress - before);
    }

    private float _extrinsicReward;
    public void AddExtrinsicReward(float reward) => _extrinsicReward += reward;
    public float ConsumeExtrinsicReward()
    {
        float r = _extrinsicReward;
        _extrinsicReward = 0f;
        return r;
    }

    public bool IsCommandRunning => _runner != null && _runner.IsRunning;
    public CommandSource CurrentSource => _runner != null ? _runner.CurrentSource : CommandSource.Brain;
    public bool IsAliveForPlan => IsAliveForTick();
    public ulong LineageId => Virology != null ? Virology.EndogenousLineage : 0UL;
    public float CarryCapacity => Stats != null ? Stats.MaxEnergy * SimulationRules.Frame.StomachCapacityFraction * _casteMods.Carry : 0f;

    private CasteModifiers _roleMods = CasteModifiers.Neutral;
    private CasteModifiers _casteMods = CasteModifiers.Neutral;
    public ref readonly CasteModifiers CasteMods => ref _casteMods;
    public bool IsWild => Colony != null && Colony.IsWild;

    private readonly float2[] _dirVec    = new float2[(int)DirectionKind.Count];
    private readonly float[]  _dirRadius = new float[(int)DirectionKind.Count];
    private ushort _dirMask;
    private float  _ouAngle;
    public ushort DirectionMask => _dirMask;
    public float OuAngle => _ouAngle;

    private readonly float[] _planRewardEma = new float[PlanCatalog.Count];
    public float PlanRewardEma(PlanKind plan) => plan < PlanKind.Count ? _planRewardEma[(int)plan] : 0f;

    private float _dopamine, _cortisol, _oxytocin, _ghrelin;
    public float Dopamine => _dopamine;
    public float Cortisol => _cortisol;
    public float Oxytocin => _oxytocin;
    public float Ghrelin  => _ghrelin;
    private int   _kinCrowd;

    public float MaxAge { get; private set; } = float.MaxValue;
    public float AgeFraction => CreatureCore.AgeFraction(TimeAlive, MaxAge);
    public double NextCasteReview;
    private float _immuneUpkeepMul = 1f;

    private bool _sick;
    public bool IsSick => _sick;
    public bool IsNight => _night;
    private bool _kinSick;
    private bool _onForeignTerritory;
    private float _season;
    private float _winterApproach;
    private bool  _winter;
    private bool  _dormant;
    private double _dormantBlockUntil;
    public bool IsDormant => _dormant;

    private float2 _recruitTarget;
    private double _recruitUntil = double.NegativeInfinity;
    public bool   IsRecruited   => SimulationClock.TimeD < _recruitUntil;
    public float2 RecruitTarget => _recruitTarget;
    public void   ClearRecruit() => _recruitUntil = double.NegativeInfinity;
    public void Recruit(float2 target, double until)
    {
        _recruitTarget = target;
        _recruitUntil  = until;
    }

    private float2 _foodSite;
    private bool   _hasFoodSite;
    public void NoteFoodSite(float2 p)
    {
        _foodSite    = p;
        _hasFoodSite = true;
    }
    public bool TryGetFoodSite(out float2 site)
    {
        site = _foodSite;
        return _hasFoodSite;
    }

    public float StoredTotal { get; private set; }
    public void RecordStored(float amount) => StoredTotal += math.max(0f, amount);

    private UtilityFeatures _utility;
    public ref readonly UtilityFeatures UtilityInput => ref _utility;

    private FoodTraits _foodTraits;

    private CasteThresholdSystem _thresholds;
    private SkillGraphStore _skills;

    private double _lastAlarmCry = double.NegativeInfinity;

    private EntityTuning _baseTuning;
    public bool   CasteFixed { get; private set; }
    public double LastCasteShift = double.NegativeInfinity;
    public bool   IsJuvenile => TimeAlive < SimulationRules.Frame.JuvenileTime;
    public float  RestHealMul { get; private set; } = 1f;

    public bool IsLeader { get; private set; }
    public void SetLeader(bool leader)
    {
        IsLeader = leader;
        Brain?.Context.SetPositiveAdvantageScale(leader ? SimulationRules.Frame.LeaderPositiveAdvMul : 1f);
    }

    public float2 Heading { get; private set; }
    private float2 _lastPos;
    private bool   _hasLastPos;

    private BoidOutput _flock;
    public float2 FlockSteer => _flock.Steer;
    public void SetFlock(in BoidOutput flock) => _flock = flock;

    public BoidAgent BuildBoidAgent()
    {
        var g = Brain.Context.CoordMLP.Params;
        var aux = Brain.Context.CoordAux;
        float isolate = Virology != null ? Virology.Modifiers.Isolate * SimulationRules.Frame.IsolateStrength : 0f;
        float social  = math.max(0f, (1f + aux.x) * (1f - isolate));
        float spacing = (1f + aux.y) * (1f + isolate);
        ref readonly var r = ref SimulationRules.Frame;
        return new BoidAgent
        {
            Position = Position2D,
            Heading  = Heading,
            Weights  = IsWild ? new float3(r.PackBoidSeparation, r.PackBoidAlignment, r.PackBoidCohesion) : new float3(g.BoidSeparation * spacing, g.BoidAlignment * social, g.BoidCohesion * social),
            Colony   = ColonyIndex,
            Active   = (byte)(IsDisposed || IsDeathPending ? 0 : 1),
            Plan     = (byte)(_plan != null ? _plan.Kind : PlanKind.Count),
            Night    = (byte)(_night ? 1 : 0),
        };
    }

    private EntityModel _nearestForeign;
    private float       _nearestForeignDistance = -1f;
    private StatsComponent _harmKey;
    private EntityModel    _harmModel;
    private EntityModel    _foreignSourceModel;
    private float          _harmPrevHp;
    private float          _familiarity;
    private float          _foreignFamiliarity;
    private float          _playerFamiliarity;
    private readonly StrangerMemory _strangers = new();
    public float Familiarity => _familiarity;
    private PlayerPresence _players;
    private bool      _playerValid;
    private float2    _playerPos;
    private float     _playerDistance = -1f;
    private Transform _playerTransform;
    private bool      _night;

    public bool  PlayerNear     => _playerValid;
    public float PlayerDistance => _playerDistance;
    public PlayerPresence Players => _players;

    public bool IsFrenzied => Virology != null && Virology.Modifiers.BiteSeek >= SimulationRules.Frame.BiteSeekOwnThreshold;

    private EntityModel ValidForeign
    {
        get
        {
            var f = _nearestForeign;
            return f != null && !f.IsDisposed && !f.IsDeathPending ? f : null;
        }
    }

    public HuntTarget CachedHuntTarget => SelectHuntTarget(out _);
    public bool HasHuntTarget => SelectHuntTarget(out _).IsValid;

    public float HuntTargetDistance
    {
        get
        {
            SelectHuntTarget(out float distance);
            return distance;
        }
    }

    private HuntTarget SelectHuntTarget(out float distance)
    {
        var foreign = ValidForeign;
        bool player = _playerValid && _playerTransform != null;
        if (foreign != null && InTruce(_foreignFamiliarity)) foreign = null;
        if (player && InTruce(_playerFamiliarity)) player = false;
        if (foreign != null && (!player || _nearestForeignDistance <= _playerDistance))
        {
            distance = _nearestForeignDistance;
            return new HuntTarget(foreign, null);
        }
        if (player)
        {
            distance = _playerDistance;
            return new HuntTarget(null, _playerTransform);
        }
        distance = 0f;
        var nearest = CachedNearest;
        if (nearest == null || !IsFrenzied) return default;
        if (!SimulationRules.Frame.FrenzyTargetsOwnColony && nearest.Colony == Colony) return default;
        distance = _nearestDistance;
        return new HuntTarget(nearest, null);
    }

    private float2[] _trail;
    private int      _trailHead;
    private int      _trailCount;
    private double   _nextTrailSample;

    internal void RestoreCondition(in PopulationSnapshot.Agent saved)
    {
        TimeAlive = saved.Age;
        Caste = (Caste)saved.Caste;
        CasteFixed = saved.Fixed;
        if (CasteFixed && !IsWild)
        {
            _roleMods = CasteModifiers.For(Caste);
            ApplyTuning(false);
            Brain.Context.CasteMask = ActionMask(Caste);
            Brain.Context.SetGroup((int)Caste);
        }
        Stress = math.saturate(saved.Stress);
        _stressSmooth = Stress;
        _aloneSeconds = math.max(saved.LonelySeconds, 0f);
        StressLevel = math.min((int)saved.StressLevel, CreatureCore.StressHigh);
        Stats.Hp = math.min(saved.Health, Stats.MaxHealth);
        Stats.En = math.min(saved.Energy, Stats.MaxEnergy);
        Digestion.Ingest(saved.Stomach);
        Carry(saved.Carrying);
        RestoreHeldObject(in saved);
        _attackReadyTime = SimulationClock.TimeD + saved.AttackRemaining;
        NextCasteReview = SimulationClock.TimeD + saved.ReviewRemaining;
        BeginHomeostasis();
    }

    internal void RestoreParent(EntityModel parent, int id) => Parent = new ParentRef(parent, id);

    public void AssignCaste(Caste caste)
    {
        Caste      = caste;
        CasteFixed = true;
        _roleMods  = CasteModifiers.For(caste);
        ApplyTuning();
        Brain.Context.CasteMask = ActionMask(caste);
        Brain.Context.SetGroup((int)caste);
        SyncCount();
    }

    private int _countBucket = ColonyState.NoBucket;

    public void SyncCount()
    {
        var colony = Colony;
        int bucket = colony == null || IsWild ? ColonyState.NoBucket
            : IsJuvenile ? ColonyState.JuvenileBucket
            : CasteFixed ? (int)Caste
            : ColonyState.NoBucket;
        if (bucket == _countBucket) return;

        if (colony != null)
        {
            colony.Count(_countBucket, -1);
            colony.Count(bucket, 1);
        }
        _countBucket = bucket;
    }

    public void ClearCount()
    {
        Colony?.Count(_countBucket, -1);
        _countBucket = ColonyState.NoBucket;
    }

    // Without a nest a body still has hands: taking, putting and making need no colony.
    private const int HandMask = (1 << (int)EntityAction.Take) | (1 << (int)EntityAction.Put) | (1 << (int)EntityAction.Craft);

    private int ActionMask(Caste caste)
        => ActionCatalog.CasteActionMask(caste)
         & (IsWild ? ActionCatalog.SolitaryActionMask
             | (SimulationRules.Frame.WildBirths ? 1 << (int)EntityAction.Reproduce : 0)
             | (SimulationRules.Frame.HandleEnabled ? HandMask : 0) : -1);
    public InfectionService Infection { get; private set; }

    public InputVectorizer Vectorizer;

    public float[] LastInput;
    public int LastActionIndex;
    public EntityAction LastAction { get; private set; }
    public void SetLastAction(int index)
    {
        LastActionIndex = index;
        LastAction = (EntityAction)index;
        if ((uint)index < (uint)ActionCount) _actionTimes[index] = SimulationClock.TimeD;
    }

    private readonly double[] _actionTimes = CreateActionTimes();
    public double[] ActionTimes => _actionTimes;

    private static double[] CreateActionTimes()
    {
        var t = new double[ActionCount];
        for (int i = 0; i < t.Length; i++) t[i] = double.NegativeInfinity;
        return t;
    }

    public float SinceAction(EntityAction action)
    {
        double t = _actionTimes[(int)action];
        return double.IsNegativeInfinity(t) ? float.MaxValue : (float)(SimulationClock.TimeD - t);
    }

    private double _threatDisplayTime = double.NegativeInfinity;
    public void NoteThreatDisplay() => _threatDisplayTime = SimulationClock.TimeD;
    public float SinceThreatDisplay
        => double.IsNegativeInfinity(_threatDisplayTime) ? float.MaxValue : (float)(SimulationClock.TimeD - _threatDisplayTime);

    public bool TryGetKinTarget(out float2 position)
    {
        if (IsJuvenile && Parent.TryGet(out var parent))
        {
            position = parent.Position2D;
            return true;
        }
        var kin = CachedNearest;
        if (kin != null && kin.Colony == Colony)
        {
            position = kin.Position2D;
            return true;
        }
        if (IsWild && Colony.PackCount > 1)
        {
            position = Colony.PackCentre;
            return true;
        }
        position = default;
        return false;
    }

    public float TimeAlive { get; private set; }
    private readonly FitnessComponent _fitness = new();
    public FitnessComponent Fitness => _fitness;
    public int   FoodEaten      => _fitness.FoodEaten;
    public int   ReproduceCount => _fitness.ReproduceCount;
    public float DamageDealt    => _fitness.DamageDealt;
    public float FinalFitness   => _fitness.FinalFitness;

    public int PlanSlot = -1;
    private float _planSide = 1f;
    public float NextPlanSide() => _planSide = -_planSide;

    public float Carrying { get; private set; }
    private double _carryStarted;
    public double CarryDuration => Carrying > 0f ? SimulationClock.TimeD - _carryStarted : 0d;

    public void Carry(float energy)
    {
        if (!(energy > 0f) || !math.isfinite(energy)) return;
        if (Carrying <= 0f)
        {
            _carryStarted = SimulationClock.TimeD;
            _carryOrigin  = Motor != null ? Position2D : float2.zero;
        }
        Carrying += energy;
    }
    public float TakeCarried()
    {
        float c = Carrying;
        Carrying = 0f;
        return c;
    }

    private bool _receivedFood;
    public void ReceiveFood(float energy)
    {
        float taken = IngestFood(energy, EatYield(FoodKind.Large));
        _receivedFood = taken > 0f;
        if (_receivedFood) CreditMeal(taken, true);
    }

    internal float MealPending;
    internal void CreditMeal(float taken, bool first)
    {
        Colony?.Stats.RecordFoodEaten(taken);
        float2 here = Position2D;
        Points?.CreditEnergy(in here, taken);
        if (!first) return;
        RegisterFitnessEvent(FitnessEvent.FoodEaten);
        Brain.Context.GoalFoodEaten++;
    }

    public float IngestFood(float raw, float yield)
    {
        float taken = CreatureCore.Ingest(Digestion, raw, yield, out float yieldLoss, out float overflow);
        _ledger.Flows.RawIntake += raw;
        _ledger.Flows.Accepted += taken;
        _ledger.Flows.YieldLoss    += yieldLoss;
        _ledger.Flows.OverflowLoss += overflow;
        return taken;
    }

    public bool ReceiveGraze(float energy, float dose)
    {
        if (IsDisposed || IsDeathPending) return false;
        if (energy > 0f)
        {
            float taken = IngestFood(energy, EatYield(FoodKind.Plant));
            if (taken > 0f) CreditMeal(taken, true);
        }
        float harm = CreatureCore.ToxinCost(dose, in SimulationRules.Frame);
        if (harm > 0f) TakeDamage(harm, null, DeathCause.Toxic);
        return true;
    }

    public bool ConsumeReceivedFood()
    {
        bool r = _receivedFood;
        _receivedFood = false;
        return r;
    }

    private double _warnedUntil = double.NegativeInfinity;
    private float2 _warnSource;
    public bool IsWarned => SimulationClock.TimeD < _warnedUntil;
    public void Warn(double until, float2 source)
    {
        if (until <= _warnedUntil) return;
        _warnedUntil = until;
        _warnSource  = source;
    }

    private double _hazardUntil = double.NegativeInfinity;
    private float2 _hazardSource;

    private EntityModel _lastVictim;
    private double      _lastVictimTime = double.NegativeInfinity;
    public void NoteVictim(EntityModel victim)
    {
        _lastVictim     = victim;
        _lastVictimTime = SimulationClock.TimeD;
    }

    private EntityModel RecentVictim
    {
        get
        {
            var v = _lastVictim;
            if (v == null || v.IsDisposed || v.IsDeathPending) return null;
            return SimulationClock.TimeD - _lastVictimTime < SimulationRules.Frame.WarnWindow ? v : null;
        }
    }

    private EntityModel _lastAttacker;
    private double      _lastAttackTime = double.NegativeInfinity;
    private bool        _threatResolved;
    private float2      _threatSource;

    public bool TryGetThreatSource(out float2 source)
    {
        source = _threatSource;
        return _threatResolved;
    }

    private EntityModel RecentAttacker
    {
        get
        {
            var a = _lastAttacker;
            if (a == null || a.IsDisposed || a.IsDeathPending) return null;
            return SimulationClock.TimeD - _lastAttackTime < SimulationRules.Frame.WarnWindow ? a : null;
        }
    }

    public bool HasDirectThreat => RecentAttacker != null || RecentStriker != null || ThreateningStranger(out _);

    // A cause outside the danger field. Only it may mark Flight: a panic that marked by the field or by stress would feed itself.
    private bool SensesThreat => SimulationClock.TimeD < _hazardUntil || IsWarned || HasDirectThreat;

    private bool  _nestFood;
    public bool   CanEatFromNest => _nestFood;

    public bool IsAtNest { get; private set; }

    public float2 Position2D => Extension.Flat(Motor.Position());

    internal bool IsDryNestSite(float2 site)
        => _map != null && _map.TrySampleHeightBilinear(site.x, site.y, out float height)
           && MapGenerator.AboveWater(_map.Ravine, height, site.y, _map.WaterLevel) > 0f;

    public float GroundSpeedMul = 1f;

    internal float CurrentGroundSpeed => _foodIndex != null && Motor != null ? _foodIndex.GroundSpeedAt(Position2D) : GroundSpeedMul;

    public float SpeedMul => SpeedMulOn(CurrentGroundSpeed);

    internal float SpeedMulOn(float groundSpeed)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float lethargy = Virology != null ? Virology.Modifiers.Lethargy : 0f;
        float mul = (1f - lethargy * r.LethargySlow) * (Carrying > 0f ? r.CarrySpeedMul : 1f) * HeldSpeedMul(in r)
                  * CreatureCore.SenescenceSpeedMul(_senescence, in r) * SkillPractice.Ground(groundSpeed, Practice.SlopePenalty);
        return math.max(mul, r.MinSpeedMul);
    }

    public float AttackDamageMul
        => CombatLaw.FrenzyMul(Virology, in SimulationRules.Frame);

    public float BodyEnergy => Stats.En + (Digestion != null ? Digestion.Stomach : 0f) + Carrying;

    public float EffectiveEnergyNorm
    {
        get
        {
            ref readonly var r = ref SimulationRules.Frame;
            if (Digestion == null) return Stats.En / Stats.MaxEnergy;
            if (r.MealForecastSeconds <= 0f) return (Stats.En + Digestion.Stomach * r.DigestEffActive) / Stats.MaxEnergy;
            return (Stats.En + Digestion.Forecast(r.MealForecastSeconds, false, Tuning.DigestionMul,
                r.BasalEnergyDrain * Tuning.BasalDrainMul, in r)) / Stats.MaxEnergy;
        }
    }

    private TerrainSensor _terrain;
    private ChunkFoodIndex _foodIndex;
    private SeedGut _gut = SeedGut.Empty;
    private TerrainSample _lastTerrain = TerrainSample.Invalid;

    public ref readonly TerrainSample LastTerrain => ref _lastTerrain;

    public float2 DeathPosition;
    public int GridSlot = -1;
    public bool IsDeathPending { get; private set; }
    public void MarkDeathPending()
    {
        IsDeathPending = true;
        _grid?.NoteDeath(this);
    }

    private int _managerIndex = -1;
    public int ManagerIndex
    {
        get => _managerIndex;
        set
        {
            _managerIndex = value;
            Motor?.BindSlot(value);
        }
    }

    private readonly float[] _decisionInput = new float[InputVectorizer.VectorSize];
    public float[] DecisionInput => _decisionInput;

    private EntitySpatialGrid _grid;
    private SpeechBus _speechBus;
    private BehaviourDescriptorLog _descriptors;
    private BehaviourMotifLog _motifs;
    private readonly float[] _predisposition = new float[SimulationRules.PredispositionSize];
    private readonly float[] _skillInput = new float[InputVectorizer.SkillSlots];
    private static readonly EntityModel[] Neighbors = new EntityModel[16];

    private long  _foodCell;
    private float _foodDistance = -1f;
    private bool  _foodValid;
    private bool  _foodIsCritter;
    private bool  _foodIsCell;

    public bool  CachedFoodValid    => _foodValid;
    public bool  CachedFoodIsCritter => _foodIsCritter;
    public bool  CachedFoodIsCell   => _foodIsCell;
    public long  CachedFoodCell     => _foodCell;
    public float CachedFoodDistance => _foodDistance;
    public void  InvalidateCachedFood() { _foodValid = false; _foodIsCritter = false; _foodIsCell = false; }

    public bool StrikeCritter(out float energy)
    {
        var tuning = Tuning;
        HeldThing held = Held;
        if (!CreatureCore.StrikeCritter(_foodIndex, Position2D, in tuning, in SimulationRules.Frame, out energy, in held)) return false;
        if (held.IsWeapon) Train(SkillEvent.Tool);
        WearHeld(held.BlowBreaks(RavineRandom.RangeFloat() / Practice.ToolWear));
        return true;
    }

    // A critter seen as food is killed first; what the strike reached the hands reach too, so the corpse is not lost at the edge of eatRange.
    public bool TryHuntCritter(int colonyId, out long cell)
    {
        cell = 0L;
        float2 at = Position2D;
        return StrikeCritter(out _)
            && _foodIndex.TryFindNearestFood(at.x, at.y, math.max(SimulationRules.Frame.EatRange, Tuning.AttackRange), out cell, out _, colonyId);
    }

    private EntityModel _nearest;
    private float       _nearestDistance = -1f;

    public EntityModel CachedNearest =>
        _nearest != null && !_nearest.IsDisposed && !_nearest.IsDeathPending ? _nearest : null;
    public float CachedNearestDistance => _nearestDistance;

    private readonly IEntityCommand[] _commands = new IEntityCommand[ActionCount];
    private EntityCommandRunner _runner;


    private double    _attackReadyTime;
    private double    _lastCycleTime;
    private DayCycle  _dayCycle;
    private int       _crowd;
    private float     _lastDanger;

    private double _driveIntegral;
    private double _decisionIntegral;
    private double _decisionStart;
    private float  _decisionDrive;

    public bool AttackReady => SimulationClock.TimeD >= _attackReadyTime;
    public double AttackReadyTime => _attackReadyTime;

    public bool TryStartAttackCooldown()
    {
        double now = SimulationClock.TimeD;
        if (now < _attackReadyTime) return false;
        _attackReadyTime = now + Tuning.AttackCooldown;
        return true;
    }

    public void SetUp()
    {
        _lastCycleTime   = SimulationClock.TimeD;
        _attackReadyTime = 0d;
        BeginHomeostasis();
    }

    public event Func<EntityModel, bool> OnReproduceRequest;
    public bool RequestReproduce() => OnReproduceRequest != null && OnReproduceRequest.Invoke(this);

    public ChunkFoodIndex FoodIndex => _foodIndex;

    public float TakeSeed(int origin, float nutrition)
        => _ledger != null
            ? CreatureCore.TakeSeed(ref _gut, _foodIndex, origin, nutrition, in SimulationRules.Frame, ref _ledger.Flows)
            : 0f;

    private EnergyLedger _ledger;
    private WarmthField  _warmth;
    private WorldEconomy _economy;
    public EnergyLedger Ledger => _ledger;

    public void Configure(
        ColonyState colony, EntityBrainContext ctx,
        IEntityMotor motor, IEntityDeathHandler death,
        GameObject selfObject, EntityTuning baseTuning, IBreeder parent = null)
    {
        Colony = colony;
        Parent = new ParentRef(parent as EntityModel, parent != null ? parent.EntityId : 0);
        var brain  = colony.Brain;
        _baseTuning = baseTuning;
        _trail = new float2[math.max(1, SimulationRules.Active.TrailCapacity)];
        ctx.CasteMask = ActionMask(Caste);
        GeneticParameters.ReadPredisposition(in ctx.CoordMLP.Params, _predisposition);
        var rulesA = SimulationRules.Active;
        _roleMods = colony.IsWild ? CasteModifiers.Predator() : CasteModifiers.For(Caste);
        _casteMods = _roleMods;
        if (colony.IsWild) CasteFixed = true;
        var tuning = EntityTuning.Express(in baseTuning, in ctx.CoordMLP.Params, _casteMods);
        MaxAge = CreatureCore.MaxAge(in ctx.CoordMLP.Params, rulesA.BaseMaxAge);
        _immuneUpkeepMul = CreatureCore.ImmuneUpkeepMul(in ctx.CoordMLP.Params, rulesA);
        Motor = motor;
        SelfObject = selfObject;
        Tuning = tuning;

        Stats = new StatsComponent();
        Stats.FillComponent(tuning.MaxHealth, tuning.MaxEnergy);

        Digestion = new DigestionComponent();
        Digestion.Configure(tuning.MaxEnergy * SimulationRules.Active.StomachCapacityFraction);

        ServiceLocator.Services.TryGet(out _grid);
        Perception = new PerceptionComponent(tuning.DetectionRadius, _grid);

        _terrain = new TerrainSensor(ServiceLocator.GetService<MapGenerator>());
        ServiceLocator.Services.TryGet(out _foodIndex);
        if (!ServiceLocator.Services.TryGet(out _ledger)) _ledger = new EnergyLedger();
        ServiceLocator.Services.TryGet(out _warmth);
        ServiceLocator.Services.TryGet(out _map);
        if (ServiceLocator.Services.TryGet(out ObjectSystem objectSystem)) _objectRegistry = objectSystem.infoRegistry;

        ServiceLocator.Services.TryGet(out MovePlanner planner);
        ServiceLocator.Services.TryGet(out _players);
        ServiceLocator.Services.TryGet(out _thresholds);
        ServiceLocator.Services.TryGet(out _skills);
        ServiceLocator.Services.TryGet(out InfectionService infection);
        Nest      = colony.IsWild ? null : colony.Nest;
        Planner   = planner;
        Infection = infection;

        ServiceLocator.Services.TryGet(out _speechBus);
        ServiceLocator.Services.TryGet(out _descriptors);
        ServiceLocator.Services.TryGet(out _motifs);
        ServiceLocator.Services.TryGet(out _helpLog);
        ServiceLocator.Services.TryGet(out _handleLog);
        ServiceLocator.Services.TryGet(out _knowledge);
        ServiceLocator.Services.TryGet(out _economy);
        Speech = new SpeechComponent();
        _voice = SpeechVoiceBank.ClassOf(in ctx.CoordMLP.Params);
        Points = new PointsOfInterestComponent();
        if (SimulationRules.Frame.SpatialMemoryEnabled)
            _memory = new TheRavine.EntitySystem.AI.Perception.SpatialMemory(in ctx.CoordMLP.Params, planner?.Navigation);

        Brain = new BrainComponent(brain, ctx);

        _runner = new EntityCommandRunner(this);
        _plan   = new PlanRunner(this);

        Mortality = new MortalityComponent(Stats);
        Mortality.Died += () =>
        {
            _plan.Interrupt(InterruptCause.Other);
            InterruptCommand();
            if (_gut.Held && _ledger != null) CreatureCore.DropSeed(ref _gut, Position2D, _foodIndex, false, ref _ledger.Flows);
        };
        Mortality.Died += () => death?.OnDeath();

        float startHealth = colony.IsWild ? tuning.MaxHealth : tuning.MaxHealth * rulesA.JuvenileHealthMul;
        if (!colony.IsWild) Stats.Rescale(startHealth, tuning.MaxEnergy);

        Vectorizer = new InputVectorizer(startHealth, tuning.MaxEnergy);

        Virology = CreatureCore.CreateVirology(in ctx.CoordMLP.Params, parent?.Virology, rulesA);
    }

    public void Init()
    {
        _commands[(int)EntityAction.Idle]      = new IdleCommand(this);
        _commands[(int)EntityAction.MoveTo]    = new MoveToCommand(this);
        _commands[(int)EntityAction.Attack]    = new AttackCommand(this);
        _commands[(int)EntityAction.Eat]       = new EatCommand(this);
        _commands[(int)EntityAction.Reproduce] = new ReproduceCommand(this);
        _commands[(int)EntityAction.Signal]    = new SignalCommand(this);
        _commands[(int)EntityAction.Rest]      = new RestCommand(this);
        _commands[(int)EntityAction.Give]      = new GiveCommand(this);
        _commands[(int)EntityAction.Take]      = new TakeCommand(this);
        _commands[(int)EntityAction.Put]       = new PutCommand(this);
        _commands[(int)EntityAction.MoveNest]  = new MoveNestCommand(this);
        _commands[(int)EntityAction.Build]     = new BuildCommand(this);
        _commands[(int)EntityAction.Craft]     = new CraftCommand(this);
    }

    private static readonly Unity.Profiling.ProfilerMarker PerceptionMarker = new("EntityModel.Perception");

    private bool  _cycleActive;
    private float _cycleNow;
    private float _cycleDt;

    public bool CycleActive => _cycleActive;

    private static readonly EntityModel[] ForeignScratch = new EntityModel[16];
    private static ColonyRegistry _registry;

    public float SelectionFitness
    {
        get
        {
            float colony = Colony != null && !Colony.IsWild ? Colony.Score : 0f;
            return CreatureCore.SelectionFitness(GetFitness(), colony, StoredTotal, in SimulationRules.Frame);
        }
    }

    private float2 _den;
    private bool   _hasDen;

    public void InterruptCommand() => _runner?.Interrupt();

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _grid?.NoteDeath(this);

        DeepClean();

        Stats?.Dispose();
        Digestion?.Dispose();
        _fitness.Dispose();
        Perception?.Dispose();
        Speech?.Dispose();
        Points?.Dispose();
        Brain?.Dispose();
        Mortality?.Dispose();
        Virology?.Dispose();
        VisualCulling?.Dispose();

        _isActive.Dispose();
        OnUpdate = null;
    }

    private void DeepClean()
    {
        _runner?.Abandon();
        Planner?.Cancel(this);
        _nearest = null;
        _nearestForeign = null;
        _harmKey = null;
        _harmModel = null;
        _foreignSourceModel = null;
        _familiarity = 0f;
        _foreignFamiliarity = 0f;
        _playerFamiliarity = 0f;
        _strangers.Clear();
        ReleaseNavigation();
        _lastAttacker = null;
        _striker = null;
        _lastVictim = null;
        _playerTransform = null;
        ChunkFoodIndex.DiscardThing(_foodIndex, ref _heldFood);
        Vectorizer?.Dispose();
        Vectorizer = null;
    }
}
