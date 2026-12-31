using Unity.Mathematics;
using Unity.Profiling;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;

public sealed class ColonyFood
{
    private static readonly ProfilerMarker TickMarker = new("ColonyFood.Tick");

    private readonly EnergyLedger _ledger;
    private ChunkFoodIndex _index;
    private float _lastEcologyTime;
    private float _lastFrameTime;
    private BiosphereSystem _biosphere;
    private CritterSystem _critters;

    public ChunkFoodIndex Index => _index;
    public int FoodCount => _index != null ? _index.FoodCount : 0;

    public ColonyFood(EnergyLedger ledger)
    {
        _ledger = ledger;
    }

    public void Bind(ChunkFoodIndex index, float now)
    {
        if (!ReferenceEquals(_index, index)) DisposeCritters();
        _index           = index;
        _lastEcologyTime = now;
        _lastFrameTime   = now;
    }

    public void PruneUnloaded() => _index?.PruneUnloaded();

    public BiosphereSystem Biosphere => _biosphere;
    public CritterSystem Critters => _critters;
    public ICritterObserverSource CritterObservers { get; set; }
    public ColonyRegistry Colonies { get; set; }
    private CaravanTrade _caravans;
    public CaravanTrade Caravans
    {
        set
        {
            _caravans = value;
            if (_critters?.FoodEnvironment != null) _critters.FoodEnvironment.Caravans = value;
        }
    }

    public void Dispose()
    {
        DisposeBiosphere();
        DisposeCritters();
    }

    private void DisposeBiosphere()
    {
        _biosphere?.Dispose();
        _biosphere = null;
    }

    private void DisposeCritters()
    {
        if (_index != null) _index.Critters = null;
        _critters?.Dispose();
        _critters = null;
    }

    // A frame with the ecology tick carries no critter tick; critters run on the next frame
    // with dt measured from their own last tick, so no simulated time is lost.
    public static bool EcologyDue(float now, float lastEcology, float interval) => now - lastEcology >= interval;

    public static void Plan(float now, float lastEcology, float ecologyInterval, float critterDt, float critterInterval,
        out bool ecology, out bool critters)
    {
        ecology = EcologyDue(now, lastEcology, ecologyInterval);
        critters = !ecology && CritterSystem.TickDue(critterDt, critterInterval);
    }

    // Closes the critter tick scheduled by the previous frame.
    // Agents call it before they read the critter store.
    public void CompleteCritters() => _critters?.CompletePending();

    // Closes every scheduled life tick: readers of the energy stocks and of the log call it first.
    public void CompletePending()
    {
        _critters?.CompletePending();
        _biosphere?.CompletePending();
    }

    public void Tick()
    {
        if (_index == null) return;
        using var scope = TickMarker.Auto();

        ref readonly var rules = ref SimulationRules.Frame;
        float now = SimulationClock.Time;
        float frameDt = now - _lastFrameTime;
        _lastFrameTime = now;
        float dt  = now - _lastEcologyTime;
        bool due  = EcologyDue(now, _lastEcologyTime, rules.EcologyTickInterval);
        if (due)
        {
            _lastEcologyTime = now;
            if (dt > rules.EcologyMaxStep) dt = rules.EcologyMaxStep;
        }

        bool winter = SeasonClock.IsWinter(now);
        _index.TickEcologyFrame(frameDt, due ? dt : 0f, SimulationClock.TimeD, winter, out float matured, out float spoiled,
            out float soilReleased, out float wilted, out float soilStored);
        ref var flows = ref _ledger.Flows;
        flows.FoodMaturation += matured;
        flows.CorpseSpoil    += spoiled;
        flows.SoilRelease    += soilReleased;
        flows.Wilt           += wilted;
        flows.SoilReturn     += soilStored;

        if (!due)
        {
            TickCritters(now, rules.EcologyTickInterval);
            return;
        }

        flows.FoodSpawn += _index.GrowPlants(dt, SeasonClock.Value(now));
        _index.GrowTrees(dt, SeasonClock.Value(now));

        _critters?.NoteEcologyTick();
        TickBiosphere(dt);
    }

    private void TickBiosphere(float dt)
    {
        if (!SimulationRules.Frame.BiosphereEnabled)
        {
            if (_biosphere != null) DisposeBiosphere();
            return;
        }
        _biosphere ??= new BiosphereSystem(SimulationRules.Active);
        _biosphere.Deferred = SimulationRules.Frame.LifeJobsDeferred;
        _biosphere.Observers = CritterObservers;
        _biosphere.Tick(dt, _index, _ledger, int.MaxValue);
    }

    private void TickCritters(float now, float interval)
    {
        ref readonly var p = ref SimulationRules.Frame.Critters;
        if (!p.Enabled)
        {
            if (_critters != null) DisposeCritters();
            return;
        }
        _critters ??= new CritterSystem(new ChunkFoodCritterEnvironment(_index), _ledger, SimulationRules.Active.CritterSpecies, p.Capacity,
            SimulationRules.Active.CritterMaxObservers) { Observers = CritterObservers };
        if (_critters.FoodEnvironment != null)
        {
            _critters.FoodEnvironment.Colonies = Colonies;
            _critters.FoodEnvironment.Caravans = _caravans;
        }
        _critters.Observers = CritterObservers;
        _critters.Deferred = SimulationRules.Frame.LifeJobsDeferred;
        _index.Critters = _critters;
        _critters.Tick(now, interval);
    }

    public void DropCorpse(EntityModel model, DeathCause cause)
        => DropCorpse(model, model.DeathPosition, model.BodyEnergy, model.Colony, cause);

    public void DropCorpse(IBreeder body, float2 position, float bodyEnergy, ColonyState colony, DeathCause cause)
    {
        if (body.Stats == null || body.Stats.IsDisposed) return;
        if (_index == null)
        {
            _ledger.Flows.DeathLoss += bodyEnergy;
            return;
        }

        var virology = body.Virology;
        ViralPayload payload = default;
        bool infected = virology != null && virology.TryExtractPayload(out payload);

        ref readonly var r = ref SimulationRules.Frame;
        if (infected && virology.Modifiers.Liquefy >= r.LiquefyThreshold)
            _index.InfectNearby(position, r.LiquefyRadiusCells, r.LiquefyMaxCells, in payload);

        bool tainted = cause == DeathCause.Virus || cause == DeathCause.Toxic;
        int  taboo   = tainted && colony != null ? colony.ColonyId : 0;
        if (_index.TryAddCorpse(position, bodyEnergy, ref payload, infected, taboo, true)) return;

        if (bodyEnergy > 0f && colony != null && colony.Nest != null) colony.Nest.Storage += bodyEnergy;
        else _ledger.Flows.DeathLoss += bodyEnergy;
    }
}
