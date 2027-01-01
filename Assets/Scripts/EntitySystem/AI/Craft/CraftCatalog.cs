using System;
using UnityEngine;

using TheRavine.ObjectControl;

// Materials by object id and attractors by number as plain arrays: all the craft law reads.
public sealed class CraftCatalog
{
    public struct Attractor
    {
        public byte Number;
        public ushort ResultId;
        public MaterialVector Target;
        // Sums to 1: a recipe with few weighted axes would otherwise pull every mix.
        public MaterialVector Weights;
        public float InvRadiusSq;
        public float UnitWeight;
        public int MaxUnits;
        // What one unit takes of the mix: what it gives itself, or what its parts give once it is taken apart.
        public float Heat;
        public float Nutrition;
        public CraftMix Salvage;
    }

    private struct Material
    {
        public bool Usable;
        public MaterialVector Vector;
        public float Weight;
        public float Heat;
        public float Nutrition;
    }

    private static CraftCatalog _current;
    private static ObjectInfoRegistry _registry;
    private static int _traitsVersion = -1;

    private readonly Material[] _materials;
    private readonly Attractor[] _attractors;

    public CraftCatalog(ObjectInfoRegistry registry, ObjectTraits[] traits, CraftAttractor[] attractors)
    {
        _materials = new Material[registry.IdCapacity];
        for (int id = 0; id < _materials.Length; id++)
        {
            ObjectInfo info = registry.Get(id);
            if (info == null || !info.IsMaterial) continue;
            ref readonly ObjectTraits t = ref traits[id];
            // A non-food, non-burnable material with energy (such as loose thread) can be compacted into fuel; raw heat stays 0 outside craft.
            float heat = !info.ObjectCanBurn && !info.IsFood && info.Material.energy > 0f
                ? info.Material.energy * SimulationRules.Frame.ObjectFuelHeatPerUnit
                : t.Burn;
            _materials[id] = new Material
            {
                Usable = t.Weight > 0f && info.InventoryItemInfo != null && info.Material.IsFinite,
                Vector = info.Material, Weight = t.Weight, Heat = heat, Nutrition = t.Nutrition,
            };
        }

        var byNumber = new CraftAttractor[CraftAttractor.MaxNumber + 1];
        int count = 0;
        for (int i = 0; i < attractors.Length; i++)
        {
            CraftAttractor a = attractors[i];
            if (a == null || !IsUsable(a, registry) || byNumber[a.Number] != null)
            {
                if (a != null) Debug.LogWarning($"[CraftCatalog] {a.name} is left out: Tools/TheRavine/Validation/Validate All names the reason", a);
                continue;
            }
            byNumber[a.Number] = a;
            count++;
        }

        _attractors = new Attractor[count];
        for (int n = 0, at = 0; n < byNumber.Length; n++)
            if (byNumber[n] != null) _attractors[at++] = Bake(byNumber[n], traits, registry);
    }

    public int AttractorCount => _attractors.Length;

    // In the order of the numbers.
    public ref readonly Attractor At(int index) => ref _attractors[index];

    // The recipe of a thing; of two the smaller number.
    public bool TryByResult(int id, out int index)
    {
        for (index = 0; index < _attractors.Length; index++)
            if (_attractors[index].ResultId == id) return true;
        return false;
    }

    public bool TryByNumber(int number, out int index)
    {
        for (index = 0; index < _attractors.Length; index++)
            if (_attractors[index].Number == number) return true;
        return false;
    }

    // False for an axis no recipe asks about.
    public bool Weighs(int axis)
    {
        for (int i = 0; i < _attractors.Length; i++)
            if (_attractors[i].Weights[axis] > 0f) return true;
        return false;
    }

    public bool IsMaterial(int id) => (uint)id < (uint)_materials.Length && _materials[id].Usable;

