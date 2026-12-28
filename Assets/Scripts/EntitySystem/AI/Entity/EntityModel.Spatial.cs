using TheRavine.EntitySystem.AI.Perception;
using TheRavine.Generator;
using Unity.Mathematics;

public partial class EntityModel
{
    private SpatialMemory _memory;
    public SpatialMemory Memory => SimulationRules.Frame.SpatialMemoryEnabled ? _memory : null;
    public float PerceivedRadius => _headDetect;
    public bool RecallFood => !_foodValid && Memory != null && Memory.HasFood;
    public bool RecallSupply => !HasHeldObject && Memory != null && Memory.HasSupply
        && !(SimulationRules.Frame.HandleEnabled ? _harvest.Valid : _objectValid);

    private void ObserveSpace(float2 self, float2 food, bool sheltered, bool night, in SimulationRules.RulesFrame r)
    {
        if (Memory == null) return;
        float heat = _warmth == null ? 0f : math.saturate(_warmth.Read(_warmth.Index(self)) * r.SpatialHeatScale);
        var needs = new SpatialMemory.Needs
        {
            Hunger = IsHungry ? 1f : 1f - math.saturate(Digestion.Fill),
            Injury = 1f - math.saturate(Stats.Hp / math.max(math.EPSILON, Stats.MaxHealth)),
            Stress = Stress,
            Load = Carrying / math.max(math.EPSILON, CarryCapacity) + (HasHeldObject ? HeldTraits.Weight / math.max(math.EPSILON, r.ObjectWeightNorm) : 0f),
            Cold = !sheltered && (_winter || night) ? 1f - heat : 0f,
            Return = HasHome, Home = HomePosition,
            Food = _taskKind == TaskKind.BringFood ? 1f : 0f,
            Fuel = _taskKind == TaskKind.BringFuel ? 1f : _winterApproach,
            Material = _needs.WantsBuild ? 1f : 0f
        };
        float danger = ThreateningStranger(out _) ? 1f : 0f;
        Memory.Observe(self, in _lastTerrain, danger, heat, sheltered, in needs, _terrain.GroundHeight);
        if (_foodValid && !_foodIsCell && !_foodIsCritter) Memory.Remember(food, SpatialMemory.Kind.Food);
        bool seen = r.HandleEnabled ? _harvest.Valid : _objectValid;
        float clear = 0f;
        if (seen)
        {
            var info = _objectRegistry.Get(r.HandleEnabled ? _harvest.PrefabId : _objectPrefab);
            if (info != null && info.CanGather) info = info.GatherYield;
            var kind = ObjectSensor.IsStone(info) ? SpatialMemory.Kind.Stone :
                ObjectSensor.IsFuel(info) ? SpatialMemory.Kind.Fuel : SpatialMemory.Kind.Material;
            Memory.Remember(r.HandleEnabled ? _harvest.Position : _objectPos, kind);
            clear = r.HandleEnabled ? _harvest.Distance : _objectDistance;
        }
        else if (!HasHeldObject && Nest != null && (_warmth != null && r.ObjectFuelHeatPerUnit > 0f || r.BuildingsEnabled))
            clear = math.min(r.ObjectSenseRadius, SimulationRules.MaxObjectSenseRadius) * MapGenerator.TerrainScale;
        // An unavailable chunk or inactive sensor cannot contradict a sighting.
        float verification = _lastTerrain.IsValid ? r.EatRange : 0f;
        float foodClear = _foodIndex == null ? 0f : _foodValid ? _foodDistance : _headDetect;
        Memory.Select(self, math.min(verification, foodClear), math.min(verification, clear), Points);
    }
}
