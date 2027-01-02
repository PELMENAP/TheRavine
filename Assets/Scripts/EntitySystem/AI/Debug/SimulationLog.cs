using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;
public sealed partial class SimulationLog : IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const int DeathCount  = (int)DeathCause.Lightning + 1;
    private const int SourceCount = (int)CommandSource.Count;
    private const int AttackCount = (int)ColonyStats.AttackTarget.Count;
    private const int ActionCount = ActionCatalog.Count;
    private const int ActionFields = 4;

    private const int OffBorn           = 0;
    private const int OffDied           = 1;
    private const int OffDeaths         = 2;
    private const int OffActions        = OffDeaths + DeathCount;
    private const int OffPlansStarted   = OffActions + ActionFields * ActionCount;
    private const int OffPlansCompleted = OffPlansStarted + 1;
    private const int OffSources        = OffPlansCompleted + 1;
    private const int OffRelocations    = OffSources + SourceCount;
    private const int OffAttacks        = OffRelocations + 1;
    private const int OffHarm           = OffAttacks + AttackCount;
    private const int OffWarmth         = OffHarm + 1;
    private const int OffAttackFails    = OffWarmth + 1;
    private const int AttackFailCount   = 4;
    private const int OffSourceStarts   = OffAttackFails + AttackFailCount;

    private static readonly EntityAction[] SourceActions =
    {
        EntityAction.MoveTo, EntityAction.Attack, EntityAction.Eat, EntityAction.Rest,
        EntityAction.Signal, EntityAction.Take, EntityAction.Put,
    };

    private static readonly int OffPlanKinds = OffSourceStarts + SourceActions.Length * SourceCount;
    private const int EatFailCount  = (int)ColonyStats.EatFail.Count;
    private const int TakeFailCount = (int)ColonyStats.TakeFail.Count;
    private static readonly int OffFeedFails = OffPlanKinds + PlanCatalog.Count * 2;
    private static readonly int OffBirthFails = OffFeedFails + EatFailCount + TakeFailCount;
    private static readonly int OffGoals = OffBirthFails + (int)ColonyStats.BirthFailure.Count;
    private static readonly int OffGuests = OffGoals + SharedHierarchicalBrain.GoalCount;
    private static readonly int OffReseeds = OffGuests + 2;
    private const int PlanEndFields = 5;
    private const int PlanSecondFields = 3;
    private static readonly int OffPlanEnds = OffReseeds + 1;
    private const int ReproductionFields = 3;
    private static readonly int OffReproduction = OffPlanEnds + PlanCatalog.Count * PlanEndFields;
    private const int StressShareFields = 4;
    private static readonly int OffStressShare = OffReproduction + ReproductionFields;
    private const int BuddingFields = 3;
    private static readonly int OffBudding = OffStressShare + StressShareFields;
    private static readonly int OffHunger = OffBudding + BuddingFields;
    private static readonly int OffAdvice = OffHunger + 1;
    private const int HandleFields = 4;
    private static readonly int OffHandle = OffAdvice + 1;
    // Contests and held reflexes by group, then deaths while holding, held panics survived and not.
    private const int WillFields = 2 * InstinctBits.GroupCount + 3;
    private static readonly int OffWill = OffHandle + HandleFields;
    private const int CraftFields = 4;
    private static readonly int OffCraft = OffWill + WillFields;
    private const int SlotFields = 2;
    private static readonly int OffSlot = OffCraft + CraftFields;
    private static readonly int Stride = OffSlot + SlotFields;
    // Seconds of hungry agents: all, idle, one per plan kind, no food known.
    private static readonly int HungrySeconds = PlanCatalog.Count + 3;

    private const int ResidualColumns = 8;

    private static readonly (string Name, Func<EnergyFlows, float> Get)[] FlowColumns =
    {
        ("flow_food_spawn",        f => f.FoodSpawn),
        ("flow_food_maturation",   f => f.FoodMaturation),
        ("flow_child_start",       f => f.ChildStart),
        ("flow_birth_transfer",    f => f.BirthTransfer),
        ("flow_fuel_heat",         f => f.FuelHeat),
        ("flow_spawn_start",       f => f.SpawnStart),
        ("flow_starvation_return", f => f.StarvationReturn),
        ("flow_clamp_gain",        f => f.ClampGain),
        ("flow_viral_net",         f => f.ViralNet),
        ("flow_rescale_net",       f => f.RescaleNet),
        ("flow_basal",             f => f.Basal),
        ("flow_movement",          f => f.Movement),
        ("flow_digestion_loss",    f => f.DigestionLoss),
        ("flow_speech",            f => f.Speech),
        ("flow_threaten",          f => f.Threaten),
        ("flow_dash",              f => f.Dash),
        ("flow_strike",            f => f.Strike),
        ("flow_reproduce",         f => f.Reproduce),
        ("flow_rest_heal",         f => f.RestHeal),
        ("heal_passive",           f => f.HealPassive),
        ("flow_corpse_spoil",      f => f.CorpseSpoil),
        ("flow_death_loss",        f => f.DeathLoss),
        ("flow_yield_loss",        f => f.YieldLoss),
        ("flow_overflow_loss",     f => f.OverflowLoss),
        ("flow_store_loss",        f => f.StoreLoss),
        ("flow_wilt",              f => f.Wilt),
        ("flow_soil_release",      f => f.SoilRelease),
        ("flow_warmth_draw",       f => f.WarmthDraw),
        ("flow_warmth_decay",      f => f.WarmthDecay),
        ("flow_soil_return",       f => f.SoilReturn),
        ("flow_warmth_emit",       f => f.WarmthEmit),
        ("flow_metabolism_credit", f => f.MetabolismCredit),
        ("flow_critter_seed",      f => f.CritterSeed),
        ("flow_critter_eat",       f => f.CritterEat),
        ("flow_critter_drain",     f => f.CritterDrain),
        ("flow_critter_birth",     f => f.CritterBirth),
        ("flow_critter_death",     f => f.CritterDeath),
        ("flow_gut_hold",          f => f.GutHold),
        ("flow_gut_release",       f => f.GutRelease),
        ("flow_trade_intake",      f => f.TradeIntake),
        ("flow_craft_return",      f => f.CraftReturn),
        ("flow_craft",             f => f.Craft),
        ("meal_raw", f => f.RawIntake),
        ("meal_accepted", f => f.Accepted),
        ("meal_absorbed", f => f.Absorbed),
        ("eat_s", f => f.Eating),
        ("rest_s", f => f.Resting),
        ("move_s", f => f.Moving),
        ("other_s", f => f.Working),
        ("meal_attempts", f => f.Attempts),
        ("fruit_placed", f => f.FruitsPlaced),
        ("fuel_units", f => f.FuelUnits),
        ("loaded_movement", f => f.LoadMovement),
        ("meal_cancelled", f => f.CancelledFood),
        ("fuel_burn", f => f.FuelBurn),
        ("cell_import", f => f.CellImport),
        ("cell_export", f => f.CellExport),
        ("fruit_external", f => f.FruitSource),
        ("cell_failed", f => f.FailedDivisions),
        ("cell_starved", f => f.CellStarved),
        ("cell_founded", f => f.CellFounded),
        ("bird_founder_energy", f => f.BirdSeed),
        ("bird_drain", f => f.BirdDrain),
        ("bird_born", f => f.BirdBorn),
        ("bird_died", f => f.BirdDied),
        ("bird_saturation", f => f.BirdFull),
        ("bird_food", f => f.BirdFood),
        ("wild_immigration", f => f.WildMigration),
        ("wild_born", f => f.WildBorn),
        ("free_spawns", f => f.FreeSpawns),
        ("bird_critter_kills", f => f.BirdHunts),
        ("bird_carrion", f => f.BirdCarrion),
        ("exposed_s", f => f.Exposure),
        ("cell_apoptosis", f => f.CellApoptosis),
        ("cell_debug_kill", f => f.CellCull),
        ("cell_reseed_energy", f => f.CellReseed),
        ("food_import", f => f.FoodImport),
        ("food_export", f => f.FoodExport),
        ("soil_import", f => f.SoilImport),
        ("soil_export", f => f.SoilExport),
        ("corpse_import", f => f.MeatImport),
        ("corpse_export", f => f.MeatExport),
        ("flow_inflow",            f => f.Inflow),
        ("flow_codex",             f => f.Codex),
        ("flow_outflow",           f => f.Outflow),
    };

    private static readonly string[] StockColumns =
    {
        "stock_entities", "stock_nest", "stock_food", "stock_corpses", "stock_soil", "stock_warmth", "stock_critters", "stock_cells", "stock_detritus", "birds", "stock_birds", "stock_fuel", "stock_total",
    };

    private static readonly int WorldOnlyColumns = ResidualColumns + FlowColumns.Length + StockColumns.Length;
    private const int FitnessPrefixColumns = 7;
    private const int SkillCorrMinMembers = 5;
    private static readonly string FitnessPrefixPlaceholder = new string(',', FitnessPrefixColumns);
    private static readonly string FitnessSuffixPlaceholder = new string(',', WorldOnlyColumns - FitnessPrefixColumns);
    private readonly CorrelationAccumulator[] _skillCorr = new CorrelationAccumulator[ColonyRegistry.MaxColonies];
    private CorrelationAccumulator _worldSkillCorr;
    private readonly CorrelationAccumulator[] _obedienceCorr = new CorrelationAccumulator[ColonyRegistry.MaxColonies];
    private CorrelationAccumulator _worldObedienceCorr;
    private readonly BeliefCensus _beliefs = new();
    private static readonly string SensePlaceholder = new string(',', 5);
    private static readonly string VirusPlaceholder = new string(',', 11);
    private const int CritterColumns = 18;
    private static readonly string CritterPlaceholder = new string(',', CritterColumns);
    // One column per critter species of the rules, then FoodWebTail.
    private const string FoodWebTail = ",wood_bites,wood_removed,stone_bites,stone_removed,fertility_mean,flow_wood_intake,plant_species_counts"
        + ",trees,tree_sprouts,critter_strains,wetness_mean,cell_bonded_share,cell_body_mean,cell_body_max";
    private const int FoodWebTailColumns = 14;
    private readonly int _critterSpeciesColumns = CritterSpeciesColumnCount();
    private readonly int[] _plantCounts = new int[ChunkFoodIndex.MaxPlantSpecies];
    private long _prevWoodBites, _prevWoodRemoved, _prevStoneBites, _prevStoneRemoved;
    private long _prevTreeSprouts, _prevStrains;
    private CritterSystem _lastFoodWebCritters;
    private ChunkFoodIndex _lastFoodWebIndex;
    private static readonly string BiospherePlaceholder = new string(',', 12 + ChemistryTable.MaxElements);
    private static readonly string SaturationPlaceholder = new string(',', (int)ColonyArm.Count);
    private static readonly string ConflictPlaceholder = new string(',', GradientConflict.Pairs + GradientConflict.Groups);

    private readonly int[]   _prev          = new int[ColonyRegistry.MaxColonies * Stride];
    private readonly int[]   _delta         = new int[ColonyRegistry.MaxColonies * Stride];
    private readonly float[] _prevLifespan  = new float[ColonyRegistry.MaxColonies];
    private readonly float[] _deltaLifespan = new float[ColonyRegistry.MaxColonies];
    private readonly float[] _prevGuestLifespan  = new float[ColonyRegistry.MaxColonies];
    private readonly float[] _deltaGuestLifespan = new float[ColonyRegistry.MaxColonies];
    private readonly int[]   _current       = new int[Stride];
    private readonly int[]   _world         = new int[Stride];
    private readonly ColonySpeechTables _worldSpeech = new();
    private readonly VirologyCensus _census = new();
    private readonly float[] _geneSpeed  = new float[ColonyRegistry.MaxColonies];
    private readonly float[] _geneDetect = new float[ColonyRegistry.MaxColonies];
    private readonly int[]   _geneCount  = new int[ColonyRegistry.MaxColonies];
    private long _prevInfections, _prevRecoveries, _prevBlocked;
    private long _infections, _recoveries, _blocked;
    private int  _perturbation;
    private int _previousProposals, _previousAccepted;
    private readonly int[] _previousProposalRefusals = new int[(int)CodexError.Count];
    private const int InteractionCount = (int)ColonyStats.Interaction.Count;
    private readonly double[] _previousInteractions = new double[ColonyRegistry.MaxColonies * InteractionCount];
    private readonly double[] _interactionDelta = new double[ColonyRegistry.MaxColonies * InteractionCount];
    private readonly double[] _worldInteractions = new double[InteractionCount];
    private const float SaturationThreshold = 0.95f;
    private readonly long[] _saturated   = new long[(int)ColonyArm.Count];
    private readonly long[] _activations = new long[(int)ColonyArm.Count];
    private readonly bool    _conflictColumns = SimulationRules.Diagnostics.GradientConflictEnabled;
    private readonly double[] _conflictSum = new double[GradientConflict.Pairs + GradientConflict.Groups];
    private readonly int[]    _conflictN   = new int[GradientConflict.Pairs + GradientConflict.Groups];
    private float _prevResidualSum;
    private readonly long[] _previousTraining = new long[ColonyRegistry.MaxColonies * ColonyState.TrainingGroups];
    private readonly long[] _trainingDelta = new long[ColonyRegistry.MaxColonies * ColonyState.TrainingGroups];
    private readonly long[] _worldTraining = new long[ColonyState.TrainingGroups];

    private const int StressBins = 100;
    private const int TickBinsPerMs = 10;
    private const int TickBins = 100 * TickBinsPerMs;
    private readonly int[]   _stressBins  = new int[ColonyRegistry.MaxColonies * StressBins];
    private readonly double[] _stressSum  = new double[ColonyRegistry.MaxColonies];
    private readonly int[]   _stressCount = new int[ColonyRegistry.MaxColonies];
    private readonly int[]   _stressHigh  = new int[ColonyRegistry.MaxColonies];
    private readonly int[]   _worldStressBins = new int[StressBins];
    private readonly int[]   _tickBins = new int[TickBins + 1];
    private long _tickSamples;
    private double _tickMsSum;
    private long _prevAllocated;
    private int _prevFruitEaten;
    private long _windowAllocated;
    private double _prevSampleTime;
    private double _windowSeconds;
    private int _anomalyLoops, _anomalyFarm, _anomalyLaws;
    private float _anomalyConcentration;
    private readonly string _scenarioName;
    private readonly string _flagSet;
    private readonly ExperimentScenario _scenario;
    private readonly bool _hasScenarioSite;
    private readonly FoodZone _scenarioSite;
    private readonly int[] _siteVisitors;
    private int _worldSiteVisitors;
    private readonly AnomalyDetector _anomalies;
    private bool _runWritten;
    private const int StressSourceCount = (int)ColonyStats.StressSource.Count;
    private static readonly ColonyStats.StressSource[] StressColumnOrder =
    {
        ColonyStats.StressSource.Hunger, ColonyStats.StressSource.Cold, ColonyStats.StressSource.Lonely,
        ColonyStats.StressSource.Task, ColonyStats.StressSource.Threat,
    };
    private readonly double[] _prevStressAdded   = new double[ColonyRegistry.MaxColonies * StressSourceCount];
    private readonly double[] _stressAddedDelta  = new double[ColonyRegistry.MaxColonies * StressSourceCount];
    private readonly double[] _prevStressSeconds = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _stressSecondsDelta = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _prevStressHigh    = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _stressHighDelta   = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _worldStressAdded  = new double[StressSourceCount];
    private double _worldStressSeconds, _worldStressHigh;
    private readonly double[] _prevFoodEaten  = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _prevStolen     = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _stolenDelta    = new double[ColonyRegistry.MaxColonies];
    private double _worldStolen;
    private readonly double[] _prevMoved   = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _movedDelta  = new double[ColonyRegistry.MaxColonies];
    private double _worldMoved;
    private readonly double[] _prevWill  = new double[ColonyRegistry.MaxColonies];
    private readonly double[] _willDelta = new double[ColonyRegistry.MaxColonies];
    private double _worldWill;
    private readonly double[] _prevHungry  = new double[ColonyRegistry.MaxColonies * (PlanCatalog.Count + 3)];
    private readonly double[] _hungryDelta = new double[ColonyRegistry.MaxColonies * (PlanCatalog.Count + 3)];
    private readonly double[] _worldHungry = new double[PlanCatalog.Count + 3];
    private readonly bool _buildingColumns = SimulationRules.Diagnostics.BuildingsEnabled;
    private const int BuildFields = 5;
    private long _prevTrades, _prevVolume;
    private readonly long[] _prevDeals = new long[12];
    private double _prevPeddled;
    private double _prevCargoStolen;
    private readonly double[] _prevBuild  = new double[ColonyRegistry.MaxColonies * BuildFields];
    private readonly double[] _buildDelta = new double[ColonyRegistry.MaxColonies * BuildFields];
    private readonly double[] _worldBuild = new double[BuildFields];
    // Post income, rest income and building upkeep of every colony.
    private const int ServiceFields = 3;
    private readonly double[] _prevService  = new double[ColonyRegistry.MaxColonies * ServiceFields];
    private readonly double[] _serviceDelta = new double[ColonyRegistry.MaxColonies * ServiceFields];
    private readonly double[] _worldService = new double[ServiceFields];
    private readonly double[] _buildSampler = new double[BuildFields];
    private readonly double[] _foodEatenDelta = new double[ColonyRegistry.MaxColonies];
    private double _worldFoodEaten;
    private readonly int[] _recycledDelta = new int[ColonyRegistry.MaxColonies];
    private int _worldRecycled;
    private readonly double[] _prevPlanSeconds  = new double[ColonyRegistry.MaxColonies * PlanCatalog.Count * PlanSecondFields];
    private readonly double[] _planSecondsDelta = new double[ColonyRegistry.MaxColonies * PlanCatalog.Count * PlanSecondFields];
    private readonly double[] _worldPlanSeconds = new double[PlanCatalog.Count * PlanSecondFields];
    private const int SocialFields = 8;
    private readonly double[] _prevSocial   = new double[ColonyRegistry.MaxColonies * SocialFields];
    private readonly double[] _socialDelta  = new double[ColonyRegistry.MaxColonies * SocialFields];
    private readonly double[] _worldSocial  = new double[SocialFields];
    private readonly double[] _helpAbs      = new double[ColonyRegistry.MaxColonies];
    private readonly int[]    _helpEntries  = new int[ColonyRegistry.MaxColonies];

    private TextWriter _writer;
    private readonly StringBuilder _row = new(8192);
    private readonly char[] _buffer = new char[4096];

    // Finish one row synchronously. An unusually wide row is transferred in chunks.
    private void CommitRow()
    {
        for (int offset = 0; offset < _row.Length; offset += _buffer.Length)
        {
            int length = Math.Min(_buffer.Length, _row.Length - offset);
            _row.CopyTo(offset, _buffer, 0, length);
            _writer.Write(_buffer, 0, length);
        }
        _writer.WriteLine();
        _row.Clear();
    }
    private readonly bool _perfColumns = ColonyDebugSettings.Active.PerfColumnsEnabled;
    private readonly bool _visColumns = VisibilityDiagnostics.Enabled;
    private PerfRecorders _perf;
    private bool _disposed;
    private string _stamp;
    private ColonySpeechTableLog _speechTables;
    private BrainDistanceLog _brainDistance;

    public bool IsOpen => _writer != null;

    public SimulationLog(TextWriter writer)
    {
        _scenarioName = "none";
        _flagSet = string.Empty;
        _prevAllocated = GC.GetAllocatedBytesForCurrentThread();
        _stamp = "memory";
        _runWritten = true;
        _writer = writer;
        _writer.WriteLine(BuildHeader(_conflictColumns, _perfColumns, _visColumns));
        if (_perfColumns) _perf = new PerfRecorders();
        SchedulingCounters.Enabled = _perfColumns;
    }

    public SimulationLog(string scenarioName = null, string flagSet = null, ExperimentScenario scenario = null, AnomalyDetector anomalies = null, Vector3 scenarioOrigin = default)
    {
        _scenarioName = string.IsNullOrEmpty(scenarioName) ? "none" : scenarioName;
        _flagSet = flagSet ?? string.Empty;
        _scenario = scenario;
        _hasScenarioSite = scenario != null && scenario.TryGetFoodSite(0, scenarioOrigin, out _scenarioSite);
        if (_hasScenarioSite) _siteVisitors = new int[ColonyRegistry.MaxColonies];
        _anomalies = anomalies;
        _prevAllocated = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            string dir = NeuralModelStorage.DebugDirectory;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            _stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
            string path = Path.Combine(dir, $"simulation_log_{_stamp}.csv");
            _writer = new StreamWriter(path, false, new UTF8Encoding(false));
            _writer.WriteLine(BuildHeader(_conflictColumns, _perfColumns, _visColumns));
            _writer.Flush();
            OpenNavigation(dir);
            if (_perfColumns) _perf = new PerfRecorders();
            SchedulingCounters.Enabled = _perfColumns;
            var debug = ColonyDebugSettings.Active;
            if (debug.ColonySpeechTableEnabled) _speechTables = new ColonySpeechTableLog(_stamp);
            if (debug.BrainDistanceEnabled) _brainDistance = new BrainDistanceLog(_stamp, debug.BrainDistanceMaxColonies);
            Application.quitting += Dispose;
        }
        catch (Exception e)
        {
            RavineLog.Warning($"SimulationLog: не удалось открыть файл лога: {e.Message}");
            _writer?.Dispose();
            _writer = null;
        }
    }

    public void NoteTick(long timestampTicks)
    {
        if (_writer == null) return;
        double ms = timestampTicks * 1000d / System.Diagnostics.Stopwatch.Frequency;
        if (!(ms >= 0d)) return;
        int bin = (int)(ms * TickBinsPerMs);
        if (bin > TickBins) bin = TickBins;
        _tickBins[bin]++;
        _tickSamples++;
        _tickMsSum += ms;
    }

    public void Sample(double now, ColonyRegistry colonies, int alive, EnergyLedger ledger, EvolutionService evolution, SpeechBus speech,
        BehaviourDescriptorLog descriptors = null, System.Collections.Generic.List<EntityModel> entities = null, int populationLimit = 0,
        BehaviourMotifLog motifs = null, ColonyCanvas canvas = null, BiosphereSystem biosphere = null, ChunkFoodIndex foodIndex = null,
        CritterSystem critters = null, WorldEconomy economy = null, KnowledgeSystem knowledge = null)
    {
        if (_writer == null || colonies == null) return;
        biosphere?.CompletePending();
        critters?.CompletePending();

        float time   = (float)now;
        float season = SeasonClock.Value(time);
        bool  winter = SeasonClock.IsWinter(time);
        bool  night  = IsNight();

        _windowAllocated = GC.GetAllocatedBytesForCurrentThread() - _prevAllocated;
        _windowSeconds = now - _prevSampleTime;
        if (!_runWritten)
        {
            _runWritten = true;
            WriteRunSidecar(now, colonies);
        }
        var totals = Collect(now, time, colonies, ledger, speech, entities, knowledge);
        int n = totals.Colonies;
        try
        {
            FormatRows(in totals, time, season, winter, night, colonies, alive, ledger, evolution, speech, entities,
                populationLimit, biosphere, foodIndex, critters, economy);
            if (canvas != null && canvas.IsActive) canvas.Update(time, colonies, speech, _stamp);
            if (_speechTables != null && speech != null)
                for (int c = 0; c < n; c++)
                    if (colonies[c].MemberCount > 0) _speechTables.Write(time, colonies[c], speech.TablesOf(colonies[c].Index));
            _brainDistance?.Write(time, colonies, n);
            for (int c = 0; c < n; c++) speech?.TablesOf(colonies[c].Index)?.Clear();
            _writer.Flush();
            descriptors?.Sample(_stamp, now, entities);
            motifs?.Sample(_stamp, now, entities);
            PerceptionCounters.Reset();
            SchedulingCounters.Reset();
            Array.Clear(_tickBins, 0, _tickBins.Length);
            _tickSamples = 0;
            _tickMsSum = 0d;
            _prevSampleTime = now;
            _prevAllocated = GC.GetAllocatedBytesForCurrentThread();
        }
        catch (Exception e)
        {
            RavineLog.Warning($"SimulationLog: запись остановлена: {e.Message}");
            Dispose();
        }
    }

    private struct WindowTotals
    {
        internal int Colonies, Civil;
        internal float Lifespan, GuestLifespan, Fill, Rest, Storage, Residual;
    }

    private WindowTotals Collect(double now, float time, ColonyRegistry colonies, EnergyLedger ledger, SpeechBus speech,
        System.Collections.Generic.List<EntityModel> entities, KnowledgeSystem knowledge)
    {
        SampleScenarioSite(now, entities);
        SampleStage3(entities);
        SampleStress(entities);
        SampleFitnessCorrelations(entities);
        _beliefs.Sample(entities, knowledge);
        SampleHelp(entities, time);
        if (_anomalies != null)
        {
            _anomalies.ConsumeWindow(out _anomalyLoops, out _anomalyFarm);
            _anomalyConcentration = _anomalies.SampleConcentration(ServiceLocator.Services.TryGet(out WorldCodexService law) ? law : null, out _anomalyLaws);
        }

        Array.Clear(_world, 0, Stride);
        float fill = 0f, rest = 0f, storage = 0f;
        float worldLifespan = 0f, worldGuestLifespan = 0f;
        int   members = 0;
        int   civil = 0;
        Array.Clear(_worldTraining, 0, _worldTraining.Length);
        Array.Clear(_worldInteractions, 0, _worldInteractions.Length);
        Array.Clear(_worldStressAdded, 0, _worldStressAdded.Length);
        _worldStressSeconds = 0d;
        _worldStressHigh = 0d;
        _worldFoodEaten = 0d;
        _worldStolen = 0d;
        _worldMoved = 0d;
        _worldWill = 0d;
        Array.Clear(_worldHungry, 0, _worldHungry.Length);
        Array.Clear(_worldBuild, 0, _worldBuild.Length);
        Array.Clear(_worldService, 0, _worldService.Length);
        _worldRecycled = 0;
        Array.Clear(_worldPlanSeconds, 0, _worldPlanSeconds.Length);
        Array.Clear(_worldSocial, 0, _worldSocial.Length);

        int n = Math.Min(colonies.Count, ColonyRegistry.MaxColonies);
        for (int c = 0; c < n; c++)
        {
            var colony = colonies[c];
            var s      = colony.Stats;
            Fill(s, _current);
            for (int g = 0; g < ColonyState.TrainingGroups; g++)
            {
                int slot = c * ColonyState.TrainingGroups + g;
                long total = colony.TrainingSteps(g);
                long delta = total - _previousTraining[slot];
                _previousTraining[slot] = total;
                _trainingDelta[slot] = delta;
                _worldTraining[g] += delta;
            }
            for (int k = 0; k < InteractionCount; k++)
            {
                int slot = c * InteractionCount + k;
                double value = s.Interactions[k];
                double delta = value - _previousInteractions[slot];
                _previousInteractions[slot] = value;
                _interactionDelta[slot] = delta;
                _worldInteractions[k] += delta;
            }
            for (int k = 0; k < StressSourceCount; k++)
            {
                int slot = c * StressSourceCount + k;
                double value = s.StressAdded[k];
                double delta = value - _prevStressAdded[slot];
                _prevStressAdded[slot] = value;
                _stressAddedDelta[slot] = delta;
                _worldStressAdded[k] += delta;
            }
            _stressSecondsDelta[c] = s.StressSeconds - _prevStressSeconds[c];
            _prevStressSeconds[c] = s.StressSeconds;
            _stressHighDelta[c] = s.StressHighSeconds - _prevStressHigh[c];
            _prevStressHigh[c] = s.StressHighSeconds;
            for (int k = 0; k < SocialFields; k++)
            {
                int slot = c * SocialFields + k;
                double value = SocialCounter(s, k);
                double delta = value - _prevSocial[slot];
                _prevSocial[slot] = value;
                _socialDelta[slot] = delta;
                _worldSocial[k] += delta;
            }
            for (int p = 0; p < PlanCatalog.Count; p++)
            {
                int slot = (c * PlanCatalog.Count + p) * PlanSecondFields;
                NotePlanSeconds(slot, p * PlanSecondFields, 0, s.PlanPlannedSeconds[p]);
                NotePlanSeconds(slot, p * PlanSecondFields, 1, s.PlanActualSeconds[p]);
                NotePlanSeconds(slot, p * PlanSecondFields, 2, s.PlanAchievedIdleSeconds[p]);
            }
            _foodEatenDelta[c] = s.FoodEatenEnergy - _prevFoodEaten[c];
            _prevFoodEaten[c] = s.FoodEatenEnergy;
            _worldFoodEaten += _foodEatenDelta[c];
            _stolenDelta[c] = s.StorageStolen - _prevStolen[c];
            _prevStolen[c] = s.StorageStolen;
            _worldStolen += _stolenDelta[c];
            _movedDelta[c] = s.ThingsMovedDistance - _prevMoved[c];
            _prevMoved[c] = s.ThingsMovedDistance;
            _worldMoved += _movedDelta[c];
            _willDelta[c] = s.WillEnergy - _prevWill[c];
            _prevWill[c] = s.WillEnergy;
            _worldWill += _willDelta[c];
            NoteHungry(c, s);
            if (_buildingColumns) NoteBuilding(c, s);
            NoteService(c, 0, s.PostIncome);
            NoteService(c, 1, s.RestIncome);
            NoteService(c, 2, s.BuildEnergy);
            _recycledDelta[c] = colony.Brain != null ? colony.Brain.TakeNeuronsRecycled() : 0;
            _worldRecycled += _recycledDelta[c];
            _worldStressSeconds += _stressSecondsDelta[c];
            _worldStressHigh += _stressHighDelta[c];
            if (!colony.IsWild) civil += colony.MemberCount;

            int b = c * Stride;
            for (int k = 0; k < Stride; k++)
            {
                int d = _current[k] - _prev[b + k];
                _delta[b + k] = d;
                _prev[b + k]  = _current[k];
                _world[k]    += d;
            }

            float lifespan = s.LifespanSum;
            _deltaLifespan[c] = lifespan - _prevLifespan[c];
            _prevLifespan[c]  = lifespan;
            worldLifespan    += _deltaLifespan[c];
            _deltaGuestLifespan[c] = s.GuestLifespanSum - _prevGuestLifespan[c];
            _prevGuestLifespan[c]  = s.GuestLifespanSum;
            worldGuestLifespan    += _deltaGuestLifespan[c];

            int m = colony.MemberCount;
            if (m <= 0) continue;
            fill    += s.MeanFill * m;
            rest    += s.RestAtNestShare * m;
            storage += s.StorageShare * m;
            members += m;
        }

        float inv = members > 0 ? 1f / members : 0f;
        float residualSum = ledger != null ? ledger.ResidualSum : 0f;
        float residual    = residualSum - _prevResidualSum;
        _prevResidualSum  = residualSum;

        _worldSpeech.Clear();
        if (speech != null)
            for (int c = 0; c < n; c++) _worldSpeech.Add(speech.TablesOf(colonies[c].Index));

        return new WindowTotals
        {
            Colonies = n, Civil = civil, Lifespan = worldLifespan, GuestLifespan = worldGuestLifespan,
            Fill = fill * inv, Rest = rest * inv, Storage = storage * inv, Residual = residual
        };
    }

    private void FormatRows(in WindowTotals totals, float time, float season, bool winter, bool night, ColonyRegistry colonies,
        int alive, EnergyLedger ledger, EvolutionService evolution, SpeechBus speech, System.Collections.Generic.List<EntityModel> entities,
        int populationLimit, BiosphereSystem biosphere, ChunkFoodIndex foodIndex, CritterSystem critters, WorldEconomy economy)
    {
        int n = totals.Colonies, civil = totals.Civil;
        WriteCommon(time, season, winter, night, "world", -1, alive, _world, 0, totals.Lifespan, totals.Fill, totals.Rest, totals.Storage);
        WriteWorldOnly(ledger, evolution, totals.Residual);
        WriteAttackFails(_world, 0);
        WriteWorldDiagnostics(colonies, n);
        WritePlanKinds(_world, 0);
        WriteFeedFails(_world, 0);
        WriteSpeechMetrics(null, _worldSpeech, null);
        WriteSaturation(entities);
        WritePredisposition(colonies, n, evolution);
        if (_conflictColumns) WriteConflictWorld(colonies, n);
        WriteStage3(null, _world, 0, true);
        WriteTraining(null, 0, civil, populationLimit);
        WriteBirthFailures(_world, 0);
        WriteCodex(ServiceLocator.Services.TryGet(out WorldCodexService codex) ? codex : null, null);
        WriteInteractions(_worldInteractions, 0);
        WriteBaseline(null, _world, 0, _worldInteractions[(int)ColonyStats.Interaction.DeliveredEnergy], civil, colonies, n);
        WriteStressWindow(-1);
        WriteSocialWindow(-1, ledger);
        WriteLineage(null, _world, 0, totals.GuestLifespan);
        WriteBiosphere(biosphere, foodIndex);
        WriteScenarioVisitors(_worldSiteVisitors);
        WriteRecovery(null, _world, 0, _worldFoodEaten);
        WriteSense(true);
        WritePlanTermination(_worldPlanSeconds, 0, _world, 0);
        WriteExploration(null, colonies, n);
        WriteReproduction(_world, 0);
        WritePlasticity(null, colonies, n, _worldRecycled);
        WriteStressShare(_world, 0);
        WriteCritters(critters);
        WriteStolen(_worldStolen);
        WriteBudding(null, _world, 0, colonies, n);
        WriteHunger(_worldHungry, 0, _world, 0);
        WriteShare(_world[OffAdvice], _world[OffPlansStarted]);
        WriteHandling(_world, 0, _worldMoved);
        WriteWill(_world, 0, _worldWill);
        WriteObedience(in _worldObedienceCorr);
        WriteBeliefs(in _beliefs.World);
        WriteCraft(_world, 0);
        WriteSlot(_world, 0);
        WriteEconomy(economy, null, -1, ledger);
        WriteBuilding(null, -1, ledger, evolution, colonies, n);
        WriteFoodWeb(critters, foodIndex, ledger, biosphere);
        WritePerf(true);
        CommitRow();
        ledger?.ResetWindow();

        for (int c = 0; c < n; c++)
        {
            var colony = colonies[c];
            if (colony.MemberCount <= 0) continue;
            var s = colony.Stats;
            WriteCommon(time, season, winter, night, "colony", colony.ColonyId, colony.MemberCount, _delta, c * Stride,
                _deltaLifespan[c], s.MeanFill, s.RestAtNestShare, s.StorageShare);
            _row.Append(FitnessPrefixPlaceholder);
            WriteFitnessCorrelation(in _skillCorr[colony.Index]);
            _row.Append(FitnessSuffixPlaceholder);
            WriteAttackFails(_delta, c * Stride);
            WriteColonyDiagnostics(colony);
            WritePlanKinds(_delta, c * Stride);
            WriteFeedFails(_delta, c * Stride);
            WriteSpeechMetrics(colony, speech?.TablesOf(colony.Index), evolution);
            _row.Append(SaturationPlaceholder);
            WriteComma();
            WriteFloat(evolution != null ? evolution.MeanPredispositionDistance(colony) : 0f);
            if (_conflictColumns) _row.Append(ConflictPlaceholder);
            WriteStage3(colony, _delta, c * Stride, false);
            WriteTraining(colony, c, civil, populationLimit);
            WriteBirthFailures(_delta, c * Stride);
            WriteCodex(null, colony);
            WriteInteractions(_interactionDelta, c * InteractionCount);
            WriteBaseline(colony, _delta, c * Stride, _interactionDelta[c * InteractionCount + (int)ColonyStats.Interaction.DeliveredEnergy],
                colony.MemberCount, colonies, n);
            WriteStressWindow(c);
            WriteSocialWindow(c, null);
            WriteLineage(colony, _delta, c * Stride, _deltaGuestLifespan[c]);
            _row.Append(BiospherePlaceholder);
            WriteScenarioVisitors(_hasScenarioSite ? _siteVisitors[colony.Index] : 0);
            WriteRecovery(colony, _delta, c * Stride, _foodEatenDelta[c]);
            WriteSense(false);
            WritePlanTermination(_planSecondsDelta, c * PlanCatalog.Count * PlanSecondFields, _delta, c * Stride);
            WriteExploration(colony, colonies, n);
            WriteReproduction(_delta, c * Stride);
            WritePlasticity(colony, colonies, n, _recycledDelta[c]);
            WriteStressShare(_delta, c * Stride);
            _row.Append(CritterPlaceholder);
            WriteStolen(_stolenDelta[c]);
            WriteBudding(colony, _delta, c * Stride, colonies, n);
            WriteHunger(_hungryDelta, c * HungrySeconds, _delta, c * Stride);
            WriteShare(_delta[c * Stride + OffAdvice], _delta[c * Stride + OffPlansStarted]);
            WriteHandling(_delta, c * Stride, _movedDelta[c]);
            WriteWill(_delta, c * Stride, _willDelta[c]);
            WriteObedience(in _obedienceCorr[colony.Index]);
            WriteBeliefs(in _beliefs.Of(colony.Index));
            WriteCraft(_delta, c * Stride);
            WriteSlot(_delta, c * Stride);
            WriteEconomy(economy, colony, c);
            WriteBuilding(colony, c, ledger, evolution, colonies, n);
            for (int i = 0; i < _critterSpeciesColumns + FoodWebTailColumns; i++) WriteComma();
            WritePerf(false);
            CommitRow();
        }
    }

    private void SampleScenarioSite(double now, System.Collections.Generic.List<EntityModel> entities)
    {
        if (!_hasScenarioSite) return;
        _worldSiteVisitors = 0;
        Array.Clear(_siteVisitors, 0, _siteVisitors.Length);
        if (entities == null || !_scenarioSite.IsOn(now)) return;

        const float chunk = MapGenerator.chunkSize;
        for (int i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (entity == null || entity.IsDisposed || entity.IsDeathPending || entity.Colony == null || entity.IsWild) continue;
            float2 center = (math.floor(entity.Position2D / chunk) + 0.5f) * chunk;
            if (!(math.distancesq(center, _scenarioSite.Center) <= _scenarioSite.RadiusSq)) continue;
            _siteVisitors[entity.ColonyIndex]++;
            _worldSiteVisitors++;
        }
    }

    private void WriteScenarioVisitors(int count)
    {
        WriteComma();
        if (_hasScenarioSite) _row.Append(count.ToString(Inv));
    }

    private void WriteWorldOnly(EnergyLedger ledger, EvolutionService evolution, float residual)
    {
        WriteComma();
        WriteFloat(residual);
        WriteComma();
        WriteFloat(evolution != null ? evolution.FitnessP10 : 0f);
        WriteComma();
        WriteFloat(evolution != null ? evolution.FitnessP50 : 0f);
        WriteComma();
        WriteFloat(evolution != null ? evolution.FitnessP90 : 0f);
        WriteComma();
        WriteFloat(evolution != null ? evolution.FitnessMax : 0f);
        WriteComma();
        WriteInt(evolution != null ? evolution.FitnessOutliers : 0);
        WriteComma();
        WriteFloat(evolution != null ? evolution.AvgFitness : 0f);
        WriteFitnessCorrelation(in _worldSkillCorr);
        WriteComma();
        WriteFloat(evolution != null ? evolution.AvgEntropy : 0f);

        EnergyFlows window = ledger != null ? ledger.Window : default;
        for (int i = 0; i < FlowColumns.Length; i++)
        {
            WriteComma();
            WriteFloat(FlowColumns[i].Get(window));
        }

        WriteComma();
        WriteFloat(ledger != null ? ledger.StockEntities : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockNest : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockFood : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockCorpses : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockSoil : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockWarmth : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockCritters : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockCells : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockDetritus : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.Birds : 0);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockBirds : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.StockFuel : 0f);
        WriteComma();
        WriteFloat(ledger != null ? ledger.Stock : 0f);
    }

    private static bool IsNight()
    {
        DayCycle dayCycle = null;
        float phase = CreatureCore.DayPhase(ref dayCycle);
        ref readonly var r = ref SimulationRules.Frame;
        return CreatureCore.IsNightPhase(phase, in r);
    }

    private static void Fill(ColonyStats s, int[] dst)
    {
        dst[OffBorn] = s.Born;
        dst[OffDied] = s.Died;
        for (int i = 0; i < DeathCount; i++) dst[OffDeaths + i] = s.DeathsByCause[i];
        for (int a = 0; a < ActionCount; a++)
        {
            int o = OffActions + ActionFields * a;
            dst[o]     = s.ActionsStarted[a];
            dst[o + 1] = s.ActionsCompleted[a];
            dst[o + 2] = s.ActionsFailed[a];
            dst[o + 3] = s.ActionsInterrupted[a];
        }

        int started = 0, completed = 0;
        for (int p = 0; p < s.PlansStarted.Length; p++)
        {
            started   += s.PlansStarted[p];
            completed += s.PlansCompleted[p];
        }
        dst[OffPlansStarted]   = started;
        dst[OffPlansCompleted] = completed;

        for (int i = 0; i < SourceCount; i++) dst[OffSources + i] = s.CommandsBySource[i];
        dst[OffRelocations] = s.Relocations;
        for (int i = 0; i < AttackCount; i++) dst[OffAttacks + i] = s.Attacks[i];
        dst[OffHarm]   = s.ForeignHarmTicks;
        dst[OffWarmth] = s.WarmthDrawTicks;
        dst[OffAttackFails]     = s.AttackFailNoTarget;
        dst[OffAttackFails + 1] = s.AttackFailTargetLost;
        dst[OffAttackFails + 2] = s.AttackFailLowEnergy;
        dst[OffAttackFails + 3] = s.AttackFailLurkTimeout;
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            dst[OffPlanKinds + p * 2]     = s.PlansStarted[p];
            dst[OffPlanKinds + p * 2 + 1] = s.PlansCompleted[p];
        }
        for (int i = 0; i < EatFailCount; i++)  dst[OffFeedFails + i] = s.EatFails[i];
        for (int i = 0; i < TakeFailCount; i++) dst[OffFeedFails + EatFailCount + i] = s.TakeFails[i];
        for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++) dst[OffBirthFails + i] = s.BirthFailures[i];
        for (int g = 0; g < SharedHierarchicalBrain.GoalCount; g++) dst[OffGoals + g] = s.GoalsStarted[g];
        dst[OffGuests]     = s.GuestDeaths;
        dst[OffGuests + 1] = s.GuestFailed;
        dst[OffReseeds]    = s.Reseeds;
        dst[OffReproduction]     = s.BirthsSexual;
        dst[OffReproduction + 1] = s.BirthsClonal;
        dst[OffReproduction + 2] = s.RestFailBlocked;
        dst[OffStressShare]     = s.StressedCommands;
        dst[OffStressShare + 1] = s.StressedInstinctCommands;
        dst[OffStressShare + 2] = s.CalmCommands;
        dst[OffStressShare + 3] = s.CalmInstinctCommands;
        dst[OffHunger] = s.SeekFailLegs;
        dst[OffAdvice] = s.PlansAgainstAdvice;
        dst[OffHandle]     = s.ThingsPut;
        dst[OffHandle + 1] = s.ThingsRetakenSelf;
        dst[OffHandle + 2] = s.ThingsRetakenOther;
        dst[OffHandle + 3] = s.PilesEatenCritter;
        for (int g = 0; g < InstinctBits.GroupCount; g++)
        {
            dst[OffWill + g] = s.WillContests[g];
            dst[OffWill + InstinctBits.GroupCount + g] = s.WillHeld[g];
        }
        int will = OffWill + 2 * InstinctBits.GroupCount;
        dst[will]     = s.WillHeldDeaths;
        dst[will + 1] = s.WillPanicSurvived;
        dst[will + 2] = s.WillPanicDied;
        dst[OffCraft]     = s.CraftAttempts;
        dst[OffCraft + 1] = s.CraftsScrap;
        dst[OffCraft + 2] = s.CraftsFlawed;
        dst[OffCraft + 3] = s.CraftsSound;
        dst[OffSlot]     = s.SlotSpins;
        dst[OffSlot + 1] = (int)s.SlotNet;
        dst[OffBudding]     = s.SiteVotesOutsideMigrate;
        dst[OffBudding + 1] = s.Buds;
        dst[OffBudding + 2] = s.BudMembersMoved;
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            int b = OffPlanEnds + p * PlanEndFields;
            int c = p * (int)InterruptCause.Count;
            dst[b]     = s.PlansInterrupted[c + (int)InterruptCause.Stress];
            dst[b + 1] = s.PlansInterrupted[c + (int)InterruptCause.Reflex];
            dst[b + 2] = s.PlansInterrupted[c + (int)InterruptCause.Urgent];
            dst[b + 3] = s.PlansInterrupted[c + (int)InterruptCause.Membership] + s.PlansInterrupted[c + (int)InterruptCause.Other];
            dst[b + 4] = s.PlansFailed[p];
        }
        for (int k = 0; k < SourceActions.Length; k++)
        {
            int action = (int)SourceActions[k];
            for (int i = 0; i < SourceCount; i++)
                dst[OffSourceStarts + k * SourceCount + i] = s.ActionsStartedBySource[action * SourceCount + i];
        }
    }

    private void WriteColonyDiagnostics(ColonyState colony)
    {
        var s = colony.Stats;
        WriteComma();
        WriteFloat(colony.Scarcity);
        WriteComma();
        WriteFloat(colony.Nest.Hunger);
        WriteComma();
        WriteFloat(colony.IsWild ? 0f : colony.Nest.MigrationPressure);
        WriteComma();
        WriteFloat(colony.SiteVotesMax);
        WriteComma();
        WriteFloat(s.DietMean);
        WriteComma();
        WriteFloat(s.GhrelinMean);
        WriteComma();
        WriteFloat(s.HungryShare);
    }

    private void WriteWorldDiagnostics(ColonyRegistry colonies, int n)
    {
        float scarcity = 0f, hunger = 0f, pressure = 0f, quorum = 0f, diet = 0f, ghrelin = 0f, hungry = 0f;
        int civil = 0, all = 0;
        for (int c = 0; c < n; c++)
        {
            var colony = colonies[c];
            int m = colony.MemberCount;
            if (m <= 0) continue;
            var s = colony.Stats;
            diet    += s.DietMean * m;
            ghrelin += s.GhrelinMean * m;
            hungry  += s.HungryShare * m;
            all     += m;
            if (colony.IsWild) continue;
            scarcity += colony.Scarcity * m;
            hunger   += colony.Nest.Hunger * m;
            pressure  = Math.Max(pressure, colony.Nest.MigrationPressure);
            quorum    = Math.Max(quorum, colony.SiteVotesMax);
            civil    += m;
        }
        float invCivil = civil > 0 ? 1f / civil : 0f;
        float invAll   = all > 0 ? 1f / all : 0f;
        WriteComma();
        WriteFloat(scarcity * invCivil);
        WriteComma();
        WriteFloat(hunger * invCivil);
        WriteComma();
        WriteFloat(pressure);
        WriteComma();
        WriteFloat(quorum);
        WriteComma();
        WriteFloat(diet * invAll);
        WriteComma();
        WriteFloat(ghrelin * invAll);
        WriteComma();
        WriteFloat(hungry * invAll);
    }

    private void WritePlanKinds(int[] d, int o)
    {
        for (int i = 0; i < PlanCatalog.Count * 2; i++) WriteNext(d[o + OffPlanKinds + i]);
    }

    private void WriteFeedFails(int[] d, int o)
    {
        for (int i = 0; i < EatFailCount + TakeFailCount; i++) WriteNext(d[o + OffFeedFails + i]);
    }

    private void WritePredisposition(ColonyRegistry colonies, int n, EvolutionService evolution)
    {
        double sum = 0d;
        int members = 0;
        if (evolution != null)
        {
            for (int c = 0; c < n; c++)
            {
                int m = colonies[c].MemberCount;
                if (m < 2) continue;
                sum += evolution.MeanPredispositionDistance(colonies[c]) * m;
                members += m;
            }
        }
        WriteComma();
        if (members > 0) WriteFloat((float)(sum / members));
    }

    private void WriteSaturation(System.Collections.Generic.List<EntityModel> entities)
    {
        Array.Clear(_saturated, 0, _saturated.Length);
        Array.Clear(_activations, 0, _activations.Length);
        if (entities != null)
        {
            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e == null || e.IsDisposed || e.Colony == null || e.Brain == null) continue;
                var ctx = e.Brain.Context;
                if (ctx == null) continue;
                int arm = (int)e.Colony.Arm;
                ctx.CoordMLP.CountSaturated(SaturationThreshold, ref _saturated[arm], ref _activations[arm]);
                for (int g = 0; g < ctx.ExecMLPs.Length; g++)
                    ctx.ExecMLPs[g].CountSaturated(SaturationThreshold, ref _saturated[arm], ref _activations[arm]);
            }
        }
        for (int a = 0; a < _saturated.Length; a++)
        {
            WriteComma();
            if (_activations[a] > 0) WriteFloat((float)_saturated[a] / _activations[a]);
        }
    }

    private void WriteSpeechMetrics(ColonyState colony, ColonySpeechTables tables, EvolutionService evolution)
    {
        WriteComma();
        if (colony != null) _row.Append(ColonyArms.Name(colony.Arm));
        WriteComma();
        if (colony != null) _row.Append(CrossoverModes.Name(colony.Crossover));
        WriteComma();
        if (colony != null && evolution != null) WriteFloat(evolution.MeanGene(colony, GeneticParameters.IdxRecombinationRate));
        WriteComma();
        WriteFloat(tables != null ? tables.MutualInformationBits() : 0f);
        WriteComma();
        WriteFloat(tables != null ? tables.ListenerShift() : 0f);
    }

    private void WriteAttackFails(int[] d, int o)
    {
        for (int i = 0; i < AttackFailCount; i++) WriteNext(d[o + OffAttackFails + i]);
        int sourceColumns = SourceActions.Length * SourceCount;
        for (int i = 0; i < sourceColumns; i++) WriteNext(d[o + OffSourceStarts + i]);
    }

    private void WriteCommon(float time, float season, bool winter, bool night, string scope, int colonyId, int alive,
        int[] d, int o, float lifespanSum, float fill, float rest, float storage)
    {
        WriteFloat(time);
        WriteComma();
        WriteFloat(season);
        WriteComma();
        _row.Append(winter ? '1' : '0');
        WriteComma();
        _row.Append(scope);
        WriteComma();
        WriteInt(colonyId);
        WriteComma();
        WriteInt(alive);

        int died = d[o + OffDied];
        WriteNext(d[o + OffBorn]);
        WriteNext(died);
        for (int i = 0; i < DeathCount; i++) WriteNext(d[o + OffDeaths + i]);
        WriteComma();
        WriteFloat(died > 0 ? lifespanSum / died : 0f);

        for (int k = OffActions; k < OffActions + ActionFields * ActionCount; k++) WriteNext(d[o + k]);
        WriteNext(d[o + OffPlansStarted]);
        WriteNext(d[o + OffPlansCompleted]);

        int commands = 0;
        for (int i = 0; i < SourceCount; i++) commands += d[o + OffSources + i];
        float invCommands = commands > 0 ? 1f / commands : 0f;
        for (int i = 0; i < SourceCount; i++)
        {
            WriteComma();
            WriteFloat(d[o + OffSources + i] * invCommands);
        }

        WriteNext(d[o + OffRelocations]);
        for (int i = 0; i < AttackCount; i++) WriteNext(d[o + OffAttacks + i]);
        WriteNext(d[o + OffHarm]);
        WriteNext(d[o + OffWarmth]);
        WriteComma();
        WriteFloat(fill);
        WriteComma();
        WriteFloat(rest);
        WriteComma();
        WriteFloat(storage);
        WriteComma();
        _row.Append(night ? '1' : '0');
    }

    private void WriteComma() => _row.Append(',');

    private void WriteNext(int value)
    {
        WriteComma();
        WriteInt(value);
    }

    private void WriteInt(int value)
    {
        if (value.TryFormat(_buffer, out int length, default, Inv)) _row.Append(_buffer, 0, length);
        else _row.Append(value.ToString(Inv));
    }

    private void WriteFloat(float value)
    {
        if (value.TryFormat(_buffer, out int length, "G6", Inv)) _row.Append(_buffer, 0, length);
        else _row.Append(value.ToString("G6", Inv));
    }

    public static string BuildHeader(bool conflict, bool perf, bool visibility = false)
    {
        var sb = new StringBuilder(8192);
        sb.Append("time_s,season,winter,scope,colony_id,alive,born,died");
        sb.Append(",deaths_killed,deaths_starved,deaths_virus,deaths_toxic,deaths_age,deaths_burn,deaths_wind,deaths_lightning,mean_lifespan_s");

        string[] actions = Enum.GetNames(typeof(EntityAction));
        for (int a = 0; a < ActionCount; a++)
        {
            string name = SnakeCase(actions[a]);
            sb.Append(',').Append(name).Append("_started");
            sb.Append(',').Append(name).Append("_completed");
            sb.Append(',').Append(name).Append("_failed");
            sb.Append(',').Append(name).Append("_interrupted");
        }

        sb.Append(",plans_started,plans_completed,brain_share,instinct_share,plan_share,relocations");
        sb.Append(",attacks_own,attacks_foreign,attacks_player,foreign_harm_ticks,warmth_draw_ticks");
        sb.Append(",mean_fill,rest_at_nest_share,storage_share,night");
        sb.Append(",ledger_residual,fitness_p10,fitness_p50,fitness_p90,fitness_max,fitness_outliers,avg_fitness,skill_fitness_corr,avg_entropy");
        for (int i = 0; i < FlowColumns.Length; i++) sb.Append(',').Append(FlowColumns[i].Name);
        for (int i = 0; i < StockColumns.Length; i++) sb.Append(',').Append(StockColumns[i]);
        sb.Append(",attack_fail_no_target,attack_fail_target_lost,attack_fail_low_energy,attack_fail_lurk_timeout");
        string[] sources = Enum.GetNames(typeof(CommandSource));
        for (int k = 0; k < SourceActions.Length; k++)
        {
            string name = SnakeCase(SourceActions[k].ToString());
            for (int i = 0; i < SourceCount; i++)
                sb.Append(',').Append(name).Append("_started_").Append(SnakeCase(sources[i]));
        }
        sb.Append(",scarcity,nest_hunger,migration_pressure,quorum_weight,diet_mean,ghrelin_mean,hungry_share");
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            string name = SnakeCase(PlanCatalog.Names[p]);
            sb.Append(",plan_").Append(name).Append("_started,plan_").Append(name).Append("_completed");
        }
        sb.Append(",eat_fail_no_food,eat_fail_claim,eat_fail_empty,eat_fail_large_no_partner");
        sb.Append(",take_fail_no_food,take_fail_kind,take_fail_claim");
        sb.Append(",arm,crossover,recombination_rate,speech_mi_bits,listener_shift");
        for (int a = 0; a < (int)ColonyArm.Count; a++) sb.Append(",h_saturated_").Append(ColonyArms.Name((ColonyArm)a));
        sb.Append(",predisposition_dist");
        if (conflict)
        {
            for (int a = 0; a < GradientConflict.Groups; a++)
                for (int b = a + 1; b < GradientConflict.Groups; b++)
                    sb.Append(",grad_cos_").Append(CasteName(a)).Append('_').Append(CasteName(b));
            for (int a = 0; a < GradientConflict.Groups; a++) sb.Append(",grad_norm_").Append(CasteName(a));
        }
        sb.Append(",colony_lr,colony_grad_norm,colony_entropy_reg,perturbation_active,is_wild,strike_success,escape_rate,gene_speed_mean,gene_detect_mean");
        sb.Append(",virus_strains,virus_lineages,virus_strains_new,virus_strains_lost,virus_dominant_strain,virus_dominant_prevalence");
        sb.Append(",virus_immune_dominant_share,virus_mean_integrity,virus_infections,virus_recoveries,virus_infections_blocked");
        sb.Append(",civil_alive,civil_limit,brain_origin,wide_social,train_coord");
        for (int g = 0; g < SharedHierarchicalBrain.GoalCount; g++)
            sb.Append(",train_").Append(SnakeCase(((SharedHierarchicalBrain.Goal)g).ToString()));
        for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++)
            sb.Append(",birth_fail_").Append(SnakeCase(((ColonyStats.BirthFailure)i).ToString()));
        sb.Append(",codex_nest_stock,codex_nest_threshold,codex_law_count,codex_price_windows,codex_proposals,codex_accepted");
        for (int k = 1; k < (int)CodexError.Count; k++)
            sb.Append(",codex_refused_").Append(SnakeCase(((CodexError)k).ToString()));
        for (int k = 0; k < (int)VarianceAxis.Count; k++)
            sb.Append(",codex_multiplier_").Append(SnakeCase(((VarianceAxis)k).ToString()));
        for (int k = 0; k < InteractionCount; k++)
            sb.Append(",interaction_").Append(SnakeCase(((ColonyStats.Interaction)k).ToString()));
        sb.Append(",tick_ms_mean,tick_ms_p95,gc_alloc_bytes,stress_mean,stress_p90,stress_high_share");
        sb.Append(",social_action_share,delivery_energy_per_agent_min,starvation_death_share,population_capped");
        sb.Append(",anomaly_transfer_loops,anomaly_relief_farm,anomaly_vote_concentration");
        sb.Append(",stress_src_hunger,stress_src_cold,stress_src_lonely,stress_src_task,stress_src_threat,stress_high_time_share");
        sb.Append(",relief_comfort,relief_feed,relief_rest,relief_nest,comfort_started,comfort_completed,give_reciprocal_share,help_balance_asym,flow_social");
        sb.Append(",brain_donor");
        for (int c = 0; c < (int)Caste.Count; c++) sb.Append(",caste_").Append(CasteName(c)).Append("_share");
        for (int g = 0; g < SharedHierarchicalBrain.GoalCount; g++)
            sb.Append(",goal_").Append(SnakeCase(((SharedHierarchicalBrain.Goal)g).ToString())).Append("_started");
        sb.Append(",guests_alive,guest_deaths,guest_mean_lifespan_s,guest_interactions_failed");
        sb.Append(",cell_count,cell_chunks,cell_divisions,cell_deaths,cell_energy_mean,fruit_eaten");
        var elements = SimulationRules.Diagnostics.BiosphereElements;
        for (int e = 0; e < ChemistryTable.MaxElements; e++)
            sb.Append(",chem_mass_").Append(e < elements.Length && !string.IsNullOrEmpty(elements[e]) ? elements[e].ToLowerInvariant() : "e" + e);
        sb.Append(",cell_species_alive,cell_species_dominant_share,cell_emigrated,cell_emigrant_refused,cell_spores,cell_chunks_contested,scenario_site_visitors");
        sb.Append(",coverage,reseeds,food_eaten_energy");
        sb.Append(",sense_food_calls,sense_grid_calls,sense_terrain_calls,sense_object_calls,sense_vectorize_calls");
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            string name = "plan_" + SnakeCase(PlanCatalog.Names[p]);
            sb.Append(',').Append(name).Append("_planned_s,").Append(name).Append("_actual_s,").Append(name).Append("_achieved_idle_s");
            sb.Append(',').Append(name).Append("_int_stress,").Append(name).Append("_int_reflex,").Append(name).Append("_int_urgent,");
            sb.Append(name).Append("_int_other,").Append(name).Append("_failed");
        }
        sb.Append(",exploration_scale");
        sb.Append(",birth_sexual,birth_clonal,rest_fail_blocked");
        sb.Append(",dormant_share,neurons_recycled");
        sb.Append(",instinct_share_stressed,instinct_share_calm");
        sb.Append(",critters,critter_born,critter_died_hunger,critter_died_age,critter_killed_by_critter,critter_killed_by_creature");
        sb.Append(",critter_mean_energy,critter_diet_plant,critter_diet_cell,critter_diet_meat,critter_species_alive");
        sb.Append(",critter_died_toxic,critter_infected,critter_viral_transmissions,critter_attacks,critter_speed_meat,critter_speed_plant,critter_leg_share,storage_stolen");
        sb.Append(",nest_score,site_votes_outside_migrate,buds,bud_members_moved,colonies_civil");
        sb.Append(",hungry_s,hungry_idle_s");
        for (int p = 0; p < PlanCatalog.Count; p++) sb.Append(",hungry_plan_").Append(PlanCatalog.Names[p].ToLowerInvariant()).Append("_s");
        sb.Append(",hungry_no_food_known_s,seek_fail_legs,plan_against_advice_share");
        sb.Append(",things_put,things_moved_mean,things_retaken_self,things_retaken_other,piles_eaten_critter");
        sb.Append(",will_contests_flight,will_contests_home,will_contests_food,will_contests_kin");
        sb.Append(",will_held_flight,will_held_home,will_held_food,will_held_kin,will_energy,will_held_deaths,will_survived_share");
        sb.Append(",obedience_mean,obedience_sd,obedience_fitness_corr");
        sb.Append(",belief_share,belief_distinct,belief_taught_share,belief_depth_mean,belief_wrong_share");
        sb.Append(",craft_attempts,craft_scrap,craft_flawed,craft_sound");
        sb.Append(",slot_spins,slot_net");
        AppendEconomyHeader(sb);
        if (SimulationRules.Diagnostics.BuildingsEnabled) sb.Append(BuildingHeader);
        var species = SimulationRules.Diagnostics.CritterSpecies;
        for (int s = 0; s < CritterSpeciesColumnCount(); s++)
            sb.Append(",critter_count_").Append(string.IsNullOrEmpty(species[s].name) ? "species_" + s : SnakeCase(species[s].name));
        sb.Append(FoodWebTail);
        if (perf)
        {
            for (int i = 0; i < PerfRecorders.Columns.Length; i++) sb.Append(',').Append(PerfRecorders.Columns[i]);
            for (int i = 0; i < SchedulingCounters.Columns.Length; i++) sb.Append(',').Append(SchedulingCounters.Columns[i]);
        }
        if (visibility)
            sb.Append(",vis_terrain_cand,vis_terrain_vis,vis_terrain_shonly,vis_cluster_cand,vis_cluster_vis,vis_cluster_frustum_rej,vis_cluster_occ,vis_cluster_proj_rej,vis_far_source,vis_far_visual_out,vis_far_cand,vis_far_sh,vis_far_shonly,vis_far_dc,vis_far_gpu,vis_grass_vis,vis_grass_cand,vis_grass_dc,vis_agent_vis,vis_agent_cand,vis_agent_lbl,vis_agent_anim,vis_bio_sub,vis_critter_vis,vis_cpu_far_grass_agent_ms,vis_frame,vis_revision,vis_leaves_live,vis_leaves_sub,vis_current_revision");
        return sb.ToString();
    }

    private void WriteInteractions(double[] values, int offset)
    {
        for (int k = 0; k < InteractionCount; k++)
        {
            WriteComma();
            _row.Append(values[offset + k].ToString("G9", Inv));
        }
    }

    private void WriteCodex(WorldCodexService codex, ColonyState colony)
    {
        WriteComma();
        if (colony != null && !colony.IsWild) WriteFloat(colony.Nest.Storage);
        WriteComma();
        if (colony != null && !colony.IsWild) WriteFloat(SimulationRules.Diagnostics.CodexMinColonyStore);

        if (codex == null)
        {
            for (int k = 0; k < 4 + (int)CodexError.Count - 1 + (int)VarianceAxis.Count; k++) WriteComma();
            return;
        }

        WriteNext(codex.LawCount);
        WriteNext(codex.PriceSamples);
        WriteNext(codex.ProposalsAttempted - _previousProposals);
        WriteNext(codex.ProposalsAccepted - _previousAccepted);
        _previousProposals = codex.ProposalsAttempted;
        _previousAccepted = codex.ProposalsAccepted;
        for (int k = 1; k < (int)CodexError.Count; k++)
        {
            int refused = codex.ProposalRefusals((CodexError)k);
            WriteNext(refused - _previousProposalRefusals[k]);
            _previousProposalRefusals[k] = refused;
        }

        for (int k = 0; k < (int)VarianceAxis.Count; k++)
        {
            WriteComma();
            WriteFloat(codex.EffectiveMultiplier(k));
        }
    }

    private void WriteBirthFailures(int[] delta, int offset)
    {
        for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++) WriteNext(delta[offset + OffBirthFails + i]);
    }

    private void WriteTraining(ColonyState colony, int index, int civil, int limit)
    {
        WriteNext(civil);
        WriteNext(limit);
        WriteComma();
        if (colony != null) _row.Append(colony.BrainOrigin);
        WriteComma();
        if (colony != null) _row.Append(colony.Brain != null && colony.Brain.WideSocialExecutor ? 1 : 0);
        for (int g = 0; g < ColonyState.TrainingGroups; g++)
        {
            WriteComma();
            long steps = colony == null ? _worldTraining[g] : _trainingDelta[index * ColonyState.TrainingGroups + g];
            _row.Append(steps.ToString(Inv));
        }
    }

    private void SampleStress(System.Collections.Generic.List<EntityModel> entities)
    {
        Array.Clear(_stressBins, 0, _stressBins.Length);
        Array.Clear(_stressSum, 0, _stressSum.Length);
        Array.Clear(_stressCount, 0, _stressCount.Length);
        Array.Clear(_stressHigh, 0, _stressHigh.Length);
        if (entities == null) return;

        float threshold = SimulationRules.Diagnostics.StressHighThreshold;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e == null || e.IsDisposed || e.Colony == null) continue;
            int c = e.Colony.Index;
            if ((uint)c >= (uint)_stressCount.Length) continue;
            float stress = Mathf.Clamp01(e.Stress);
            int bin = Math.Min((int)(stress * StressBins), StressBins - 1);
            _stressBins[c * StressBins + bin]++;
            _stressSum[c] += stress;
            _stressCount[c]++;
            if (stress >= threshold) _stressHigh[c]++;
        }
    }

    private void SampleFitnessCorrelations(System.Collections.Generic.List<EntityModel> entities)
    {
        Array.Clear(_skillCorr, 0, _skillCorr.Length);
        _worldSkillCorr.Reset();
        Array.Clear(_obedienceCorr, 0, _obedienceCorr.Length);
        _worldObedienceCorr.Reset();
        if (entities == null) return;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e == null || e.IsDisposed || e.Colony == null) continue;
            int c = e.Colony.Index;
            if ((uint)c >= (uint)_skillCorr.Length) continue;
            float skill = e.SkillIndex;
            float fitness = e.GetFitness();
            _skillCorr[c].Add(skill, fitness);
            _worldSkillCorr.Add(skill, fitness);
            float obedience = e.Brain.Context.CoordMLP.Params.Obedience;
            _obedienceCorr[c].Add(obedience, fitness);
            _worldObedienceCorr.Add(obedience, fitness);
        }
    }

    private void WriteFitnessCorrelation(in CorrelationAccumulator corr)
    {
        WriteComma();
        if (corr.TryGet(SkillCorrMinMembers, out float r)) WriteFloat(r);
    }

    private void WriteStress(ColonyState colony, ColonyRegistry colonies, int n)
    {
        int count = 0, high = 0;
        double sum = 0d;
        int[] bins;
        int binOffset;
        if (colony != null)
        {
            int c = colony.Index;
            count = _stressCount[c];
            high = _stressHigh[c];
            sum = _stressSum[c];
            bins = _stressBins;
            binOffset = c * StressBins;
        }
        else
        {
            Array.Clear(_worldStressBins, 0, StressBins);
            for (int c = 0; c < n; c++)
            {
                if (colonies[c].IsWild) continue;
                count += _stressCount[c];
                high += _stressHigh[c];
                sum += _stressSum[c];
                for (int b = 0; b < StressBins; b++) _worldStressBins[b] += _stressBins[c * StressBins + b];
            }
            bins = _worldStressBins;
            binOffset = 0;
        }

        WriteComma();
        if (count > 0) WriteFloat((float)(sum / count));
        WriteComma();
        if (count > 0)
        {
            int target = (int)Math.Ceiling(count * 0.9d);
            int cumulative = 0;
            int bin = 0;
            for (; bin < StressBins; bin++)
            {
                cumulative += bins[binOffset + bin];
                if (cumulative >= target) break;
            }
            WriteFloat((Math.Min(bin, StressBins - 1) + 1) / (float)StressBins);
        }
        WriteComma();
        if (count > 0) WriteFloat(high / (float)count);
    }

    private void WriteBaseline(ColonyState colony, int[] d, int o, double deliveredEnergy, int agents, ColonyRegistry colonies, int n)
    {
        bool world = colony == null;
        if (world)
        {
            WriteComma();
            if (_tickSamples > 0) WriteFloat((float)(_tickMsSum / _tickSamples));
            WriteComma();
            if (_tickSamples > 0)
            {
                long target = (long)Math.Ceiling(_tickSamples * 0.95d);
                long cumulative = 0;
                int bin = 0;
                for (; bin < TickBins; bin++)
                {
                    cumulative += _tickBins[bin];
                    if (cumulative >= target) break;
                }
                WriteFloat((bin + 1) / (float)TickBinsPerMs);
            }
            WriteComma();
            _row.Append(_windowAllocated.ToString(Inv));
        }
        else _row.Append(",,,");

        WriteStress(colony, colonies, n);

        int started = 0;
        for (int a = 0; a < ActionCount; a++) started += d[o + OffActions + ActionFields * a];
        WriteComma();
        if (started > 0) WriteFloat(d[o + OffActions + ActionFields * (int)EntityAction.Give] / (float)started);

        WriteComma();
        if (agents > 0 && _windowSeconds > 0d) WriteFloat((float)(deliveredEnergy / agents / (_windowSeconds / 60d)));

        int died = d[o + OffDied];
        WriteComma();
        if (died > 0) WriteFloat(d[o + OffDeaths + (int)DeathCause.Starved] / (float)died);

        WriteComma();
        _row.Append(d[o + OffBirthFails + (int)ColonyStats.BirthFailure.Capacity] > 0 ? '1' : '0');

        if (world)
        {
            WriteNext(_anomalyLoops);
            WriteNext(_anomalyFarm);
            WriteComma();
            if (_anomalyLaws > 0) WriteFloat(_anomalyConcentration);
        }
        else _row.Append(",,,");
    }

    private void WriteStressWindow(int colony)
    {
        for (int k = 0; k < StressColumnOrder.Length; k++)
        {
            int source = (int)StressColumnOrder[k];
            WriteComma();
            WriteFloat((float)(colony < 0 ? _worldStressAdded[source] : _stressAddedDelta[colony * StressSourceCount + source]));
        }
        double seconds = colony < 0 ? _worldStressSeconds : _stressSecondsDelta[colony];
        double high = colony < 0 ? _worldStressHigh : _stressHighDelta[colony];
        WriteComma();
        if (seconds > 0d) WriteFloat((float)(high / seconds));
    }

    private static double SocialCounter(ColonyStats s, int field) => field switch
    {
        0 => s.ReliefSum[(int)ColonyStats.ReliefKind.Comfort],
        1 => s.ReliefSum[(int)ColonyStats.ReliefKind.Feed],
        2 => s.ReliefSum[(int)ColonyStats.ReliefKind.Rest],
        3 => s.ReliefSum[(int)ColonyStats.ReliefKind.Nest],
        4 => s.ComfortStarted,
        5 => s.ComfortCompleted,
        6 => s.GiveTransfers,
        _ => s.GiveReciprocal,
    };

    private void SampleHelp(System.Collections.Generic.List<EntityModel> entities, float now)
    {
        Array.Clear(_helpAbs, 0, _helpAbs.Length);
        Array.Clear(_helpEntries, 0, _helpEntries.Length);
        if (entities == null || !ServiceLocator.Services.TryGet(out HelpLog log)) return;

        float tau = SimulationRules.Diagnostics.HelpBalanceTau;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e == null || e.IsDisposed || e.Colony == null || e.ManagerIndex < 0) continue;
            int c = e.Colony.Index;
            if ((uint)c >= (uint)_helpEntries.Length) continue;
            _helpAbs[c] += log.SumAbsBalance(e.ManagerIndex, now, tau, out int n);
            _helpEntries[c] += n;
        }
    }

    private void WriteSocialWindow(int colony, EnergyLedger ledger)
    {
        for (int k = 0; k < 6; k++)
        {
            WriteComma();
            WriteFloat((float)(colony < 0 ? _worldSocial[k] : _socialDelta[colony * SocialFields + k]));
        }

        double transfers = colony < 0 ? _worldSocial[6] : _socialDelta[colony * SocialFields + 6];
        double reciprocal = colony < 0 ? _worldSocial[7] : _socialDelta[colony * SocialFields + 7];
        WriteComma();
        if (transfers > 0d) WriteFloat((float)(reciprocal / transfers));

        double abs = 0d;
        int entries = 0;
        if (colony < 0)
        {
            for (int c = 0; c < _helpAbs.Length; c++)
            {
                abs += _helpAbs[c];
                entries += _helpEntries[c];
            }
        }
        else
        {
            abs = _helpAbs[colony];
            entries = _helpEntries[colony];
        }
        WriteComma();
        if (entries > 0) WriteFloat((float)(abs / entries));

        WriteComma();
        if (colony < 0) WriteFloat(ledger != null ? ledger.Window.Social : 0f);
    }

    private void WriteRunSidecar(double now, ColonyRegistry colonies)
    {
        try
        {
            float time = (float)now;
            int civil = 0, loaded = 0, fallback = 0;
            for (int c = 0; c < colonies.Count; c++)
            {
                if (colonies[c].IsWild) continue;
                civil++;
                if (colonies[c].BrainOrigin != "fresh") loaded++;
                if (colonies[c].BrainOrigin == "fallback") fallback++;
            }

            var sb = new StringBuilder(1024);
            sb.Append("{\n");
            sb.Append("  \"stamp\": ").Append(JsonText(_stamp)).Append(",\n");
            sb.Append("  \"scenario\": ").Append(JsonText(_scenarioName)).Append(",\n");
            sb.Append("  \"rules\": ").Append(JsonText(SimulationRules.Diagnostics.Name)).Append(",\n");
            if (_hasScenarioSite)
            {
                sb.Append("  \"scenario_site\": {\"x\": ").Append(_scenarioSite.Center.x.ToString("G9", Inv));
                sb.Append(", \"z\": ").Append(_scenarioSite.Center.y.ToString("G9", Inv));
                sb.Append(", \"radius\": ").Append(math.sqrt(_scenarioSite.RadiusSq).ToString("G9", Inv));
                sb.Append(", \"multiplier\": ").Append(_scenarioSite.Multiplier.ToString("G9", Inv));
                sb.Append(", \"start_s\": ").Append(_scenarioSite.Start.ToString("G9", Inv)).Append("},\n");
            }
            sb.Append("  \"flags\": ").Append(JsonText(_flagSet)).Append(",\n");
            sb.Append("  \"time_s\": ").Append(now.ToString("G9", Inv)).Append(",\n");
            sb.Append("  \"season_value\": ").Append(SeasonClock.Value(time).ToString("G6", Inv)).Append(",\n");
            sb.Append("  \"season_phase\": ").Append(SeasonClock.Phase(time).ToString("G6", Inv)).Append(",\n");
            sb.Append("  \"winter\": ").Append(SeasonClock.IsWinter(time) ? "true" : "false").Append(",\n");
            sb.Append("  \"brain_origin\": ").Append(JsonText(civil == 0 ? "none" : loaded == 0 ? "fresh" : loaded == civil ? "loaded" : "mixed")).Append(",\n");
            sb.Append("  \"brain_fallback_colonies\": ").Append(fallback.ToString(Inv)).Append(",\n");
            sb.Append("  \"colonies\": [");

            int ordinal = 0;
            bool first = true;
            for (int c = 0; c < colonies.Count; c++)
            {
                var colony = colonies[c];
                if (!first) sb.Append(',');
                first = false;
                sb.Append("\n    {\"colony_id\": ").Append(colony.ColonyId.ToString(Inv));
                sb.Append(", \"wild\": ").Append(colony.IsWild ? "true" : "false");
                sb.Append(", \"nest_x\": ").Append(colony.Nest.Position.x.ToString("G6", Inv));
                sb.Append(", \"nest_z\": ").Append(colony.Nest.Position.y.ToString("G6", Inv));
                sb.Append(", \"arm\": ").Append(JsonText(ColonyArms.Name(colony.Arm)));
                sb.Append(", \"brain_origin\": ").Append(JsonText(colony.BrainOrigin));
                sb.Append(", \"brain_donor\": ").Append(colony.BrainDonorId.ToString(Inv));
                if (!colony.IsWild)
                {
                    if (_scenario != null && ordinal < _scenario.ColonyCount)
                    {
                        var sc = _scenario.ColonyAt(ordinal);
                        sb.Append(", \"food_multiplier\": ").Append(sc.foodMultiplier.ToString("G6", Inv));
                        sb.Append(", \"food_radius\": ").Append(sc.foodRadius.ToString("G6", Inv));
                        sb.Append(", \"food_start_s\": ").Append(sc.foodStartSeconds.ToString("G6", Inv));
                        sb.Append(", \"food_active_s\": ").Append(sc.foodActiveSeconds.ToString("G6", Inv));
                        sb.Append(", \"food_inactive_s\": ").Append(sc.foodInactiveSeconds.ToString("G6", Inv));
                    }
                    ordinal++;
                }
                sb.Append('}');
            }
            sb.Append("\n  ]\n}\n");

            string path = Path.Combine(NeuralModelStorage.DebugDirectory, $"run_{_stamp}.json");
            AtomicFile.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(sb.ToString()));
        }
        catch (Exception e)
        {
            RavineLog.Warning($"SimulationLog: не удалось записать run-файл: {e.Message}");
        }
    }

    private static string JsonText(string value)
    {
        var sb = new StringBuilder((value?.Length ?? 0) + 2);
        sb.Append('"');
        if (value != null)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch < ' ') sb.Append(' ');
                else sb.Append(ch);
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string CasteName(int caste) => SnakeCase(((Caste)caste).ToString());

    private void SampleStage3(System.Collections.Generic.List<EntityModel> entities)
    {
        Array.Clear(_geneSpeed, 0, _geneSpeed.Length);
        Array.Clear(_geneDetect, 0, _geneDetect.Length);
        Array.Clear(_geneCount, 0, _geneCount.Length);
        if (entities != null)
        {
            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e == null || e.IsDisposed || e.Colony == null || e.Brain == null) continue;
                int c = e.Colony.Index;
                if ((uint)c >= (uint)_geneCount.Length) continue;
                var genes = e.Brain.Context.CoordMLP.Params;
                _geneSpeed[c]  += genes.MoveSpeedMul;
                _geneDetect[c] += genes.DetectionRadiusMul;
                _geneCount[c]++;
            }
            _census.Sample(entities);
        }

        _infections = TheRavine.EntityControl.Virology.VirologyEvents.Infections - _prevInfections;
        _recoveries = TheRavine.EntityControl.Virology.VirologyEvents.Recoveries - _prevRecoveries;
        _blocked    = TheRavine.EntityControl.Virology.VirologyEvents.Blocked - _prevBlocked;
        _prevInfections = TheRavine.EntityControl.Virology.VirologyEvents.Infections;
        _prevRecoveries = TheRavine.EntityControl.Virology.VirologyEvents.Recoveries;
        _prevBlocked    = TheRavine.EntityControl.Virology.VirologyEvents.Blocked;

        _perturbation = ServiceLocator.Services.TryGet(out WorldCodexService codex) ? codex.PerturbationActive : 0;
    }

    private void WriteStage3(ColonyState colony, int[] d, int o, bool world)
    {
        if (colony != null)
        {
            var genome = colony.Genome;
            WriteComma(); WriteFloat(genome.BaseLearningRate);
            WriteComma(); WriteFloat(genome.MaxGradientNorm);
            WriteComma(); WriteFloat(genome.EntropyRegularization);
        }
        else _row.Append(",,,");

        WriteNext(_perturbation);
        WriteComma();
        if (colony != null) _row.Append(colony.IsWild ? '1' : '0');

        int attempts = d[o + OffActions + ActionFields * (int)EntityAction.Attack];
        float inv = attempts > 0 ? 1f / attempts : 0f;
        int strikes = d[o + OffAttacks + (int)ColonyStats.AttackTarget.Foreign] + d[o + OffAttacks + (int)ColonyStats.AttackTarget.Player];
        int escaped = d[o + OffAttackFails + 1] + d[o + OffAttackFails + 3];
        WriteComma();
        if (attempts > 0) WriteFloat(strikes * inv);
        WriteComma();
        if (attempts > 0) WriteFloat(escaped * inv);

        int count = colony != null ? _geneCount[colony.Index] : 0;
        WriteComma();
        if (count > 0) WriteFloat(_geneSpeed[colony.Index] / count);
        WriteComma();
        if (count > 0) WriteFloat(_geneDetect[colony.Index] / count);

        if (!world)
        {
            _row.Append(VirusPlaceholder);
            return;
        }

        WriteNext(_census.Strains);
        WriteNext(_census.Lineages);
        WriteNext(_census.StrainsNew);
        WriteNext(_census.StrainsLost);
        WriteComma();
        _row.Append(_census.Dominant.ToString(Inv));
        WriteComma(); WriteFloat(_census.DominantPrevalence);
        WriteComma(); WriteFloat(_census.ImmuneDominantShare);
        WriteComma(); WriteFloat(_census.MeanIntegrity);
        WriteComma(); _row.Append(_infections.ToString(Inv));
        WriteComma(); _row.Append(_recoveries.ToString(Inv));
        WriteComma(); _row.Append(_blocked.ToString(Inv));
    }

    private void WriteLineage(ColonyState colony, int[] d, int o, float guestLifespan)
    {
        WriteComma();
        if (colony != null && colony.BrainDonorId != 0) WriteInt(colony.BrainDonorId);

        int adults = colony != null ? colony.AdultCount : 0;
        for (int c = 0; c < (int)Caste.Count; c++)
        {
            WriteComma();
            if (adults > 0) WriteFloat((float)colony.CasteCounts[c] / adults);
        }
        for (int g = 0; g < SharedHierarchicalBrain.GoalCount; g++) WriteNext(d[o + OffGoals + g]);

        int guestDeaths = d[o + OffGuests];
        WriteComma();
        if (colony != null) WriteInt(colony.GuestCount);
        WriteNext(guestDeaths);
        WriteComma();
        WriteFloat(guestDeaths > 0 ? guestLifespan / guestDeaths : 0f);
        WriteNext(d[o + OffGuests + 1]);
    }

    private void WriteBiosphere(BiosphereSystem biosphere, ChunkFoodIndex foodIndex)
    {
        if (biosphere == null || !SimulationRules.Frame.BiosphereEnabled)
        {
            _row.Append(BiospherePlaceholder);
            return;
        }

        int fruitEaten = foodIndex != null ? foodIndex.FruitEaten : 0;
        int cells = biosphere.CellCount;
        WriteNext(cells);
        WriteNext(biosphere.ChunkCount);
        WriteNext(biosphere.Divisions);
        WriteNext(biosphere.Deaths);
        WriteComma();
        if (cells > 0) WriteFloat((biosphere.EnergyStock - biosphere.DetritusStock) / cells);
        WriteNext(fruitEaten - _prevFruitEaten);
        float4 mass = biosphere.SampleElementMass();
        for (int e = 0; e < ChemistryTable.MaxElements; e++)
        {
            WriteComma();
            WriteFloat(mass[e]);
        }
        WriteNext(biosphere.SpeciesAlive);
        WriteComma();
        if (cells > 0) WriteFloat(biosphere.DominantShare);
        WriteNext(biosphere.Emigrated);
        WriteNext(biosphere.EmigrantRefused);
        WriteNext(biosphere.Spores);
        WriteNext(biosphere.ChunksContested);

        _prevFruitEaten = fruitEaten;
        biosphere.ResetCounters();
    }

    private CritterSystem _lastCritters;
    private long _prevCritterToxic, _prevCritterViral;
    private long _prevCritterBorn, _prevCritterHunger, _prevCritterAge, _prevCritterByCritter, _prevCritterByCreature, _prevCritterAttacks;

    private void WriteCritters(CritterSystem critters)
    {
        if (critters == null || !SimulationRules.Frame.Critters.Enabled)
        {
            _lastCritters = null;
            _row.Append(CritterPlaceholder);
            return;
        }

        if (!ReferenceEquals(_lastCritters, critters))
        {
            _lastCritters = critters;
            _prevCritterBorn = _prevCritterHunger = _prevCritterAge = _prevCritterByCritter = _prevCritterByCreature = _prevCritterAttacks = 0;
            _prevCritterToxic = _prevCritterViral = 0;
        }

        int n = critters.Count;
        WriteNext(n);
        WriteNext((int)(critters.Born - _prevCritterBorn));
        WriteNext((int)(critters.DiedHunger - _prevCritterHunger));
        WriteNext((int)(critters.DiedAge - _prevCritterAge));
        WriteNext((int)(critters.KilledByCritter - _prevCritterByCritter));
        WriteNext((int)(critters.KilledByCreature - _prevCritterByCreature));
        WriteComma();
        if (n > 0) WriteFloat(critters.MeanEnergy);
        WriteComma();
        if (n > 0) WriteFloat(critters.DietPlantMean);
        WriteComma();
        if (n > 0) WriteFloat(critters.DietFruitMean);
        WriteComma();
        if (n > 0) WriteFloat(critters.DietMeatMean);
        WriteNext(critters.SpeciesAlive);
        WriteNext((int)(critters.DiedToxic - _prevCritterToxic));
        WriteNext(critters.InfectedCount);
        WriteNext((int)(critters.ViralTransmissions - _prevCritterViral));
        WriteNext((int)(critters.Attacks - _prevCritterAttacks));
        WriteComma();
        if (!float.IsNaN(critters.SpeedMeatMean)) WriteFloat(critters.SpeedMeatMean);
        WriteComma();
        if (!float.IsNaN(critters.SpeedPlantMean)) WriteFloat(critters.SpeedPlantMean);
        WriteComma();
        if (n > 0) WriteFloat(critters.LegShare);

        _prevCritterAttacks = critters.Attacks;
        _prevCritterToxic = critters.DiedToxic;
        _prevCritterViral = critters.ViralTransmissions;
        _prevCritterBorn = critters.Born;
        _prevCritterHunger = critters.DiedHunger;
        _prevCritterAge = critters.DiedAge;
        _prevCritterByCritter = critters.KilledByCritter;
        _prevCritterByCreature = critters.KilledByCreature;
    }

    private static void AppendEconomyHeader(StringBuilder sb)
    {
        var rules = SimulationRules.Diagnostics;
        sb.Append(",money_stock,money_residual,money_vault,money_treasury,trades,trade_volume");
        for (int i = 0; i < rules.EconomyGoodCount; i++) sb.Append(",price_").Append(rules.GoodAt(i).objectId);
        for (int i = 0; i < rules.EconomyGoodCount; i++) sb.Append(",density_").Append(rules.GoodAt(i).objectId);
        sb.Append(",income_post,income_rest,build_upkeep");
        // Deal columns appear only with their flags, so a log without them keeps its columns.
        if (AnyDeals(rules)) sb.Append(",creature_money");
        if (rules.BountiesEnabled) sb.Append(",bounty_pay");
        if (rules.KnowledgeTradeEnabled) sb.Append(",lessons,news_true,news_false");
        if (rules.CaravansEnabled)
            sb.Append(",caravans_sent,caravans_arrived,caravans_lost,cargo_stolen,guard_pay,stock_caravans,flow_caravan_out");
        if (rules.LoansEnabled) sb.Append(",debt,repaid,defaulted");
        if (rules.PeddlersEnabled) sb.Append(",peddlers_arrived,peddlers_lost,peddler_goods");
    }

    private static bool AnyDeals(SimulationRules.DiagnosticInputs rules)
        => rules.BountiesEnabled || rules.KnowledgeTradeEnabled || rules.CaravansEnabled || rules.LoansEnabled;

    // World rows only; colony rows leave the deal columns empty.
    private void WriteDeals(WorldEconomy economy, bool world, EnergyLedger ledger)
    {
        var rules = SimulationRules.Diagnostics;
        if (!world)
        {
            int columns = (AnyDeals(rules) ? 1 : 0) + (rules.BountiesEnabled ? 1 : 0) + (rules.KnowledgeTradeEnabled ? 3 : 0)
                + (rules.CaravansEnabled ? 7 : 0) + (rules.LoansEnabled ? 3 : 0) + (rules.PeddlersEnabled ? 3 : 0);
            for (int i = 0; i < columns; i++) WriteComma();
            return;
        }

        var accounts = economy?.Accounts.Ledger;
        if (AnyDeals(rules)) WriteLong(economy?.CreatureMoney ?? 0L);
        if (rules.BountiesEnabled) WriteWindow(0, accounts?.Moved(MoneyReason.Bounty) ?? 0L);
        if (rules.KnowledgeTradeEnabled)
        {
            WriteWindow(1, economy?.Lessons.Completed ?? 0L);
            WriteWindow(2, economy?.News.Confirmed ?? 0L);
            WriteWindow(3, economy?.News.Refuted ?? 0L);
        }
        if (rules.CaravansEnabled)
        {
            var caravans = economy?.Caravans;
            WriteWindow(4, caravans?.Sent ?? 0L);
            WriteWindow(5, caravans?.Arrived ?? 0L);
            WriteWindow(6, caravans?.Lost ?? 0L);
            double stolen = caravans?.Stolen ?? 0d;
            WriteComma();
            WriteFloat((float)(stolen - _prevCargoStolen));
            _prevCargoStolen = stolen;
            WriteWindow(7, accounts?.Moved(MoneyReason.Guard) ?? 0L);
            WriteComma();
            WriteFloat(ledger != null ? ledger.StockCaravans : 0f);
            WriteComma();
            WriteFloat(ledger != null ? ledger.Window.CaravanOut : 0f);
        }
        if (rules.LoansEnabled)
        {
            WriteLong(economy?.Loans.Debt ?? 0L);
            WriteWindow(8, economy?.Loans.Repaid ?? 0L);
            WriteWindow(9, economy?.Loans.Defaults ?? 0L);
        }
        if (rules.PeddlersEnabled)
        {
            WriteWindow(10, economy?.Peddlers.Arrived ?? 0L);
            WriteWindow(11, economy?.Peddlers.Lost ?? 0L);
            double peddled = economy?.Peddlers.Delivered ?? 0d;
            WriteComma();
            WriteFloat((float)(peddled - _prevPeddled));
            _prevPeddled = peddled;
        }
    }

    private void WriteWindow(int slot, long total)
    {
        WriteLong(total - _prevDeals[slot]);
        _prevDeals[slot] = total;
    }

    private void NoteService(int c, int field, double total)
    {
        int slot = c * ServiceFields + field;
        double delta = total - _prevService[slot];
        _prevService[slot] = total;
        _serviceDelta[slot] = delta;
        _worldService[field] += delta;
    }

    private void WriteService(WorldEconomy economy, int c)
    {
        for (int field = 0; field < ServiceFields; field++)
        {
            WriteComma();
            WriteFloat(economy == null ? 0f : (float)(c < 0 ? _worldService[field] : _serviceDelta[c * ServiceFields + field]));
        }
    }

    // World rows: money, the trades of the window and the market of every good. Colony rows: the treasury. Both end with what
    // serving others earned and what the buildings cost in the window. Zeros with the economy off.
    private void WriteEconomy(WorldEconomy economy, ColonyState colony, int c, EnergyLedger ledger = null)
    {
        var rules = SimulationRules.Diagnostics;
        int goods = rules.EconomyGoodCount;
        if (colony != null)
        {
            _row.Append(",,,,");
            long treasury = economy != null && !colony.IsWild ? economy.Holdings(WorldEconomy.AccountOf(colony)) : 0L;
            _row.Append(treasury.ToString(Inv));
            _row.Append(",,");
            for (int i = 0; i < goods * 2; i++) WriteComma();
            WriteService(economy, c);
            WriteDeals(economy, false, ledger);
            return;
        }

        long stock = economy?.Accounts.Stock ?? 0L;
        WriteLong(stock);
        WriteLong(economy != null ? economy.Accounts.Ledger.Residual(stock) : 0L);
        WriteLong(economy?.Holdings(MoneyAccounts.Vault) ?? 0L);
        WriteComma();
        long trades = economy?.Exchange.Trades ?? 0L, volume = economy?.Exchange.Volume ?? 0L;
        WriteLong(trades - _prevTrades);
        WriteLong(volume - _prevVolume);
        _prevTrades = trades;
        _prevVolume = volume;
        for (int i = 0; i < goods; i++) WriteLong(economy?.Maker.Reference(i) ?? 0L);
        for (int i = 0; i < goods; i++)
        {
            WriteComma();
            WriteFloat(economy?.Census.Density(i) ?? 0f);
        }
        WriteService(economy, c);
        WriteDeals(economy, true, ledger);
    }

    private void WriteLong(long value)
    {
        WriteComma();
        _row.Append(value.ToString(Inv));
    }

    private static int CritterSpeciesColumnCount()
        => math.min(SimulationRules.Diagnostics.CritterSpecies.Length, CritterGenome.MaxSpecies);

    // World row only: the food web.
    private void WriteFoodWeb(CritterSystem critters, ChunkFoodIndex foodIndex, EnergyLedger ledger, BiosphereSystem biosphere)
    {
        bool live = critters != null && SimulationRules.Frame.Critters.Enabled;
        if (!ReferenceEquals(_lastFoodWebCritters, critters))
        {
            _lastFoodWebCritters = critters;
            _prevWoodBites = _prevWoodRemoved = _prevStoneBites = _prevStoneRemoved = _prevStrains = 0;
        }
        if (!ReferenceEquals(_lastFoodWebIndex, foodIndex))
        {
            _lastFoodWebIndex = foodIndex;
            _prevTreeSprouts = 0;
        }

        for (int s = 0; s < _critterSpeciesColumns; s++)
        {
            WriteComma();
            if (live) _row.Append(critters.SpeciesCounts[s].ToString(Inv));
        }

        if (critters != null)
        {
            WriteNext((int)(critters.WoodBites - _prevWoodBites));
            WriteNext((int)(critters.WoodRemoved - _prevWoodRemoved));
            WriteNext((int)(critters.StoneBites - _prevStoneBites));
            WriteNext((int)(critters.StoneRemoved - _prevStoneRemoved));
            _prevWoodBites = critters.WoodBites;
            _prevWoodRemoved = critters.WoodRemoved;
            _prevStoneBites = critters.StoneBites;
            _prevStoneRemoved = critters.StoneRemoved;
        }
        else
            for (int i = 0; i < 4; i++) WriteComma();

        WriteComma();
        if (foodIndex != null && foodIndex.TryMeanFertility(out float fertility)) WriteFloat(fertility);
        WriteComma();
        WriteFloat(ledger != null ? ledger.Window.WoodIntake : 0f);

        WriteComma();
        if (foodIndex != null)
        {
            foodIndex.CountPlants(_plantCounts);
            for (int s = 0; s < foodIndex.PlantSpeciesCount; s++)
            {
                if (s > 0) _row.Append('|');
                _row.Append(foodIndex.PlantSpecies(s).name.Replace(',', ' ').Replace('|', ' '));
                _row.Append('=');
                _row.Append(_plantCounts[s].ToString(Inv));
            }
        }

        if (foodIndex != null)
        {
            WriteNext(foodIndex.CountTrees());
            WriteNext((int)(foodIndex.TreeSprouts - _prevTreeSprouts));
            _prevTreeSprouts = foodIndex.TreeSprouts;
        }
        else
            for (int i = 0; i < 2; i++) WriteComma();

        if (critters != null)
        {
            WriteNext((int)(critters.ViralEmergences - _prevStrains));
            _prevStrains = critters.ViralEmergences;
        }
        else WriteComma();

        WriteComma();
        if (foodIndex != null && foodIndex.TryMeanWetness(out float wetness)) WriteFloat(wetness);

        int cells = biosphere != null && SimulationRules.Frame.BiosphereEnabled ? biosphere.CellCount : 0;
        int3 bodies = cells > 0 ? biosphere.SampleBodies() : int3.zero;
        WriteComma();
        if (cells > 0) WriteFloat((float)bodies.y / cells);
        WriteComma();
        if (bodies.x > 0) WriteFloat((float)bodies.y / bodies.x);
        WriteComma();
        if (cells > 0) WriteInt(bodies.z);
    }

    private const string BuildingHeader =
        ",cells_placed,cells_decayed,cells_taken_by_others,sites_living,sheltered_night_share,flow_build" +
        ",build_radius,build_elongation,build_wall_density,build_roof_share,build_height,build_openings,build_opening_angle" +
        ",build_storage_share,build_symmetry,build_material";

    private void NoteBuilding(int c, ColonyStats s)
    {
        _buildSampler[0] = s.CellsPlaced;
        _buildSampler[1] = s.CellsDecayed;
        _buildSampler[2] = s.CellsTaken;
        _buildSampler[3] = s.NightSeconds;
        _buildSampler[4] = s.NightShelteredSeconds;
        for (int k = 0; k < BuildFields; k++)
        {
            int slot = c * BuildFields + k;
            double delta = _buildSampler[k] - _prevBuild[slot];
            _prevBuild[slot] = _buildSampler[k];
            _buildDelta[slot] = delta;
            _worldBuild[k] += delta;
        }
    }

    // Cells placed, worn away and taken in the window, sites standing now, the share of night member-seconds under a roof, energy spent, gene means.
    private void WriteBuilding(ColonyState colony, int c, EnergyLedger ledger, EvolutionService evolution, ColonyRegistry colonies, int n)
    {
        if (!_buildingColumns) return;
        bool world = colony == null;
        for (int k = 0; k < 3; k++)
        {
            WriteComma();
            WriteFloat((float)(world ? _worldBuild[k] : _buildDelta[c * BuildFields + k]));
        }

        int living = 0;
        if (world) { for (int i = 0; i < n; i++) living += colonies[i].Sites?.Living ?? 0; }
        else living = colony.Sites?.Living ?? 0;
        WriteComma();
        WriteFloat(living);

        double night = world ? _worldBuild[3] : _buildDelta[c * BuildFields + 3];
        double sheltered = world ? _worldBuild[4] : _buildDelta[c * BuildFields + 4];
        WriteComma();
        if (night > 0d) WriteFloat((float)(sheltered / night));

        WriteComma();
        if (world) WriteFloat(ledger != null ? ledger.Window.Build : 0f);

        for (int g = GeneticParameters.IdxBuildRadius; g <= GeneticParameters.IdxBuildMaterial; g++)
        {
            WriteComma();
            if (evolution == null) continue;
            if (!world) { if (!colony.IsWild) WriteFloat(evolution.MeanGene(colony, g)); continue; }
            double sum = 0d;
            int members = 0;
            for (int i = 0; i < n; i++)
            {
                int m = colonies[i].MemberCount;
                if (m <= 0 || colonies[i].IsWild) continue;
                sum += evolution.MeanGene(colonies[i], g) * m;
                members += m;
            }
            if (members > 0) WriteFloat((float)(sum / members));
        }
    }

    private void WriteStolen(double value)
    {
        WriteComma();
        WriteFloat((float)value);
    }

    // Window seconds of hungry agents of one colony (all, idle, plan kinds, no food known); the world row is their sum.
    private void NoteHungry(int c, ColonyStats s)
    {
        int b = c * HungrySeconds;
        NoteHungryOne(b, 0, s.HungryTotalSeconds);
        NoteHungryOne(b, 1, s.HungryIdleSeconds);
        for (int p = 0; p < PlanCatalog.Count; p++) NoteHungryOne(b, 2 + p, s.HungryPlanSeconds[p]);
        NoteHungryOne(b, HungrySeconds - 1, s.HungryNoFoodKnownSeconds);
    }

    private void NoteHungryOne(int b, int k, double total)
    {
        _hungryDelta[b + k] = total - _prevHungry[b + k];
        _prevHungry[b + k] = total;
        _worldHungry[k] += _hungryDelta[b + k];
    }

    private void WriteHunger(double[] seconds, int o, int[] d, int io)
    {
        for (int k = 0; k < HungrySeconds; k++)
        {
            WriteComma();
            WriteFloat((float)seconds[o + k]);
        }
        WriteNext(d[io + OffHunger]);
    }

    private void WriteWill(int[] d, int o, double energy)
    {
        for (int k = 0; k < 2 * InstinctBits.GroupCount; k++) WriteNext(d[o + OffWill + k]);
        WriteComma();
        WriteFloat((float)energy);
        int will = o + OffWill + 2 * InstinctBits.GroupCount;
        WriteNext(d[will]);
        WriteShare(d[will + 1], d[will + 1] + d[will + 2]);
    }

    private void WriteObedience(in CorrelationAccumulator corr)
    {
        WriteComma();
        if (corr.Count > 0) WriteFloat((float)corr.MeanX);
        WriteComma();
        if (corr.Count > 0) WriteFloat((float)corr.DeviationX);
        WriteFitnessCorrelation(in corr);
    }

    private void WriteBeliefs(in BeliefCount b)
    {
        WriteShare(b.Held, b.Members);
        WriteNext(b.Distinct);
        WriteShare(b.Taught, b.Held);
        WriteComma();
        if (b.Held > 0) WriteFloat((float)((double)b.DepthSum / b.Held));
        WriteShare(b.Wrong, b.Judged);
    }

    private void WriteCraft(int[] d, int o)
    {
        for (int k = 0; k < CraftFields; k++) WriteNext(d[o + OffCraft + k]);
    }

    private void WriteSlot(int[] d, int o)
    {
        for (int k = 0; k < SlotFields; k++) WriteNext(d[o + OffSlot + k]);
    }

    private void WriteHandling(int[] d, int o, double moved)
    {
        int put = d[o + OffHandle];
        WriteNext(put);
        WriteComma();
        if (put > 0) WriteFloat((float)(moved / put));
        for (int k = 1; k < HandleFields; k++) WriteNext(d[o + OffHandle + k]);
    }

    private void WriteBudding(ColonyState colony, int[] d, int o, ColonyRegistry colonies, int n)
    {
        int b = o + OffBudding;
        WriteComma();
        if (colony != null)
        {
            if (!colony.IsWild && colony.NestScoreKnown) WriteFloat(colony.NestScore);
        }
        else
        {
            float sum = 0f;
            int members = 0;
            for (int c = 0; c < n; c++)
            {
                ColonyState k = colonies[c];
                if (k.IsWild || k.MemberCount <= 0 || !k.NestScoreKnown) continue;
                sum += k.NestScore * k.MemberCount;
                members += k.MemberCount;
            }
            if (members > 0) WriteFloat(sum / members);
        }
        WriteNext(d[b]);
        WriteNext(d[b + 1]);
        WriteNext(d[b + 2]);
        WriteComma();
        if (colony == null)
        {
            int civil = 0;
            for (int c = 0; c < n; c++) if (!colonies[c].IsWild) civil++;
            WriteInt(civil);
        }
    }

    private void WriteRecovery(ColonyState colony, int[] d, int o, double foodEaten)
    {
        WriteComma();
        if (colony != null && !colony.IsWild && colony.MemberCount > 0)
        {
            float share = colony.Nest.ExploredShare(SimulationRules.Diagnostics.CoverageExploredThreshold);
            if (share >= 0f) WriteFloat(share);
        }
        WriteNext(d[o + OffReseeds]);
        WriteComma();
        _row.Append(foodEaten.ToString("G9", Inv));
    }

    private void NotePlanSeconds(int slot, int worldSlot, int field, double value)
    {
        double delta = value - _prevPlanSeconds[slot + field];
        _prevPlanSeconds[slot + field] = value;
        _planSecondsDelta[slot + field] = delta;
        _worldPlanSeconds[worldSlot + field] += delta;
    }

    private void WritePlanTermination(double[] seconds, int secondsOffset, int[] d, int o)
    {
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            int so = secondsOffset + p * PlanSecondFields;
            int eo = o + OffPlanEnds + p * PlanEndFields;
            for (int k = 0; k < PlanSecondFields; k++)
            {
                WriteComma();
                _row.Append(seconds[so + k].ToString("G9", Inv));
            }
            for (int k = 0; k < PlanEndFields; k++) WriteNext(d[eo + k]);
        }
    }

    private void WriteSense(bool world)
    {
        if (!world)
        {
            _row.Append(SensePlaceholder);
            return;
        }
        WriteNext(PerceptionCounters.Food);
        WriteNext(PerceptionCounters.Grid);
        WriteNext(PerceptionCounters.Terrain);
        WriteNext(PerceptionCounters.Object);
        WriteNext(PerceptionCounters.Vectorize);
    }

    private void WriteReproduction(int[] d, int o)
    {
        for (int k = 0; k < ReproductionFields; k++) WriteNext(d[o + OffReproduction + k]);
    }

    private void WriteStressShare(int[] d, int o)
    {
        int b = o + OffStressShare;
        WriteShare(d[b + 1], d[b]);
        WriteShare(d[b + 3], d[b + 2]);
    }

    private void WriteShare(int part, int total)
    {
        WriteComma();
        if (total > 0) WriteFloat(part / (float)total);
    }

    private void WriteExploration(ColonyState colony, ColonyRegistry colonies, int n)
    {
        WriteComma();
        if (colony != null)
        {
            if (colony.Brain != null) WriteFloat(colony.Brain.ExplorationDecayNow);
            return;
        }
        double sum = 0d;
        int count = 0;
        for (int c = 0; c < n; c++)
        {
            var other = colonies[c];
            if (other.IsWild || other.Brain == null) continue;
            sum += other.Brain.ExplorationDecayNow;
            count++;
        }
        if (count > 0) WriteFloat((float)(sum / count));
    }

    private void WritePlasticity(ColonyState colony, ColonyRegistry colonies, int n, int recycled)
    {
        WriteComma();
        if (colony != null)
        {
            float share = colony.Brain != null ? colony.Brain.DormantShare : -1f;
            if (share >= 0f) WriteFloat(share);
        }
        else
        {
            double sum = 0d;
            int count = 0;
            for (int c = 0; c < n; c++)
            {
                var other = colonies[c];
                if (other.IsWild || other.MemberCount <= 0 || other.Brain == null) continue;
                float share = other.Brain.DormantShare;
                if (share < 0f) continue;
                sum += share;
                count++;
            }
            if (count > 0) WriteFloat((float)(sum / count));
        }
        WriteNext(recycled);
    }

    // Mean columns are per invocation, the _p95 and max columns per frame; an unavailable or empty window leaves the cell empty (docs/simulation_log.md, perf columns).
    private void WritePerf(bool world)
    {
        if (_perfColumns)
        {
            bool read = world && _perf != null;
            if (read) _perf.Take();
            for (int i = 0; i < PerfRecorders.Columns.Length; i++)
            {
                WriteComma();
                if (read && _perf.TryGetValue(i, out double value)) WriteFloat((float)value);
            }

            // Scheduling counters: window sums of the tick batches; the ratio stays empty without active agents.
            for (int i = 0; i < SchedulingCounters.Columns.Length; i++)
            {
                WriteComma();
                if (!world) continue;
                if (i < SchedulingCounters.CountColumns) WriteInt(SchedulingCounters.CountOf(i));
                else if (SchedulingCounters.ActiveAgents > 0) WriteFloat(SchedulingCounters.RowsPerActive());
            }
        }

        if (_visColumns)
        {
            if (!world || !VisibilityDiagnostics.TryGetCurrentSnapshot(out var v))
            {
                _row.Append(',', 29);
                if (world) WriteNext(VisibilityRuntime.Revision);
                else WriteComma();
                return;
            }
            WriteNext(v.CandidateTerrainBlocks);
            WriteNext(v.VisibleTerrainBlocks);
            WriteNext(v.ShadowOnlyTerrainBlocks);
            WriteNext(v.CandidateClusters);
            WriteNext(v.VisibleClusters + v.IntersectingClusters);
            WriteNext(v.FrustumRejectedClusters);
            WriteNext(v.OccludedClusters);
            WriteNext(v.ProjectedRejectedClusters);
            WriteNext(v.FarSourceInstances);
            if (v.FarGpuCullingActive) WriteComma();
            else WriteNext(v.SubmittedFarInstances);
            WriteNext(v.CandidateFarInstances);
            WriteNext(v.ShadowCastingFarInstances);
            WriteNext(v.ShadowOnlyFarInstances);
            WriteNext(v.FarDrawCalls);
            WriteNext(v.FarGpuCullingActive ? 1 : 0);
            WriteNext(v.VisibleGrassBlocks);
            WriteNext(v.CandidateGrassBlocks);
            WriteNext(v.GrassDrawCalls);
            WriteNext(v.VisibleAgentBodies);
            WriteNext(v.CandidateAgents);
            WriteNext(v.VisibleAgentLabels);
            WriteNext(v.ActiveVisualAnimations);
            WriteNext(v.SubmittedBiosphereInstances);
            WriteNext(v.VisibleCritters);
            WriteComma();
            WriteFloat((float)v.CpuVisibilityMs);
            WriteNext(v.Frame);
            WriteNext(v.ConfigRevision);
            WriteNext(v.LiveLeaves);
            WriteNext(v.SubmittedLeaves);
            WriteNext(VisibilityRuntime.Revision);
        }
    }

    private void WriteConflictWorld(ColonyRegistry colonies, int n)
    {
        Array.Clear(_conflictSum, 0, _conflictSum.Length);
        Array.Clear(_conflictN, 0, _conflictN.Length);
        for (int c = 0; c < n; c++)
        {
            var conflict = colonies[c].Brain?.Conflict;
            if (conflict == null || !conflict.Fresh) continue;
            for (int i = 0; i < GradientConflict.Pairs; i++) AddConflict(i, conflict.Cos[i]);
            for (int i = 0; i < GradientConflict.Groups; i++) AddConflict(GradientConflict.Pairs + i, conflict.Norm[i]);
            conflict.Consume();
        }
        for (int i = 0; i < _conflictSum.Length; i++)
        {
            WriteComma();
            if (_conflictN[i] > 0) WriteFloat((float)(_conflictSum[i] / _conflictN[i]));
        }
    }

    private void AddConflict(int slot, float value)
    {
        if (float.IsNaN(value)) return;
        _conflictSum[slot] += value;
        _conflictN[slot]++;
    }

    private static string SnakeCase(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char ch = name[i];
            if (char.IsUpper(ch) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Application.quitting -= Dispose;
        CloseNavigation();
        _writer?.Dispose();
        _writer = null;
        _speechTables?.Dispose();
        _speechTables = null;
        _perf?.Dispose();
        _perf = null;
        if (_perfColumns) SchedulingCounters.Enabled = false;
        _brainDistance?.Dispose();
        _brainDistance = null;
    }
}
