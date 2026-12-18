using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;

public sealed class ColonyFood
{
    private readonly int _maxFood;
    private readonly EnergyLedger _ledger;
    private ChunkFoodIndex _index;
    private float _lastEcologyTime;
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
    }

    public void PruneUnloaded() => _index?.PruneUnloaded();

    public BiosphereSystem Biosphere => _biosphere;
    public CritterSystem Critters => _critters;
    public ICritterObserverSource CritterObservers { get; set; }

    public void Dispose()
    {
        _biosphere?.Dispose();
        _biosphere = null;
        DisposeCritters();
    }

    private void DisposeCritters()
    {
        if (_index != null) _index.Critters = null;
        _critters?.Dispose();
        _critters = null;
    }

    public void Tick()
    {
        if (_index == null) return;

        var rules = SimulationRules.Active;
        float now = SimulationClock.Time;
        TickCritters(rules, now);
        float dt  = now - _lastEcologyTime;
        if (dt < rules.EcologyTickInterval) return;
        _lastEcologyTime = now;
        if (dt > rules.EcologyMaxStep) dt = rules.EcologyMaxStep;

        bool winter  = SeasonClock.IsWinter(now);
        _index.TickEcology(dt, SimulationClock.TimeD, winter, out float matured, out float spoiled,
            out float soilReleased, out float wilted, out float soilStored);
        ref var flows = ref _ledger.Flows;
        flows.FoodMaturation += matured;
        flows.CorpseSpoil    += spoiled;
        flows.SoilRelease    += soilReleased;
        flows.Wilt           += wilted;
        flows.SoilReturn     += soilStored;

        TickBiosphere(dt);
    }

    private void TickBiosphere(float dt)
    {
        if (!SimulationRules.Frame.BiosphereEnabled)
        {
            if (_biosphere != null) Dispose();
            return;
        }
        _biosphere ??= new BiosphereSystem(SimulationRules.Active);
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
        _critters.Observers = CritterObservers;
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
