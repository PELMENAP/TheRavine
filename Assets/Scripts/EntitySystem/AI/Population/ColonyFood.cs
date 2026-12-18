using Unity.Mathematics;
using Unity.Profiling;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;

public sealed class ColonyFood
{
    private static readonly ProfilerMarker TickMarker = new("ColonyFood.Tick");

    private readonly int _maxFood;
    private readonly EnergyLedger _ledger;
    private ChunkFoodIndex _index;
    private float _lastEcologyTime;
    private float _lastFrameTime;
    private BiosphereSystem _biosphere;
    private CritterSystem _critters;

    public ChunkFoodIndex Index => _index;
    public int FoodCount => _index != null ? _index.FoodCount : 0;

    public ColonyFood(int maxFood, EnergyLedger ledger)
    {
        _maxFood = maxFood;
        _ledger  = ledger;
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
    // The nests critters sense danger from, mark flight in and raid; set once the registry exists.
    public ColonyRegistry Colonies { get; set; }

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

    // The ecology tick is due. A frame with the ecology tick carries no critter tick: critters run on the next frame
    // with dt measured from their own last tick, so no simulated time is lost and the two peaks do not coincide.
    public static bool EcologyDue(float now, float lastEcology, float interval) => now - lastEcology >= interval;

    // The two life ticks of one frame: the critter tick never shares a frame with the ecology tick.
    public static void Plan(float now, float lastEcology, float ecologyInterval, float critterDt, float critterInterval,
        out bool ecology, out bool critters)
    {
        ecology = EcologyDue(now, lastEcology, ecologyInterval);
        critters = !ecology && CritterSystem.TickDue(critterDt, critterInterval);
    }

    // Closes the critter tick scheduled by the previous frame. Agents call it before they read the critter store;
    // they never read the cell arrays, so the biosphere chains keep running until the next ecology tick or a reader.
    public void CompleteCritters() => _critters?.CompletePending();

    // Closes every scheduled life tick: the readers of the energy stocks and of the log call it first.
    public void CompletePending()
    {
        _critters?.CompletePending();
        _biosphere?.CompletePending();
    }

    public void Tick()
    {
        if (_index == null) return;
        using var scope = TickMarker.Auto();

        var rules = SimulationRules.Active;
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

        // The chunk slice runs every frame; meat, claims and the biosphere run once per ecologyTickInterval.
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
            TickCritters(rules, now);
            return;
        }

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
        _biosphere.Tick(dt, _index, _ledger, _maxFood);
    }

    private void TickCritters(SimulationRules rules, float now)
    {
        ref readonly var p = ref SimulationRules.Frame.Critters;
        if (!p.Enabled)
        {
            if (_critters != null) DisposeCritters();
            return;
        }
        _critters ??= new CritterSystem(new ChunkFoodCritterEnvironment(_index), _ledger, rules.CritterSpecies, p.Capacity,
            rules.CritterMaxObservers) { Observers = CritterObservers };
        if (_critters.FoodEnvironment != null) _critters.FoodEnvironment.Colonies = Colonies;
        _critters.Observers = CritterObservers;
        _critters.Deferred = SimulationRules.Frame.LifeJobsDeferred;
        _index.Critters = _critters;
        _critters.Tick(now, rules.EcologyTickInterval);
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

        var r = SimulationRules.Active;
        if (infected && virology.Modifiers.Liquefy >= r.LiquefyThreshold)
            _index.InfectNearby(position, r.LiquefyRadiusCells, r.LiquefyMaxCells, in payload);

        bool tainted = cause == DeathCause.Virus || cause == DeathCause.Toxic;
        int  taboo   = tainted && colony != null ? colony.ColonyId : 0;
        if (_index.TryAddCorpse(position, bodyEnergy, ref payload, infected, taboo, true)) return;

        if (bodyEnergy > 0f && colony != null && colony.Nest != null) colony.Nest.Storage += bodyEnergy;
        else _ledger.Flows.DeathLoss += bodyEnergy;
    }
}
