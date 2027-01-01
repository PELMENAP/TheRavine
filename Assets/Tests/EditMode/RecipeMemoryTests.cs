using System;
using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using Unity.Mathematics;

// What a line and a colony know how to make, and who takes it over.
[Category("Core")]
public class RecipeMemoryTests
{
    private SimulationRules _rules;
    private CraftFixtures _things;
    private ColonyRegistry _colonies;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _things = new CraftFixtures();
        _things.AddHeldThings();
        _colonies = new ColonyRegistry();
    }

    [TearDown]
    public void TearDown()
    {
        _colonies.Dispose();
        _things.Destroy();
        TestRules.Release(_rules);
    }

    private ColonyState NewColony(params int[] known)
    {
        ColonyState colony = _colonies.Add(new float2(10f * _colonies.Count, 0f), null, 4);
        foreach (int number in known) colony.Recipes.Learn(number);
        return colony;
    }

    [Test]
    public void EveryNumberHasItsOwnBitAndAnotherNumberHasNone()
    {
        for (int number = 0; number <= CraftAttractor.MaxNumber; number++)
        {
            var memory = new RecipeMemory();
            memory.Learn(number);
            Assert.AreEqual(1UL << number, memory.Bits);
            for (int other = 0; other <= CraftAttractor.MaxNumber; other++) Assert.AreEqual(other == number, memory.Knows(other));
        }
        var none = new RecipeMemory();
        none.Learn(-1);
        none.Learn(CraftAttractor.MaxNumber + 1);
        Assert.AreEqual(0UL, none.Bits);
        Assert.IsFalse(new RecipeMemory(ulong.MaxValue).Knows(-1));
        Assert.IsFalse(new RecipeMemory(ulong.MaxValue).Knows(CraftAttractor.MaxNumber + 1));
    }

    [Test]
    public void AnHeirKeepsTheMemoryOfTheLineAndADeathWithoutOneEndsIt()
    {
        var line = new RecipeMemory(5UL);
        Assert.AreEqual(5UL, line.Passed(true).Bits);
        Assert.AreEqual(0UL, line.Passed(false).Bits);
    }

    // A bud, a fission and a reseeding all come through AdoptRecipes.
    [Test]
    public void AColonyFoundedAnewKnowsWhatItsDonorKnewAndAFreshOneNothing()
    {
        ColonyState donor = NewColony(2, 4), heir = NewColony(1);
        foreach (ReseedMode mode in Enum.GetValues(typeof(ReseedMode)))
        {
            heir.Recipes = new RecipeMemory(2UL);
            heir.AdoptRecipes(donor, mode);
            Assert.AreEqual(mode == ReseedMode.Fresh ? 0UL : donor.Recipes.Bits, heir.Recipes.Bits, mode.ToString());
        }

        heir.AdoptRecipes(donor, ReseedMode.Fresh);
        heir.Recipes.Learn(0);
        Assert.IsFalse(donor.Recipes.Knows(0), "the donor learns nothing from its daughter");
    }

    [Test]
    public void MergedColoniesKnowWhatEitherKnew()
    {
        ColonyState from = NewColony(1, 3), to = NewColony(3, 5);
        ColonyMerging.MoveBelongings(from, to, null);
        Assert.AreEqual(1UL << 1 | 1UL << 3 | 1UL << 5, to.Recipes.Bits);
    }

    [Test]
    public void AColonyIsRestoredWithItsMemory()
    {
        var saved = new PopulationSnapshot.Colony { Id = 1, LearningRate = .1f, GradientNorm = 1f, Entropy = .1f, Recipes = 1UL << 63 | 9UL };
        using var colony = new ColonyState(null, 0, 1, float2.zero, null, 4, saved: saved);
        Assert.AreEqual(saved.Recipes, colony.Recipes.Bits);
    }

    [Test]
    public void TheProfileKeepsTheRecipesAndVersionEightHasNone()
    {
        string world = "recipes_" + Guid.NewGuid().ToString("N").Substring(0, 16);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            PlayerProfileData profile = store.Issue(out _);
            profile.Recipes = 1UL << 63 | 5UL;
            profile.Generation = 3;
            store.Save(profile);
            Assert.IsTrue(store.TryLoad(profile.Id, out PlayerProfileData loaded));
            Assert.AreEqual(profile.Recipes, loaded.Recipes);

            string path = Path.Combine(root, "players", profile.Id.ToString("N") + ".player");
            byte[] bytes = File.ReadAllBytes(path);
            Array.Resize(ref bytes, bytes.Length - sizeof(ulong));
            BitConverter.GetBytes(8).CopyTo(bytes, 4);
            File.WriteAllBytes(path, bytes);
            Assert.IsTrue(store.TryLoad(profile.Id, out PlayerProfileData old));
            Assert.AreEqual(0UL, old.Recipes);
            Assert.AreEqual(3, old.Generation);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void OnlyASoundResultTeaches()
    {
        Assert.IsTrue(new CraftOutcome { Units = 1 }.Teaches);
        Assert.IsFalse(new CraftOutcome { Units = 1, Flaw = 5, Defect = 1 }.Teaches);
        Assert.IsFalse(new CraftOutcome { Match = 30 }.Teaches);
        Assert.IsFalse(CraftOutcome.Refuse(CraftRefusal.Tired).Teaches);
    }

    [Test]
    public void OnlyAKnownRecipeIsForeseenAndItIsWhatTheAttemptGives()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        CraftMix mix = CraftFixtures.Mix((CraftFixtures.Slab, 1), (CraftFixtures.Branch, 2), (CraftFixtures.Thread, 2));
        Assert.IsFalse(CraftLaw.Foresee(in mix, default, _things.Catalog, new RecipeMemory(1UL << 2), in r, out CraftOutcome expected));
        Assert.AreEqual(0, expected.Match);
        Assert.IsTrue(CraftLaw.Foresee(in mix, default, _things.Catalog, new RecipeMemory(1UL << 4), in r, out expected));
        CraftOutcome made = CraftLaw.Evaluate(in mix, default, _things.Catalog, in r);
        Assert.AreEqual(made.Match, expected.Match);
        Assert.AreEqual(4, expected.Number);
    }

    // Every unit made gives its whole list back, for every mix of up to three materials: more than any roll allows.
    [Test]
    public void MakingAndTakingApartNeverGains()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        CraftCatalog catalog = _things.Catalog;
        int[] materials =
        {
            CraftFixtures.Branch, CraftFixtures.Rock, CraftFixtures.Bark, CraftFixtures.Resin, CraftFixtures.Bolete, CraftFixtures.Slab, CraftFixtures.Thread,
        };
        int made = 0, max = r.CraftMaxUnitsPerPart;
        for (int a = 0; a < materials.Length; a++)
            for (int b = a + 1; b < materials.Length; b++)
                for (int c = b + 1; c < materials.Length; c++)
                    for (int units = 0; units < (max + 1) * (max + 1) * (max + 1); units++)
                    {
                        CraftMix mix = default;
                        int na = units % (max + 1), nb = units / (max + 1) % (max + 1), nc = units / (max + 1) / (max + 1);
                        if (na > 0) mix.Add(materials[a], na);
                        if (nb > 0) mix.Add(materials[b], nb);
                        if (nc > 0) mix.Add(materials[c], nc);
                        CraftOutcome outcome = CraftLaw.Evaluate(in mix, default, catalog, in r);
                        if (!outcome.Made) continue;
                        made++;
                        CraftLaw.TryBlend(in mix, default, catalog, out _, out float weight, out float heat, out float nutrition);
                        Assert.IsTrue(catalog.TryByResult(outcome.ResultId, out int index));
                        CraftMix back = CraftLaw.TakeApart(in catalog.At(index).Salvage, ItemQuality.Sound, () => .999f);
                        for (int i = 0; i < back.Count; i++)
                        {
                            int n = back.UnitsAt(i) * outcome.Units;
                            weight -= n * catalog.WeightOf(back.IdAt(i));
                            heat -= n * catalog.HeatOf(back.IdAt(i));
                            nutrition -= n * catalog.NutritionOf(back.IdAt(i));
                        }
                        Assert.GreaterOrEqual(math.min(weight, math.min(heat, nutrition)), -1e-3f, $"recipe {outcome.Number}");
                    }
        Assert.Greater(made, 0);
    }

    [Test]
    public void AListAboveTheShareGivesNothingBack()
    {
        const int Greedy = 40;
        _things.Attractor(9, _things.Thing(Greedy, 1f), new MaterialVector(1f, 1f, 1f, 0f, 1f, 1f), new MaterialVector(1f, 1f, 1f, 0f, 1f, 1f),
            .01f, 2f, 1, (CraftFixtures.Rock, 1));
        UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("gives nothing back"));
        _things.Build();
        Assert.IsTrue(_things.Catalog.TryByResult(Greedy, out int index));
        Assert.AreEqual(0, _things.Catalog.At(index).Salvage.Count);
    }
}