    public MaterialVector VectorOf(int id) => _materials[id].Vector;
    public float WeightOf(int id) => _materials[id].Weight;
    public float HeatOf(int id) => _materials[id].Heat;
    public float NutritionOf(int id) => _materials[id].Nutrition;

    // Built from the registry and Resources/CraftInfo; built again only when the traits were.
    public static CraftCatalog For(ObjectInfoRegistry registry)
    {
        ObjectTraits[] traits = ObjectTraitsTable.For(registry);
        if (_current != null && ReferenceEquals(registry, _registry) && ObjectTraitsTable.Version == _traitsVersion) return _current;

        _current = new CraftCatalog(registry, traits, CraftAttractor.LoadAll());
        _registry = registry;
        _traitsVersion = ObjectTraitsTable.Version;
        return _current;
    }

    private static bool IsUsable(CraftAttractor a, ObjectInfoRegistry registry)
    {
        if ((uint)a.Number > CraftAttractor.MaxNumber || a.Result == null || registry.Get(a.Result.Id) != a.Result || a.Result.InventoryItemInfo == null) return false;
        if (!(a.Radius > 0f) || !(a.UnitWeight > 0f) || a.MaxUnits < 1 || !(a.WeightSum > 0f) || !a.Target.IsFinite || !a.AxisWeights.IsFinite) return false;
        for (int i = 0; i < MaterialVector.Axes; i++)
            if (a.AxisWeights[i] < 0f) return false;
        return true;
    }

    // What comes out of one attempt always fits one slot.
    private static int MaxUnitsOf(CraftAttractor a)
    {
        int stack = a.Result.InventoryItemInfo.maxItemsInInventorySlot;
        return Math.Min(stack > 0 ? Math.Min(a.MaxUnits, stack) : a.MaxUnits, byte.MaxValue);
    }

    private static Attractor Bake(CraftAttractor a, ObjectTraits[] traits, ObjectInfoRegistry registry)
    {
        CraftMix salvage = SalvageOf(a, traits, registry, out float heat, out float nutrition);
        ref readonly ObjectTraits result = ref traits[a.Result.Id];
        return new Attractor
        {
            Number = (byte)a.Number, ResultId = a.Result.Id, Target = a.Target, Weights = a.AxisWeights.Scaled(1f / a.WeightSum),
            InvRadiusSq = 1f / (a.Radius * a.Radius), UnitWeight = a.UnitWeight, MaxUnits = MaxUnitsOf(a),
            Heat = Math.Max(result.Burn, heat), Nutrition = Math.Max(result.Nutrition, nutrition), Salvage = salvage,
        };
    }

    // A list that breaks the bounds gives nothing back.
    private static CraftMix SalvageOf(CraftAttractor a, ObjectTraits[] traits, ObjectInfoRegistry registry, out float heat, out float nutrition)
    {
        heat = 0f;
        nutrition = 0f;
        var listed = new CraftMix();
        float weight = 0f;
        SalvagePart[] parts = a.Salvage;
        for (int i = 0; parts != null && i < parts.Length; i++)
        {
            ObjectInfo thing = parts[i].thing;
            bool known = thing != null && registry.Get(thing.Id) == thing && thing.InventoryItemInfo != null;
            listed.Add(known ? thing.Id : 0, parts[i].units);
            if (!known) continue;
            ref readonly ObjectTraits t = ref traits[thing.Id];
            weight += t.Weight * parts[i].units;
            heat += t.Burn * parts[i].units;
            nutrition += t.Nutrition * parts[i].units;
        }
        if (listed.Count == 0) return default;
        if (listed.TryNormalise(1, byte.MaxValue, out CraftMix salvage) &&
            CraftLaw.SalvageFits(weight, a.UnitWeight, SimulationRules.Frame.CraftSalvageShare)) return salvage;

        Debug.LogWarning($"[CraftCatalog] {a.name} gives nothing back: Tools/TheRavine/Validation/Validate All names the reason", a);
        heat = 0f;
        nutrition = 0f;
        return default;
    }
}
