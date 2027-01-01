using System;
using System.Globalization;
using UnityEngine.UIElements;
using NUnit.Framework;
using TheRavine.Inventory;
using TheRavine.InventoryElements;
using UnityEngine;

[Category("Core")]
public class CraftViewTests : RussianUiTests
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

    private static RecipeMemory Knowing(params int[] numbers)
    {
        var known = new RecipeMemory();
        foreach (int number in numbers) known.Learn(number);
        return known;
    }

    private static CraftMix Normalised(params (int id, int units)[] parts)
    {
        Assert.IsTrue(CraftFixtures.Mix(parts).TryNormalise(1, 4, out CraftMix mix));
        return mix;
    }

    private CraftReading Read(CraftMix mix, RecipeMemory known, MaterialVector shift = default, CraftRefusal lack = CraftRefusal.None)
        => CraftView.Read(lack, in mix, in shift, _things.Catalog, known, in SimulationRules.Frame);

    private CraftOutcome Evaluate(CraftMix mix, MaterialVector shift = default)
        => CraftLaw.Evaluate(in mix, in shift, _things.Catalog, in SimulationRules.Frame);

    private static CraftMix BlockMix => Normalised((CraftFixtures.Rock, 2), (CraftFixtures.Bark, 1));

    [Test]
    public void CompositionFollowsTheMixWithoutAnExtraClick()
    {
        var root = new VisualElement();
        var panel = CraftPanel.Create(() => { }, _ => { }, root);
        try
        {
            var axes = root.Q(className: "craft-axes");
            Assert.AreEqual(DisplayStyle.None, axes.style.display.value);
            var mix = Read(BlockMix, Knowing());
            panel.SetReading(in mix, _things.Catalog, CraftRefusal.None, null);
            Assert.AreEqual(DisplayStyle.Flex, axes.style.display.value);
            var empty = Read(default, Knowing());
            panel.SetReading(in empty, _things.Catalog, CraftRefusal.None, null);
            Assert.AreEqual(DisplayStyle.None, axes.style.display.value);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(panel.gameObject);
        }
    }

    [Test]
    public void AMixIsNormalisedIntoItself()
    {
        CraftMix mix = CraftFixtures.Mix((CraftFixtures.Bark, 1), (CraftFixtures.Rock, 2));
        Assert.IsTrue(mix.TryNormalise(2, 4, out mix));
        Assert.AreEqual(2, mix.Count);
        Assert.AreEqual(CraftFixtures.Rock, mix.IdAt(0));
        Assert.AreEqual(3, mix.TotalUnits);
    }

    [Test]
    public void AnAxisNoRecipeWeighsIsHidden()
    {
        for (int i = 0; i < MaterialVector.Axes; i++)
            Assert.AreEqual(i != (int)MaterialAxis.Conductivity, _things.Catalog.Weighs(i), CraftView.AxisName(i));

        _things.Attractor(9, _things.Thing(30, 1f), new MaterialVector(0f, 0f, 0f, 1f, 0f, 0f), new MaterialVector(1f, 0f, 0f, 1f, 0f, 0f), .1f, 1f, 1);
        _things.Build();
        Assert.IsTrue(_things.Catalog.Weighs((int)MaterialAxis.Conductivity));
    }

    [Test]
    public void AnUnknownRecipeShowsNeitherTargetNorMatch()
    {
        CraftReading reading = Read(BlockMix, Knowing(0, 1));
        Assert.IsTrue(reading.HasMix);
        Assert.IsFalse(reading.Known);
        Assert.AreEqual(0, reading.Expected.Match);
        for (int i = 0; i < MaterialVector.Axes; i++) Assert.AreEqual(CraftView.NoTarget, CraftView.TargetOf(in reading, _things.Catalog, i));
    }

    [Test]
    public void AKnownRecipeShowsItsTargetOnTheAxesItWeighs()
    {
        CraftReading reading = Read(BlockMix, Knowing(2));
        Assert.IsTrue(reading.Known);
        Assert.AreEqual(Evaluate(BlockMix).Match, reading.Expected.Match);
        Assert.AreEqual(84, CraftView.TargetOf(in reading, _things.Catalog, (int)MaterialAxis.Hardness));
        Assert.AreEqual(CraftView.NoTarget, CraftView.TargetOf(in reading, _things.Catalog, (int)MaterialAxis.Conductivity));
    }

    [Test]
    public void OneUnitShowsItsVectorAndNoExpectation()
    {
        CraftReading reading = Read(Normalised((CraftFixtures.Rock, 1)), Knowing(0, 1, 2), default, CraftRefusal.BadMix);
        Assert.IsTrue(reading.HasMix);
        Assert.AreEqual(.95f, reading.Mix.hardness, 1e-4f);
        Assert.IsFalse(reading.Known);
        Assert.AreEqual(CraftRefusal.BadMix, reading.Lack);

        reading = Read(default, Knowing(0, 1, 2));
        Assert.IsFalse(reading.HasMix);
        Assert.IsFalse(reading.Known);
    }

    [Test]
    public void TheChosenSurroundingsMoveTheBarsAsTheServerDoes()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var present = new CraftSurroundings(r.CraftHearthFull, 1f, in r);
        Assert.AreEqual(1f, present.Of(CraftAmbient.Hearth));
        Assert.AreEqual(0f, present.Of(CraftAmbient.Frost));
        Assert.AreEqual(0f, present.Of(CraftAmbient.None));

        CraftMix mix = Normalised((CraftFixtures.Branch, 1), (CraftFixtures.Resin, 1));
        MaterialVector shift = CraftLaw.ShiftOf(CraftAmbient.Hearth, present.Of(CraftAmbient.Hearth), in r);
        CraftReading plain = Read(mix, Knowing(0)), warm = Read(mix, Knowing(0), shift);
        Assert.AreEqual(plain.Mix.energy + r.CraftHearthShift.energy, warm.Mix.energy, 1e-4f);
        Assert.AreEqual(Evaluate(mix, shift).Match, warm.Expected.Match);
    }

    [Test]
    public void SurroundingsThatAreThereAtAllAreTold()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var faint = new CraftSurroundings(r.CraftHearthFull * 1e-4f, 0f, in r);
        Assert.Greater(faint.Of(CraftAmbient.Hearth), 0f);
        Assert.AreEqual(1, CraftView.StrengthPercent(faint.Of(CraftAmbient.Hearth)));
        Assert.AreEqual(0, CraftView.StrengthPercent(faint.Of(CraftAmbient.Frost)));
        Assert.AreEqual("Очаг 80 %", CraftView.AmbientText(CraftAmbient.Hearth, 80));
        Assert.AreEqual("Нет", CraftView.AmbientText(CraftAmbient.None, 0));
    }

    [Test]
    public void TheTextsNameTheAxisTheErrorAndWhatItDoes()
    {
        ref readonly var r = ref SimulationRules.Frame;
        byte loose = CraftLaw.DefectOf((int)MaterialAxis.Binding, false);
        var rough = new CraftOutcome { ResultId = CraftFixtures.Block, Units = 2, Match = 72, Flaw = 30, Defect = loose };
        rough.Error[(int)MaterialAxis.Binding] = -.38f;

        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            Assert.AreEqual("Связность \u22120.38 \u00B7 крошится", CraftView.Diagnosis(in rough, in r));
            Assert.AreEqual("0.45", CraftView.Value(45));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
        Assert.AreEqual("72 %", CraftView.Percent(rough.Match));
        Assert.AreEqual("Block x2", HudText.CraftHead(in rough, "Block", in r));
        Assert.AreEqual(string.Empty, CraftView.Back(in rough, 0, 3));
        Assert.AreEqual("Совпадение 70 % \u00B7 Связность \u2212 \u00B7 крошится", HudText.Quality(rough.Quality));
        Assert.AreEqual(string.Empty, HudText.Quality(ItemQuality.Sound));

        var scrap = new CraftOutcome { Match = 20, Defect = loose };
        Assert.AreEqual("Лом", HudText.CraftHead(in scrap, null, in r));
        Assert.AreEqual("Возврат 1 из 3", CraftView.Back(in scrap, 1, 3));
        Assert.AreEqual("Torch", CraftView.ExpectedName(in scrap, "Torch", in r));

        var little = new CraftOutcome { Match = 99, Defect = loose };
        Assert.AreEqual("Мало материала", HudText.CraftHead(in little, null, in r));
        Assert.AreEqual(string.Empty, CraftView.Diagnosis(in little, in r));
    }

    [Test]
    public void EachClassOfResultHasItsSound()
    {
        Assert.AreEqual(UISoundType.Confirm, CraftView.ToneOf(new CraftOutcome { Units = 1, Match = 97 }));
        Assert.AreEqual(UISoundType.Click, CraftView.ToneOf(new CraftOutcome { Units = 1, Match = 85, Flaw = 15, Defect = 1 }));
        Assert.AreEqual(UISoundType.Click, CraftView.ToneOf(new CraftOutcome { Units = 1, Match = 50, Flaw = 50, Defect = 1 }));
        Assert.AreEqual(UISoundType.Deny, CraftView.ToneOf(new CraftOutcome { Match = 20, Defect = 1 }));
        Assert.AreEqual(UISoundType.Deny, CraftView.ToneOf(CraftOutcome.Refuse(CraftRefusal.Tired)));
    }

    [Test]
    public void ASlotWritesNothingWhileTheQualityStays()
    {
        var root = new VisualElement();
        var item = new UIInventoryItem();
        item.Build(root);
        var icon = root.Q<Image>();
        var notch = root.Q(className: "inventory-notch");
        var flawed = new ItemQuality(30, 3);

        item.Mark(ItemQuality.Sound);
        Assert.AreEqual(DisplayStyle.None, notch.style.display.value);
        item.Mark(flawed);
        Assert.IsTrue(icon.ClassListContains("inventory-flawed"));
        Assert.AreEqual(DisplayStyle.Flex, notch.style.display.value);

        icon.RemoveFromClassList("inventory-flawed");
        notch.style.display = DisplayStyle.None;
        item.Mark(flawed);
        Assert.IsFalse(icon.ClassListContains("inventory-flawed"));
        Assert.AreEqual(DisplayStyle.None, notch.style.display.value);

        icon.AddToClassList("inventory-flawed");
        notch.style.display = DisplayStyle.Flex;
        item.Mark(ItemQuality.Sound);
        Assert.IsFalse(icon.ClassListContains("inventory-flawed"));
        Assert.AreEqual(DisplayStyle.None, notch.style.display.value);
    }
}
