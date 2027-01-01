using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class CraftLawTests
{
    private SimulationRules _rules;
    private CraftFixtures _things;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _things = new CraftFixtures();
    }

    [TearDown]
    public void TearDown()
    {
        _things.Destroy();
        TestRules.Release(_rules);
    }

    private CraftOutcome Evaluate(CraftMix mix, MaterialVector ambient = default)
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        return CraftLaw.Evaluate(in mix, in ambient, _things.Catalog, in r);
    }

    private static MaterialVector Hearth(float strength) => CraftLaw.ShiftOf(CraftAmbient.Hearth, strength, in SimulationRules.Frame);

    // One recipe that weighs the given axes, and one material that is the whole mix.
    private CraftOutcome Alone(MaterialVector target, MaterialVector weights, float radius, MaterialVector vector)
    {
        _things.Destroy();
        _things = new CraftFixtures(false);
        _things.Material(1, 1f, vector);
        _things.Attractor(0, _things.Thing(2, 1f), target, weights, radius, 1f, 4);
        _things.Build();
        return Evaluate(CraftFixtures.Mix((1, 2)));
    }

    private static MaterialVector All(float value) => new(value, value, value, value, value, value);

    [Test]
    public void TheStartDataMakesTheThingsOfItsRecipes()
    {
        CraftOutcome ration = Evaluate(CraftFixtures.Mix((CraftFixtures.Bark, 1), (CraftFixtures.Bolete, 2)));
        Assert.AreEqual(CraftFixtures.Ration, ration.ResultId);
        Assert.AreEqual(96, ration.Match);
        Assert.AreEqual(1, ration.Units);
        Assert.IsTrue(ration.Quality.IsSound);

        CraftOutcome block = Evaluate(CraftFixtures.Mix((CraftFixtures.Rock, 2), (CraftFixtures.Bark, 1)));
        Assert.AreEqual(CraftFixtures.Block, block.ResultId);
        Assert.AreEqual(99, block.Match);

        CraftMix dark = CraftFixtures.Mix((CraftFixtures.Branch, 1), (CraftFixtures.Resin, 1));
        CraftOutcome charcoal = Evaluate(dark, Hearth(1f));
        Assert.AreEqual(CraftFixtures.Charcoal, charcoal.ResultId);
        Assert.AreEqual(95, charcoal.Match);
        Assert.AreEqual(1, charcoal.Units);
        Assert.Less(Evaluate(dark).Match, charcoal.Match, "charcoal needs the hearth");
    }

    [Test]
    public void TheOrderOfThePartsChangesNoBit()
    {
        var parts = new[] { (CraftFixtures.Branch, 1), (CraftFixtures.Rock, 3), (CraftFixtures.Bark, 2), (CraftFixtures.Resin, 1), (CraftFixtures.Rock, 1) };
        CraftOutcome expected = Evaluate(CraftFixtures.Mix(parts));
        Assert.IsFalse(expected.Refused);
        int seen = 0;
        Permute(parts, 0, order =>
        {
            CraftOutcome got = Evaluate(CraftFixtures.Mix(order));
            Assert.AreEqual((expected.Number, expected.ResultId, expected.Units, expected.Match, expected.Flaw, expected.Defect),
                (got.Number, got.ResultId, got.Units, got.Match, got.Flaw, got.Defect));
            for (int i = 0; i < MaterialVector.Axes; i++) Assert.AreEqual(math.asint(expected.Error[i]), math.asint(got.Error[i]));
            seen++;
        });
        Assert.AreEqual(120, seen);
    }

    private static void Permute((int, int)[] parts, int from, System.Action<(int, int)[]> visit)
    {
        if (from == parts.Length)
        {
            visit(parts);
            return;
        }
        for (int i = from; i < parts.Length; i++)
        {
            (parts[from], parts[i]) = (parts[i], parts[from]);
            Permute(parts, from + 1, visit);
            (parts[from], parts[i]) = (parts[i], parts[from]);
        }
    }

    [Test]
    public void TheMatchNeverFallsOnTheStraightWayToATarget()
    {
        Alone(All(.5f), All(1f), .3f, All(.5f));
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        var from = new MaterialVector(1f, 0f, .9f, .1f, 1f, 0f);
        int last = -1;
        for (int step = 0; step <= 200; step++)
        {
            float t = step / 200f;
            var v = new MaterialVector();
            for (int i = 0; i < MaterialVector.Axes; i++) v[i] = math.lerp(from[i], .5f, t);
            int match = CraftLaw.Judge(in v, _things.Catalog, in r, out _).Match;
            Assert.GreaterOrEqual(match, last);
            last = match;
        }
        Assert.AreEqual(100, last);
    }

    [TestCase(44, CraftClass.Scrap, 0)]
    [TestCase(45, CraftClass.Rough, 55)]
    [TestCase(79, CraftClass.Rough, 25)]
    [TestCase(80, CraftClass.Working, 20)]
    [TestCase(94, CraftClass.Working, 10)]
    [TestCase(95, CraftClass.Sound, 0)]
    public void TheClassesBeginAtTheirBorders(int match, CraftClass expected, int flaw)
    {
        const float Radius = .2f;
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        float ratio = math.log(match * .01f) / math.log(r.CraftScrapMatch);
        var target = new MaterialVector(.3f, 0f, 0f, 0f, 0f, 0f);
        var weights = new MaterialVector(5f, 0f, 0f, 0f, 0f, 0f);
        CraftOutcome outcome = Alone(target, weights, Radius, new MaterialVector(.3f + Radius * math.sqrt(ratio), 1f, 1f, 1f, 1f, 1f));

        Assert.AreEqual(match, outcome.Match);
        Assert.AreEqual(expected, CraftLaw.ClassOf(outcome.Match, in r));
        Assert.AreEqual(flaw, outcome.Flaw);
        Assert.AreEqual(expected != CraftClass.Scrap, outcome.Made);
        Assert.AreEqual(flaw > 0, outcome.Quality.Defect > 0);
        Assert.IsTrue(ItemQuality.IsValid(outcome.Quality.Flaw, outcome.Quality.Defect));
    }

    [Test]
    public void TheMatchAtTheRadiusIsTheBorderOfScrap()
        => Assert.AreEqual(SimulationRules.Frame.CraftRoughFrom, CraftLaw.MatchOf(1f, in SimulationRules.Frame));

    [Test]
    public void TheDefectNamesTheAxisAndTheSign([Range(0, MaterialVector.Axes - 1)] int axis, [Values(-.25f, .25f)] float shift)
    {
        MaterialVector vector = All(.5f);
        vector[axis] += shift;
        CraftOutcome outcome = Alone(All(.5f), All(1f), .3f, vector);

        Assert.IsTrue(outcome.Made);
        Assert.Greater(outcome.Flaw, 0);
        Assert.AreEqual((MaterialAxis)axis, CraftLaw.AxisOf(outcome.Defect));
        Assert.AreEqual(shift > 0f, CraftLaw.IsExcess(outcome.Defect));
        Assert.AreEqual(shift, outcome.Error[axis], 1e-5f);
    }

    [Test]
    public void AnAxisWithoutWeightIsNeverTheDefect()
    {
        var weights = new MaterialVector(1f, 0f, 0f, 0f, 0f, 0f);
        CraftOutcome outcome = Alone(All(.5f), weights, .3f, new MaterialVector(.65f, 1f, 1f, 1f, 1f, 1f));
        Assert.AreEqual(MaterialAxis.Hardness, CraftLaw.AxisOf(outcome.Defect));
    }

    [Test]
    public void WhatIsNoMixIsRefusedWithoutANumberGoneWrong()
    {
        const int Plain = 20, Weightless = 21, Unknown = 999;
        _things.Thing(Plain, 1f);
        ObjectInfo weightless = _things.Material(Weightless, 1f, All(.5f));
        _things.Build();

        var six = CraftFixtures.Mix((1, 1), (2, 1), (3, 1), (4, 1), (5, 1), (6, 1));
        AssertRefused(CraftRefusal.BadMix, Evaluate(default));
        AssertRefused(CraftRefusal.BadMix, Evaluate(CraftFixtures.Mix((CraftFixtures.Branch, 1))));
        AssertRefused(CraftRefusal.BadMix, Evaluate(six));
        AssertRefused(CraftRefusal.BadMix, Evaluate(CraftFixtures.Mix((CraftFixtures.Branch, 5))));
        AssertRefused(CraftRefusal.BadMix, Evaluate(CraftFixtures.Mix((CraftFixtures.Branch, 3), (CraftFixtures.Branch, 2))));
        AssertRefused(CraftRefusal.NotMaterial, Evaluate(CraftFixtures.Mix((CraftFixtures.Branch, 1), (Unknown, 1))));
        AssertRefused(CraftRefusal.NotMaterial, Evaluate(CraftFixtures.Mix((CraftFixtures.Branch, 1), (Plain, 1))));

        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        var traits = new ObjectTraits[_things.Registry.IdCapacity];
        for (int id = 0; id < traits.Length; id++) traits[id] = ObjectTraits.Derive(_things.Registry.Get(id), in r);
        traits[weightless.Id].Weight = 0f;
        var catalog = new CraftCatalog(_things.Registry, traits, new CraftAttractor[0]);
        MaterialVector none = default;
        CraftMix empty = CraftFixtures.Mix((Weightless, 2)), plain = CraftFixtures.Mix((CraftFixtures.Branch, 2));
        AssertRefused(CraftRefusal.NotMaterial, CraftLaw.Evaluate(in empty, in none, catalog, in r));
        AssertRefused(CraftRefusal.Off, CraftLaw.Evaluate(in plain, in none, catalog, in r));
        AssertRefused(CraftRefusal.Off, CraftLaw.Evaluate(in plain, in none, null, in r));
    }

    private static void AssertRefused(CraftRefusal expected, CraftOutcome outcome)
    {
        Assert.AreEqual(expected, outcome.Refusal);
        Assert.IsFalse(outcome.Made);
        Assert.AreEqual(0, outcome.ResultId);
        Assert.IsTrue(outcome.Error.IsFinite);
    }

    [Test]
    public void AThingNeverHoldsMoreThanWhatWentIntoIt()
    {
        CraftCatalog catalog = _things.Catalog;
        int made = 0;
        for (int a = CraftFixtures.Branch; a <= CraftFixtures.Bolete; a++)
            for (int b = a; b <= CraftFixtures.Bolete; b++)
                for (int na = 1; na <= 4; na++)
                    for (int nb = a == b ? 0 : 1; nb <= (a == b ? 0 : 4); nb++)
                        for (int warm = 0; warm < 2; warm++)
                        {
                            var mix = new CraftMix();
                            mix.Add(a, na);
                            if (nb > 0) mix.Add(b, nb);
                            CraftOutcome outcome = Evaluate(mix, Hearth(warm));
                            if (!outcome.Made) continue;
                            made++;
                            CraftCatalog.Attractor recipe = catalog.At(outcome.Number);
                            const float Slack = 1e-3f;
                            Assert.LessOrEqual(outcome.Units * recipe.UnitWeight, na * catalog.WeightOf(a) + nb * catalog.WeightOf(b) + Slack);
                            Assert.LessOrEqual(outcome.Units * recipe.Heat, na * catalog.HeatOf(a) + nb * catalog.HeatOf(b) + Slack);
                            Assert.LessOrEqual(outcome.Units * recipe.Nutrition, na * catalog.NutritionOf(a) + nb * catalog.NutritionOf(b) + Slack);
                        }
        Assert.Greater(made, 0);
    }

    [Test]
    public void AHearthDrivesTheFrostAway()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        Assert.AreEqual(0f, CraftLaw.AmbientStrength(CraftAmbient.None, 100f, 1f, in r));
        Assert.AreEqual(0f, CraftLaw.AmbientStrength(CraftAmbient.Hearth, 0f, 1f, in r));
        Assert.AreEqual(1f, CraftLaw.AmbientStrength(CraftAmbient.Hearth, r.CraftHearthFull * 2f, 0f, in r));
        Assert.AreEqual(1f, CraftLaw.AmbientStrength(CraftAmbient.Frost, 0f, 1f, in r));
        Assert.AreEqual(0f, CraftLaw.AmbientStrength(CraftAmbient.Frost, r.CraftHearthFull, 1f, in r));
    }

    [Test]
    [Category("Performance")]
    public void EvaluatingAllocatesNothing()
    {
        CraftMix mix = CraftFixtures.Mix((CraftFixtures.Resin, 1), (CraftFixtures.Branch, 2), (CraftFixtures.Bark, 3));
        MaterialVector ambient = Hearth(.5f);
        CraftCatalog catalog = _things.Catalog;
        AllocationAssert.Zero(() => CraftLaw.Evaluate(in mix, in ambient, catalog, in SimulationRules.Frame), 1000, "CraftLaw.Evaluate");
    }
}
