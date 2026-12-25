using Unity.Mathematics;

using TheRavine.Generator;
using TheRavine.ObjectControl;

// What a body can tell about a thing without knowing its name. All a creature learns about things it learns through these.
public struct ObjectTraits
{
    public float Weight;
    public float Burn;
    public float Nutrition;
    public float Toxicity;
    public bool  Solid;
    // One body can take it off the ground, if it is not too heavy, and put it down again. Never an input of the brain.
    public bool  Liftable;
    // It takes a coin. Never an input of the brain either.
    public bool  SlotMachine;

    public static ObjectTraits Derive(ObjectInfo info, in SimulationRules.RulesFrame r)
    {
        var t = new ObjectTraits();
        if (info == null) return t;

        t.Weight = info.Weight > 0f ? info.Weight : DerivedWeight(info, in r);
        // Food is energy to eat, not to burn, whatever the fire can do to it: one energy is never given out twice.
        t.Burn = info.ObjectCanBurn && !info.IsFood ? r.ObjectFuelHeatPerUnit * info.YieldMul : 0f;
        if (info.IsFood)
        {
            t.Nutrition = info.YieldMul * (info.FoodKind == FoodKind.Large ? r.LargeFoodEnergy
                : info.FoodKind == FoodKind.Toxic ? r.EatEnergyFood * r.ToxicNutritionMul : r.EatEnergyFood);
            t.Toxicity = r.TraitsOf(info.FoodKind).Toxicity;
        }
        t.Solid = info.CollisionKind != CollisionKind.None;
        t.Liftable = CanLift(info);
        t.SlotMachine = info.IsSlotMachine;
        return t;
    }

    // Large food is shared by two eaters where it lies. A thing that leaves others behind when picked up would multiply by being carried around.
    public static bool CanLift(ObjectInfo info)
        => info != null && info.InstanceType == InstanceType.Interactable && info.InventoryItemInfo != null && info.InventoryItemInfo.isPlaceable
        && !info.NeedsTool && info.OnPickUpPattern == null && !(info.IsFood && info.FoodKind == FoodKind.Large);

    private static float DerivedWeight(ObjectInfo info, in SimulationRules.RulesFrame r)
    {
        int cells = 1 + (info.AdditionalOccupiedCells != null ? info.AdditionalOccupiedCells.Length : 0);
        float size = math.max(info.StoneSize, 0f);
        return cells * math.max(info.Levels, 1) * r.ObjectWeightPerCell + size * size * size * r.ObjectWeightPerStone;
    }

    // Every trait in 0..1, as the brain sees it.
    public readonly ObjectTraits Normalized(in SimulationRules.RulesFrame r) => new ObjectTraits
    {
        Weight    = math.saturate(Weight / math.max(r.HandleMaxWeight, 1e-3f)),
        Burn      = math.saturate(Burn / math.max(r.ObjectFuelHeatPerUnit, 1e-3f)),
        Nutrition = math.saturate(Nutrition / math.max(r.EatEnergyFood, 1e-3f)),
        Toxicity  = math.saturate(Toxicity),
        Solid     = Solid,
    };
}

// The traits of every prefab of a catalogue, indexed by prefab id. Built once; built again only when the catalogue or a rule it is made of changes.
public static class ObjectTraitsTable
{
    private static ObjectTraits[] _table = System.Array.Empty<ObjectTraits>();
    private static ObjectInfoRegistry _registry;
    private static int _revision = -1;
    private static float4 _rulesA, _rulesB;

    // Changes whenever the table is filled anew: what was derived from it is stale after that.
    public static int Version { get; private set; }

    public static ObjectTraits[] For(ObjectInfoRegistry registry)
    {
        ref readonly var r = ref SimulationRules.Frame;
        var a = new float4(r.ObjectFuelHeatPerUnit, r.ObjectWeightPerCell, r.ObjectWeightPerStone, r.EatEnergyFood);
        var b = new float4(r.ToxicNutritionMul, r.LargeFoodEnergy, r.FoodTraitsPlant.Toxicity, r.FoodTraitsToxic.Toxicity);
        if (ReferenceEquals(registry, _registry) && registry.Revision == _revision && math.all(a == _rulesA) && math.all(b == _rulesB)) return _table;

        if (_table.Length < registry.IdCapacity) _table = new ObjectTraits[registry.IdCapacity];
        for (int id = 0; id < _table.Length; id++) _table[id] = ObjectTraits.Derive(registry.Get(id), in r);
        _registry = registry;
        _revision = registry.Revision;
        _rulesA   = a;
        _rulesB   = b;
        Version++;
        return _table;
    }

    public static ObjectTraits Of(ObjectInfoRegistry registry, int prefabId)
    {
        if (registry == null) return default;
        var table = For(registry);
        return (uint)prefabId < (uint)table.Length ? table[prefabId] : default;
    }
}
