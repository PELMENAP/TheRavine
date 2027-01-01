using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TheRavine.ObjectControl;
using UnityEditor;

// The recipes and materials as they lie in the project.
[Category("Assets")]
public class CraftDataTests
{
    private const string Menu = "Tools/TheRavine/Setup/World Objects/Create Craft Things";

    private SimulationRules _rules;
    private CraftCatalog _catalog;
    private readonly List<int> _materials = new();

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _materials.Clear();
        CraftAttractor[] attractors = CraftAttractor.LoadAll();
        if (attractors.Length == 0) Assert.Ignore($"No recipes in the project: run {Menu} and commit its assets");

        var registry = AssetDatabase.FindAssets("t:ObjectInfoRegistry").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>).First(r => r.objectInfos.Count > 0);
        registry.Rebuild();
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        var traits = new ObjectTraits[registry.IdCapacity];
        for (int id = 0; id < traits.Length; id++) traits[id] = ObjectTraits.Derive(registry.Get(id), in r);
        _catalog = new CraftCatalog(registry, traits, attractors);
        Assert.AreEqual(attractors.Length, _catalog.AttractorCount, "a recipe is left out: Tools/TheRavine/Validation/Validate All names the reason");
        for (int id = 0; id < registry.IdCapacity; id++)
            if (_catalog.IsMaterial(id)) _materials.Add(id);
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    [Test]
    public void EveryRecipeHasASoundMixInSomeSurroundings()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        var open = new HashSet<int>();
        for (int i = 0; i < _catalog.AttractorCount; i++) open.Add(_catalog.At(i).Number);

        var mixes = new List<CraftMix>();
        // Fewer kinds first: nearly every recipe is found among the small mixes.
        for (int kinds = 1; kinds <= CraftMix.MaxParts && open.Count > 0; kinds++)
        {
            mixes.Clear();
            Collect(default, 0, kinds, r.CraftMaxUnitsPerPart, mixes);
            foreach (CraftAmbient ambient in new[] { CraftAmbient.None, CraftAmbient.Hearth, CraftAmbient.Frost })
            {
                MaterialVector shift = CraftLaw.ShiftOf(ambient, 1f, in r);
                foreach (CraftMix mix in mixes)
                {
                    if (mix.TotalUnits < r.CraftMinUnits) continue;
                    CraftOutcome outcome = CraftLaw.Evaluate(in mix, in shift, _catalog, in r);
                    if (outcome.Made && outcome.Flaw == 0) open.Remove(outcome.Number);
                }
            }
        }
        CollectionAssert.IsEmpty(open, "recipes without a sound mix");
    }

    [Test]
    public void TheMaulIsSoundOfASlabTwoBranchesAndTwoThreadsAndOpensTheRock()
    {
        var registry = AssetDatabase.FindAssets("t:ObjectInfoRegistry").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>).First(r => r.objectInfos.Count > 0);
        ObjectInfo maul = Named(registry, "StoneMaul"), mass = Named(registry, "RockMass");
        if (maul == null)
        {
            Assert.IsFalse(mass != null && mass.NeedsTool, "the rock is closed and nothing opens it");
            Assert.Ignore("No maul in the project: run Tools/TheRavine/Setup/World Objects/Create Stone Tools and commit its assets");
        }

        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        CraftMix mix = default;
        mix.Add(Named(registry, "RockSlab").Id, 1);
        mix.Add(Named(registry, "Branch").Id, 2);
        mix.Add(Named(registry, "Thread").Id, 2);
        MaterialVector shift = CraftLaw.ShiftOf(CraftAmbient.None, 1f, in r);
        CraftOutcome outcome = CraftLaw.Evaluate(in mix, in shift, _catalog, in r);

        Assert.IsTrue(outcome.Made);
        Assert.AreEqual(0, outcome.Flaw);
        Assert.AreEqual(4, outcome.Number);
        Assert.IsTrue(mass.NeedsTool, "no hand lifts the rock");
        Assert.IsTrue(MiningLaw.CanMine(mass, maul));
    }

    [Test]
    public void TheRadioIsSoundOfAChunkABranchAToadstoolAndABinding()
    {
        var registry = AssetDatabase.FindAssets("t:ObjectInfoRegistry").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>).First(r => r.objectInfos.Count > 0);
        ObjectInfo radio = Named(registry, "Radio");
        if (radio == null) Assert.Ignore("No radio in the project: run Tools/TheRavine/Setup/World Objects/Create Radio and commit its assets");

        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        MaterialVector shift = CraftLaw.ShiftOf(CraftAmbient.None, 1f, in r);
        foreach (string binding in new[] { "Bark", "Thread" })
        {
            ObjectInfo binder = Named(registry, binding);
            if (binder == null) continue;
            CraftMix mix = default;
            mix.Add(Named(registry, "RockChunk").Id, 1);
            mix.Add(Named(registry, "Branch").Id, 1);
            mix.Add(Named(registry, "Toadstool").Id, 1);
            mix.Add(binder.Id, 2);
            CraftOutcome outcome = CraftLaw.Evaluate(in mix, in shift, _catalog, in r);
            Assert.IsTrue(outcome.Made, binding);
            Assert.AreEqual(5, outcome.Number, binding);
            Assert.AreEqual(0, outcome.Flaw, binding);
        }
        Assert.IsTrue(radio.IsRadio);
        Assert.IsTrue(ObjectTraits.CanLift(radio), "whoever made it can put it up elsewhere");
        Assert.LessOrEqual(ObjectTraits.Derive(radio, in r).Weight, r.HandleMaxWeight);
    }

    [Test]
    public void TheSlotMachineIsSoundOfRockTwoBranchesAndThreeResin()
    {
        var registry = AssetDatabase.FindAssets("t:ObjectInfoRegistry").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>).First(r => r.objectInfos.Count > 0);
        ObjectInfo machine = Named(registry, "SlotMachine");
        if (machine == null) Assert.Ignore("No slot machine in the project: run Tools/TheRavine/Setup/World Objects/Create Slot Machine and commit its assets");

        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        MaterialVector shift = CraftLaw.ShiftOf(CraftAmbient.None, 1f, in r);
        foreach ((string rock, int units) in new[] { ("RockSlab", 1), ("RockChunk", 2) })
        {
            CraftMix mix = default;
            mix.Add(Named(registry, rock).Id, units);
            mix.Add(Named(registry, "Branch").Id, 2);
            mix.Add(Named(registry, "Resin").Id, 3);
            CraftOutcome outcome = CraftLaw.Evaluate(in mix, in shift, _catalog, in r);
            Assert.IsTrue(outcome.Made, rock);
            Assert.AreEqual(6, outcome.Number, rock);
            Assert.AreEqual(0, outcome.Flaw, rock);
        }
        Assert.IsTrue(machine.IsSlotMachine);
        Assert.IsTrue(ObjectTraits.CanLift(machine), "whoever made it can put it up elsewhere");
        Assert.LessOrEqual(ObjectTraits.Derive(machine, in r).Weight, r.HandleMaxWeight);
    }

    [Test]
    public void FloraRecipesHaveSoundMixesDistinctTargetsAndConductivitySupport()
    {
        var registry = AssetDatabase.FindAssets("t:ObjectInfoRegistry").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>).First(r => r.objectInfos.Count > 0);
        if (Named(registry, "WillowFiber") == null)
            Assert.Ignore("No flora expansion in the project: run Tools/TheRavine/Setup/World Objects/Create Flora Expansion and commit its assets");

        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        MaterialVector none = CraftLaw.ShiftOf(CraftAmbient.None, 1f, in r);
        MaterialVector hearth = CraftLaw.ShiftOf(CraftAmbient.Hearth, 1f, in r);

        (int Number, string Id, MaterialVector Shift, (string Part, int Units)[] Mix)[] cases =
        {
            (8,  "ThreadCloak",     none,   new[] { ("WillowFiber", 4), ("RockChunk", 1) }),
            (9,  "HerbalPoultice",  hearth, new[] { ("Wormwood", 3), ("Resin", 1) }),
            (10, "FiberHood",       none,   new[] { ("PlantFiber", 3), ("JuniperNeedle", 2) }),
            (11, "WovenBoots",      none,   new[] { ("WillowFiber", 2), ("JuniperWood", 2) }),
            (12, "LightningRod",    none,   new[] { ("FrostSedge", 3), ("RockChunk", 1) }),
            (13, "SmokeBeacon",     hearth, new[] { ("FrostSedge", 4), ("Cattail", 1) }),
            (14, "FieldBinoculars", none,   new[] { ("FrostSedge", 3), ("JuniperWood", 1), ("RockChunk", 1) }),
            (15, "BoneBarometer",   none,   new[] { ("FrostSedge", 3), ("Wormwood", 2) }),
        };

        foreach (var test in cases)
        {
            CraftMix mix = default;
            foreach (var (part, units) in test.Mix)
            {
                ObjectInfo info = Named(registry, part);
                Assert.IsNotNull(info, part);
                mix.Add(info.Id, units);
            }
            CraftOutcome outcome = CraftLaw.Evaluate(in mix, in test.Shift, _catalog, in r);
            Assert.IsTrue(outcome.Made, test.Id);
            Assert.AreEqual(test.Number, outcome.Number, test.Id);
            Assert.AreEqual(0, outcome.Flaw, test.Id);
        }

        Assert.IsTrue(_catalog.Weighs((int)MaterialAxis.Conductivity));
        Assert.IsTrue(Named(registry, "ThreadCloak").InventoryItemInfo.Accepts(SlotKind.Chest));
        Assert.IsTrue(Named(registry, "FiberHood").InventoryItemInfo.Accepts(SlotKind.Head));
        Assert.IsTrue(Named(registry, "WovenBoots").InventoryItemInfo.Accepts(SlotKind.Boots));
        Assert.IsTrue(Named(registry, "FieldBinoculars").InventoryItemInfo.Accepts(SlotKind.Artifact));
        Assert.IsTrue(Named(registry, "BoneBarometer").InventoryItemInfo.Accepts(SlotKind.Artifact));
        Assert.IsFalse(Named(registry, "LightningRod").ObjectCanBurn);
        Assert.Greater(Named(registry, "LightningRod").Material.conductivity, 0.5f);
        Assert.IsTrue(Named(registry, "SmokeBeacon").EmitsWhenHeld);
    }

    private static ObjectInfo Named(ObjectInfoRegistry registry, string itemId) =>
        registry.objectInfos.FirstOrDefault(info => info != null && info.InventoryItemInfo != null && info.InventoryItemInfo.id == itemId);

    private void Collect(CraftMix mix, int from, int kinds, int maxUnits, List<CraftMix> into)
    {
        if (kinds == 0)
        {
            into.Add(mix);
            return;
        }
        for (int i = from; i < _materials.Count; i++)
            for (int units = 1; units <= maxUnits; units++)
            {
                CraftMix next = mix;
                next.Add(_materials[i], units);
                Collect(next, i + 1, kinds - 1, maxUnits, into);
            }
    }
}
