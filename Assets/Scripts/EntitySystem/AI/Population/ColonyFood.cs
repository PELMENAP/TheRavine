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
    private struct Bird
    {
        public float2 Position, Nest;
        public float Energy, Age, Speed;
        public SeedGut Gut;
    }

    private Bird[] _birds;
    private long[] _habitats = System.Array.Empty<long>();
    private int _count;
    private int _anomalyChunkVersion = -1;
    public WarmthField Warmth { get; set; }

    private void ClearBirds()
    {
        for (int i = 0; i < _count; i++)
            CreatureCore.DropSeed(ref _birds[i].Gut, _birds[i].Position, _index, false, ref _ledger.Flows);
        _ledger.Flows.BirdDrain += _ledger.StockBirds;
        _ledger.StockBirds = 0f;
        _ledger.Birds = _count = 0;
        _birds = null;
    }

    internal void TickBirds(float dt, in SimulationRules.RulesFrame r)
    {
        if (!r.BirdEcology)
        {
            if (_birds != null) ClearBirds();
            return;
        }
        ref var flows = ref _ledger.Flows;
        if (_birds == null)
        {
            int n = _index.CopyChunkKeys(ref _habitats);
            if (n == 0) return;
            _birds = new Bird[math.max(1, r.BirdCapacity)];
            _count = math.min(_birds.Length, r.BirdFounders);
            for (int i = 0; i < _count; i++)
            {
                float2 at = ChunkFoodIndex.ChunkCenter(_habitats[RavineRandom.RangeInt(0, n)]);
                _birds[i] = new Bird { Nest = at, Position = at, Speed = r.BirdFlightSpeed, Energy = r.BirdStart, Gut = SeedGut.Empty };
                flows.BirdSeed += r.BirdStart;
            }
        }

        // Descending order keeps newborns and swap-back survivors out of the remaining steps.
        for (int i = _count - 1; i >= 0; i--)
        {
            ref Bird bird = ref _birds[i];
            bird.Age += dt;
            bool nesting = bird.Age >= r.BirdMaturity && bird.Energy >= r.BirdStart + r.BirdStart + r.BirdNestCost;
            float2 target = bird.Nest;
            if (!nesting && _index.TryFindNearestFood(bird.Position.x, bird.Position.y, r.BirdForageRadius, out long cell, out _))
                target = ChunkFoodIndex.CellCenter(cell);
            float2 delta = target - bird.Position;
            float distance = math.min(math.length(delta), bird.Speed * dt);
            float cost = r.BirdBasal * dt + distance * r.BirdFlightCost;
            float paid = math.min(cost, bird.Energy);
            flows.BirdDrain += paid;
            bird.Energy -= paid;
            if (bird.Energy <= 0f || bird.Age >= r.BirdLifespan)
            {
                CreatureCore.DropSeed(ref bird.Gut, bird.Position, _index, false, ref flows);
                float stored = _index.ReturnToSoil(bird.Position.x, bird.Position.y, bird.Energy);
                flows.SoilReturn += stored;
                flows.BirdDrain += bird.Energy - stored;
                flows.BirdDied++;
                _birds[i] = _birds[--_count];
                continue;
            }

            bird.Position += math.normalizesafe(delta) * distance;
            if (CreatureCore.SeedDue(ref bird.Gut, dt))
                CreatureCore.DropSeed(ref bird.Gut, bird.Position, _index, r.BirdDispersal, ref flows);
            if (nesting)
            {
                if (distance < math.length(delta) || bird.Energy <= r.BirdStart + r.BirdNestCost) continue;
                if (_count == _birds.Length) { flows.BirdFull++; continue; }
                bird.Energy -= r.BirdStart + r.BirdNestCost;
                flows.BirdDrain += r.BirdNestCost;
                flows.BirdBorn++;
                float speed = bird.Speed * (1f + RavineRandom.RangeFloat(-r.BirdMutation, r.BirdMutation));
                _birds[_count++] = new Bird { Nest = bird.Nest, Position = bird.Position, Energy = r.BirdStart, Speed = speed, Gut = SeedGut.Empty };
            }
            else if (_index.TryEatNear(bird.Position, true, true, out float food, out _, out int origin))
            {
                if (_index.TryTakeEatenPayload(out var payload)) ViralPayloadPool.Release(ref payload);
                float seed = CreatureCore.TakeSeed(ref bird.Gut, _index, origin, food, in r, ref flows);
                flows.BirdFood += food;
                bird.Energy += food - seed;
            }
            else
            {
                // A strike creates carrion or a soil return. Only a successful bite feeds the bird.
                if (_critters != null && bird.Energy < r.BirdStart && r.BirdStrikePower > 0f
                    && _critters.TryStrike(bird.Position, r.BirdStrikeReach, r.BirdStrikePower, out _))
                    flows.BirdHunts++;
                if (_index.TryEatCarrion(bird.Position, out float meat))
                {
                    if (_index.TryTakeEatenPayload(out var carrier)) ViralPayloadPool.Release(ref carrier);
                    bird.Energy += meat;
                    flows.BirdCarrion += meat;
                }
            }
        }
        _ledger.Birds = _count;
        _ledger.StockBirds = 0f;
        for (int i = 0; i < _count; i++) _ledger.StockBirds += _birds[i].Energy;
    }

    private CritterSystem _critters;

    public ChunkFoodIndex Index => _index;
    public int FoodCount => _index != null ? _index.FoodCount : 0;

    public ColonyFood(EnergyLedger ledger)
    {
        _ledger = ledger;
    }

    public void Bind(ChunkFoodIndex index, float now)
    {
        if (!ReferenceEquals(_index, index)) { ClearBirds(); DisposeCritters(); }
        _index           = index;
        _lastEcologyTime = now;
        _lastFrameTime   = now;
    }

    public void PruneUnloaded() => _index?.PruneUnloaded();

    internal System.Collections.Generic.Dictionary<long, byte[]> SavedCells;
    internal System.Collections.Generic.Dictionary<long, byte[]> CaptureCells()
        => SimulationRules.Frame.Biosphere.Selection && _biosphere != null ? _biosphere.CaptureChunks() : SavedCells;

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
        ClearBirds();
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
        TickBirds(dt, in rules);
        TickAnomalies(dt);
        TickBiosphere(dt);
    }

    // Drives persistent ecological anomalies without spawning creatures:
    // ThermalFissure emits bounded warmth (active in winter, booked as FuelHeat/WarmthEmit) and dries soil;
    // StormBald registers local charge bias on WeatherEvent; MineralOutcrop raises fertility within the stone ceiling once per chunk load.
    public void TickAnomalies(float dt)
    {
        if (_index == null || !(dt > 0f)) return;
        int n = _index.CopyChunkKeys(ref _habitats);
        if (n == 0) return;

        int version = _index.ChunkSetVersion;
        bool syncWeather = version != _anomalyChunkVersion;
        var weather = _index.Map?.Events?.Weather;
        if (syncWeather && weather != null)
        {
            weather.ClearChargeAnomalies();
            _anomalyChunkVersion = version;
        }

        WarmthField warmth = Warmth;
        if (warmth == null) ServiceLocator.Services.TryGet(out warmth);
        float fertilityCeiling = SimulationRules.Frame.Critters.StoneFertilityCeiling;

        for (int i = 0; i < n; i++)
        {
            long key = _habitats[i];
            if (!_index.TryGetGround(key, out ChunkData cd, out _) || !cd.Anomaly.Active) continue;
            ChunkAnomaly a = cd.Anomaly;
            switch (a.Kind)
            {
                case AnomalyKind.ThermalFissure:
                    if (warmth != null && a.Strength > 0f)
                    {
                        int cell = warmth.Index(a.WorldPos);
                        if (cell >= 0)
                        {
                            float heat = a.Strength * dt;
                            warmth.Add(cell, heat);
                            _ledger.Flows.FuelHeat += heat;
                            _ledger.Flows.WarmthEmit += heat;
                        }
                    }
                    if (a.Secondary > 0f) _index.DryMoisture(key, math.exp2(-dt * a.Secondary));
                    break;

                case AnomalyKind.StormBald:
                    if (syncWeather && weather != null) weather.AddChargeAnomaly(a.WorldPos, a.Radius, a.Strength);
                    break;

                case AnomalyKind.MineralOutcrop:
                    if (cd.AnomalyApplied == 0 && _index.RaiseFertility(key, a.Strength, fertilityCeiling))
                        cd.AnomalyApplied = 1;
                    break;
            }
        }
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
        if (SavedCells != null && SimulationRules.Frame.Biosphere.Selection)
        {
            _biosphere.RestoreChunks(SavedCells);
            SavedCells = null;
        }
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
