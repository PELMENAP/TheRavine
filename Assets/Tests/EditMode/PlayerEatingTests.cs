using System.Reflection;
using NUnit.Framework;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Inventory;

public class PlayerEatingTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private SimulationRules _rules;
    private ObjectInfo _mushroom;
    private ObjectInfo _toadstool;
    private ObjectInfo _carcass;
    private ObjectInfo _stone;
    private DigestionComponent _digestion;
    private PlayerBody _body;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _mushroom = MakeInfo(1, "mushroom", true, FoodKind.Plant, true);
        _toadstool = MakeInfo(2, "toadstool", true, FoodKind.Toxic, true);
        _carcass = MakeInfo(3, "carcass", true, FoodKind.Meat, true);
        _stone = MakeInfo(4, "stone", false, FoodKind.Plant, true);

        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var mortality = new MortalityComponent(stats);
        _body = new PlayerBody();
        var genes = GeneticParameters.Default;
        genes.SatedFill = 0.5f;
        _body.Configure(in genes, 0f, 0u, stats, mortality, null, SimulationRules.Active);
        _digestion = new DigestionComponent();
        _digestion.Configure(100f);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (ObjectInfo info in new[] { _mushroom, _toadstool, _carcass, _stone })
        {
            if (info.InventoryItemInfo != null) Object.DestroyImmediate(info.InventoryItemInfo);
            Object.DestroyImmediate(info);
        }
        TestRules.Release(_rules);
    }

    private static ObjectInfo MakeInfo(ushort id, string name, bool food, FoodKind kind, bool withItem)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        typeof(ObjectInfo).GetField("id", Flags).SetValue(info, id);
        typeof(ObjectInfo).GetField("isFood", Flags).SetValue(info, food);
        typeof(ObjectInfo).GetField("foodKind", Flags).SetValue(info, kind);
        if (!withItem) return info;
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        typeof(InventoryItemInfo).GetField("_id", Flags).SetValue(item, name);
        typeof(ObjectInfo).GetField("inventoryItemInfo", Flags).SetValue(info, item);
        return info;
    }

    private static PlayerItemLedger Stock(ObjectInfo info, int count)
    {
        var ledger = new PlayerItemLedger();
        if (count > 0) ledger.Credit(info.InventoryItemInfo, count);
        return ledger;
    }

    [Test]
    public void OnlyPlantAndToxicFoodWithAnItemIsEdible()
    {
        Assert.IsTrue(PlayerEating.IsEdible(_mushroom));
        Assert.IsTrue(PlayerEating.IsEdible(_toadstool));
        Assert.IsFalse(PlayerEating.IsEdible(_carcass));
        Assert.IsFalse(PlayerEating.IsEdible(null));

        var noItem = MakeInfo(9, "x", true, FoodKind.Plant, false);
        Assert.IsFalse(PlayerEating.IsEdible(noItem));
        Object.DestroyImmediate(noItem);

        var large = MakeInfo(8, "y", true, FoodKind.Large, true);
        Assert.IsFalse(PlayerEating.IsEdible(large));
        Object.DestroyImmediate(large.InventoryItemInfo);
        Object.DestroyImmediate(large);
    }

    [Test]
    public void EatingPlantFillsTheStomachAndDebitsOneItem()
    {
        var ledger = Stock(_mushroom, 3);
        ref readonly var r = ref SimulationRules.Frame;
        float expected = r.EatEnergyFood * _body.EatYield(FoodKind.Plant, in r);

        EatResult result = PlayerEating.Try(_body, _digestion, _mushroom, ledger, in r, out float taken, out float damage);

        Assert.AreEqual(EatResult.Ok, result);
        Assert.AreEqual(expected, taken, 1e-4f);
        Assert.AreEqual(expected, _digestion.Stomach, 1e-4f);
        Assert.AreEqual(0f, damage);
        Assert.AreEqual(2, ledger.Count(_mushroom.InventoryItemInfo));
    }

    [Test]
    public void ToxicFoodGivesLessAndHurts()
    {
        var ledger = Stock(_toadstool, 1);
        ref readonly var r = ref SimulationRules.Frame;
        float expected = r.EatEnergyFood * r.ToxicNutritionMul * _body.EatYield(FoodKind.Toxic, in r);

        EatResult result = PlayerEating.Try(_body, _digestion, _toadstool, ledger, in r, out float taken, out float damage);

        Assert.AreEqual(EatResult.Ok, result);
        Assert.AreEqual(expected, taken, 1e-4f);
        Assert.AreEqual(r.ToxicDamage, damage);
        Assert.AreEqual(0, ledger.Count(_toadstool.InventoryItemInfo));
    }

    [Test]
    public void TheHostWithoutALedgerEatsToo()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(EatResult.Ok, PlayerEating.Try(_body, _digestion, _mushroom, null, in r, out float taken, out _));
        Assert.Greater(taken, 0f);
    }

    [Test]
    public void ASatedBodyRefusesAndKeepsTheItem()
    {
        ref readonly var r = ref SimulationRules.Frame;
        _digestion.Ingest(60f);
        var ledger = Stock(_mushroom, 2);

        EatResult result = PlayerEating.Try(_body, _digestion, _mushroom, ledger, in r, out float taken, out float damage);

        Assert.AreEqual(EatResult.Full, result);
        Assert.AreEqual(0f, taken);
        Assert.AreEqual(0f, damage);
        Assert.AreEqual(60f, _digestion.Stomach, 1e-4f);
        Assert.AreEqual(2, ledger.Count(_mushroom.InventoryItemInfo));
    }

    [Test]
    public void AnItemTheLedgerDoesNotHoldIsRefused()
    {
        ref readonly var r = ref SimulationRules.Frame;
        EatResult result = PlayerEating.Try(_body, _digestion, _mushroom, Stock(_mushroom, 0), in r, out float taken, out _);

        Assert.AreEqual(EatResult.NoStock, result);
        Assert.AreEqual(0f, taken);
        Assert.AreEqual(0f, _digestion.Stomach);
    }

    [Test]
    public void SomethingThatIsNotFoodIsRefused()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(EatResult.NotFood, PlayerEating.Try(_body, _digestion, _carcass, Stock(_carcass, 1), in r, out _, out _));
        Assert.AreEqual(EatResult.NotFood, PlayerEating.Try(_body, _digestion, null, null, in r, out _, out _));
        Assert.AreEqual(EatResult.NotFood, PlayerEating.Try(_body, _digestion, _stone, Stock(_stone, 1), in r, out _, out _));
        Assert.AreEqual(0f, _digestion.Stomach);
    }

    [Test]
    public void NoBodyOrNoStomachIsNotReady()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(EatResult.Dead, PlayerEating.Try(null, _digestion, _mushroom, null, in r, out _, out _));
        Assert.AreEqual(EatResult.NotReady, PlayerEating.Try(_body, null, _mushroom, null, in r, out _, out _));
    }

    [Test]
    public void OnlyAnAcceptedEatTakesTheItemFromTheMirror()
    {
        Assert.AreEqual(1, InventoryMirror.EatUnits((byte)EatResult.Ok));
        foreach (EatResult result in System.Enum.GetValues(typeof(EatResult)))
            if (result != EatResult.Ok) Assert.AreEqual(0, InventoryMirror.EatUnits((byte)result), result.ToString());
    }

    [Test]
    public void EachRefusalHasAMessage()
    {
        Assert.AreEqual(HudText.NotHungry, HudText.EatRefusal((byte)EatResult.Full));
        Assert.AreEqual(HudText.NotEdible, HudText.EatRefusal((byte)EatResult.NotFood));
        Assert.AreEqual(HudText.CannotEat, HudText.EatRefusal((byte)EatResult.NoStock));
        Assert.AreEqual(HudText.CannotEat, HudText.EatRefusal((byte)EatResult.Dead));
        Assert.AreEqual(HudText.CannotEat, HudText.EatRefusal(200));
    }
}
