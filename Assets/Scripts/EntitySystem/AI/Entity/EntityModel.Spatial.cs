using TheRavine.EntitySystem.AI.Perception;
using TheRavine.Generator;
using Unity.Mathematics;

public partial class EntityModel
{
    internal float TravelDistance, TravelEnergy;
    internal bool Travelling, FamiliarTrip, LastLegBlocked;
    internal SpatialMemory PersonalMemory => _memory;
    private SpatialMemory _memory;
    public SpatialMemory Memory => SimulationRules.Frame.SpatialMemoryEnabled ? _memory : null;
    internal void ReleaseNavigation()
    {
        _memory?.Dispose();
        _memory = null;
    }

    public float PerceivedRadius => _headDetect;
    public bool RecallFood => !_foodValid && Memory != null && Memory.HasFood;
    public bool RecallSupply => !HasHeldObject && Memory != null && Memory.HasSupply
        && !(SimulationRules.Frame.HandleEnabled ? _harvest.Valid && _harvest.Position.Equals(Memory.Supply)
            : _objectValid && _objectPos.Equals(Memory.Supply));
    public SpatialMemory.Kind VisibleSupply(PlanKind plan) => ObjectSensor.Resource(_objectRegistry.Get(
        plan == PlanKind.Harvest && SimulationRules.Frame.HandleEnabled ? _harvest.PrefabId : _objectPrefab));

    private void ObserveSpace(float2 self, float2 food, bool sheltered, bool night, in SimulationRules.RulesFrame r)
    {
        if (Memory == null) return;
        Memory.RetentionBonus = Practice.SpatialMemory;
        float heat = _warmth == null ? 0f : math.saturate(_warmth.Read(_warmth.Index(self)) * r.SpatialHeatScale);
        float fuel = _winterApproach;
        if (!r.MaskTaskSignal && _taskKind == TaskKind.BringFuel) fuel = 1f;
        else if (IsAtNest && _warmth != null)
            fuel = math.max(fuel, ColonyTaskBoard.Need(TaskKind.BringFuel, _warmth.Read(_warmth.Index(self)), 0f, in r));
        var needs = new SpatialMemory.Needs
        {
            Hunger = IsHungry ? 1f : 1f - math.saturate(Digestion.Fill),
            Injury = 1f - math.saturate(Stats.Hp / math.max(math.EPSILON, Stats.MaxHealth)),
            Stress = r.MaskStressInput ? 0f : Stress,
            Load = Carrying / math.max(math.EPSILON, CarryCapacity) + (HasHeldObject ? HeldTraits.Weight / math.max(math.EPSILON, r.ObjectWeightNorm) : 0f),
            Cold = !sheltered && (_winter || night) ? 1f - heat : 0f,
            Return = HasHome, Home = HomePosition,
            Food = (!r.MaskTaskSignal && _taskKind == TaskKind.BringFood) || (Nest != null && Nest.Storage < r.SeekStorageLow * r.NestStorageNorm) ? 1f : 0f,
            Fuel = fuel,
            Material = _needs.HasSite && _needs.SiteMissing > 0 ? 1f : 0f
        };
        float danger = ThreateningStranger(out _) ? 1f : 0f;
        Memory.Observe(self, in _lastTerrain, danger, heat, sheltered, in needs, _terrain.GroundHeight);
        if (_foodValid && !_foodIsCell && !_foodIsCritter) Memory.Remember(food, SpatialMemory.Kind.Food);
        bool seen = r.HandleEnabled ? _harvest.Valid : _objectValid;
        float clear = 0f;
        SpatialMemory.Kind? observed = null;
        if (seen)
        {
            var info = _objectRegistry.Get(r.HandleEnabled ? _harvest.PrefabId : _objectPrefab);
            var kind = ObjectSensor.Resource(info);
            observed = kind;
            Memory.Remember(r.HandleEnabled ? _harvest.Position : _objectPos, kind);
            clear = r.HandleEnabled ? _harvest.Distance : _objectDistance;
        }
        else if (!HasHeldObject && Nest != null && (_warmth != null && r.ObjectFuelHeatPerUnit > 0f || r.BuildingsEnabled))
            clear = math.min(r.ObjectSenseRadius, SimulationRules.MaxObjectSenseRadius) * MapGenerator.TerrainScale;
        // An unavailable chunk or inactive sensor cannot contradict a sighting.
        float verification = _lastTerrain.IsValid ? r.EatRange : 0f;
        float foodClear = _foodIndex == null ? 0f : _foodValid ? _foodDistance : _headDetect;
        if (_map == null || _objectRegistry == null || r.ObjectSenseRadius <= 0 || SimulationClock.TimeD < _putUntil) clear = 0f;
        Memory.Select(self, math.min(verification, foodClear), math.min(verification, clear), Points, _map, observed, _foodIndex);
    }
}
