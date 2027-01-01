using System.Collections.Generic;
using System.Reflection;
using TheRavine.ObjectControl;
using UnityEngine;

// The start materials and the first three recipes, made in memory: the tests of the law do not need the assets of the menu.
public sealed class CraftFixtures
{
    public const int Branch = 1;
    public const int Rock = 2;
    public const int Bark = 3;
    public const int Resin = 4;
    public const int Bolete = 5;
    public const int Charcoal = 6;
    public const int Ration = 7;
    public const int Block = 8;
    public const int Torch = 9;
    public const int Maul = 10;
    public const int Slab = 11;
    public const int Thread = 12;

    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly List<Object> _made = new();
    private readonly List<CraftAttractor> _attractors = new();

    public readonly ObjectInfoRegistry Registry;
    public CraftCatalog Catalog { get; private set; }

    public CraftFixtures(bool startData = true)
    {
        Registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        if (startData)
        {
            Material(Branch, 1f, new MaterialVector(.45f, .35f, .60f, 0f, .10f, .35f), burns: true);
            Material(Rock, 1.25f, new MaterialVector(.95f, 0f, 0f, .05f, 0f, .90f));
            Material(Bark, .5f, new MaterialVector(.20f, .90f, .40f, 0f, .15f, .20f), burns: true);
            Material(Resin, .5f, new MaterialVector(.10f, .60f, .95f, 0f, .20f, .30f), burns: true);
            Material(Bolete, 1f, new MaterialVector(.10f, .25f, .25f, .05f, .60f, .25f), food: true);
            Attractor(0, Thing(Charcoal, 1f, burns: true, yieldMul: 1.75f), new MaterialVector(.42f, .42f, .96f, 0f, .13f, .33f),
                new MaterialVector(2f, 1f, 3f, 0f, 1f, 1f), .11f, 1.5f, 4);
            Attractor(1, Thing(Ration, 1f, food: true, yieldMul: 1.5f), new MaterialVector(.13f, .38f, .31f, 0f, .55f, .24f),
                new MaterialVector(1f, 3f, 2f, 0f, 3f, 1f), .11f, 2.5f, 4);
            Attractor(2, Thing(Block, 1f), new MaterialVector(.84f, .13f, .06f, 0f, .02f, .79f),
                new MaterialVector(2f, 1f, 1f, 0f, 1f, 2f), .13f, 2.5f, 4, (Rock, 1));
        }
        Build();
    }

    // The torch and the maul with what they are made of.
    public void AddHeldThings()
    {
        Material(Slab, 2.5f, new MaterialVector(.95f, 0f, 0f, .05f, 0f, .90f));
        Material(Thread, .5f, new MaterialVector(.15f, 1f, .25f, 0f, .15f, .10f));
        ObjectInfo torch = Thing(Torch, 1f, burns: true, yieldMul: .25f);
        Hold(torch, 1f, 0f, 160f);
        Attractor(3, torch, new MaterialVector(.32f, .50f, .70f, 0f, .12f, .33f), new MaterialVector(1f, 2f, 3f, 0f, 1f, 1f), .13f, 1.5f, 4, (Bark, 1));
        ObjectInfo maul = Thing(Maul, 3f);
        Hold(maul, 1.5f, 40f, 0f);
        Attractor(4, maul, new MaterialVector(.63f, .35f, .31f, 0f, .07f, .55f), new MaterialVector(2f, 3f, 1f, 0f, 1f, 2f), .12f, 3f, 1, (Rock, 1));
        Build();
    }

    public static void Hold(ObjectInfo info, float strikeMul, float uses, float flameSeconds)
    {
        Set(info, "strikeMul", strikeMul);
        Set(info, "expectedUses", uses);
        Set(info, "flameSeconds", flameSeconds);
        Set(info, "emitsWhenHeld", flameSeconds > 0f);
    }

    // Again after every thing or recipe that was added.
    public void Build()
    {
        Registry.Rebuild();
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        var traits = new ObjectTraits[Registry.IdCapacity];
        for (int id = 0; id < traits.Length; id++) traits[id] = ObjectTraits.Derive(Registry.Get(id), in r);
        Catalog = new CraftCatalog(Registry, traits, _attractors.ToArray());
    }

    public ObjectInfo Thing(int id, float weight, bool burns = false, bool food = false, float yieldMul = 1f)
    {
        ObjectInfo info = BlueprintFixtures.MakeObject((ushort)id);
        Set(info, "weight", weight);
        Set(info, "objectCanBurn", burns);
        Set(info, "isFood", food);
        Set(info, "yieldMul", yieldMul);
        Set(info.InventoryItemInfo, "_maxItemsInInventorySlot", 10);
        _made.Add(info.InventoryItemInfo);
        _made.Add(info);
        Registry.objectInfos.Add(info);
        return info;
    }

    public ObjectInfo Material(int id, float weight, MaterialVector vector, bool burns = false, bool food = false)
    {
        ObjectInfo info = Thing(id, weight, burns, food);
        Set(info, "isMaterial", true);
        Set(info, "material", vector);
        return info;
    }

    public void Attractor(int number, ObjectInfo result, MaterialVector target, MaterialVector weights, float radius, float unitWeight, int maxUnits,
        params (int id, int units)[] salvage)
    {
        var attractor = ScriptableObject.CreateInstance<CraftAttractor>();
        Set(attractor, "number", number);
        Set(attractor, "result", result);
        Set(attractor, "target", target);
        Set(attractor, "axisWeights", weights);
        Set(attractor, "radius", radius);
        Set(attractor, "unitWeight", unitWeight);
        Set(attractor, "maxUnits", maxUnits);
        Set(attractor, "salvage", System.Array.ConvertAll(salvage, part => new SalvagePart { thing = Registry.objectInfos.Find(i => i.Id == part.id), units = part.units }));
        _made.Add(attractor);
        _attractors.Add(attractor);
    }

    public IInventoryItemInfo Item(int id) => Registry.Get(id).InventoryItemInfo;

    public static CraftMix Mix(params (int id, int units)[] parts)
    {
        var mix = new CraftMix();
        foreach (var (id, units) in parts) mix.Add(id, units);
        return mix;
    }

    private static void Set(Object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);

    public void Destroy()
    {
        foreach (Object made in _made) Object.DestroyImmediate(made);
        Object.DestroyImmediate(Registry);
    }
}
