using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;

[Category("Core")]
public class HeldFlameTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private SimulationRules _rules;
    private ObjectInfo _ember;
    private ObjectInfo _stone;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _ember = MakeInfo(5, "ember", true);
        _stone = MakeInfo(6, "stone", false);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_ember.InventoryItemInfo);
        Object.DestroyImmediate(_ember);
        Object.DestroyImmediate(_stone.InventoryItemInfo);
        Object.DestroyImmediate(_stone);
        TestRules.Release(_rules);
    }

    private static ObjectInfo MakeInfo(ushort id, string name, bool flame)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        typeof(InventoryItemInfo).GetField("_id", Flags).SetValue(item, name);
        typeof(ObjectInfo).GetField("id", Flags).SetValue(info, id);
        typeof(ObjectInfo).GetField("inventoryItemInfo", Flags).SetValue(info, item);
        typeof(ObjectInfo).GetField("emitsWhenHeld", Flags).SetValue(info, flame);
        return info;
    }

    private static PlayerItemLedger Stock(ObjectInfo info, int count)
    {
        var ledger = new PlayerItemLedger();
        if (count > 0) ledger.Credit(info.InventoryItemInfo, count);
        return ledger;
    }

    [Test]
    public void AFlameItemInStockIsAccepted()
    {
        Assert.AreEqual(HeldFlameResult.Ok, HeldFlame.Validate(_ember, Stock(_ember, 1)));
    }

    [Test]
    public void TheHostWithoutALedgerIsAccepted()
    {
        Assert.AreEqual(HeldFlameResult.Ok, HeldFlame.Validate(_ember, null));
    }

    [Test]
    public void AnItemWithoutAUseOrAnUnknownObjectIsRefused()
    {
        Assert.AreEqual(HeldFlameResult.NoUse, HeldFlame.Validate(_stone, Stock(_stone, 1)));
        Assert.AreEqual(HeldFlameResult.NoUse, HeldFlame.Validate(null, Stock(_ember, 1)));
    }

    [Test]
    public void AFlameTheLedgerDoesNotHoldIsRefused()
    {
        Assert.AreEqual(HeldFlameResult.NoStock, HeldFlame.Validate(_ember, Stock(_ember, 0)));
        var other = Stock(_stone, 3);
        Assert.AreEqual(HeldFlameResult.NoStock, HeldFlame.Validate(_ember, other));
    }

    [Test]
    public void AWeaponIsAcceptedInTheQualityTheLedgerHolds()
    {
        var rough = new ItemQuality(40, 1);
        CraftFixtures.Hold(_stone, 1.5f, 40f, 0f);
        PlayerItemLedger ledger = Stock(_stone, 0);
        ledger.Credit(_stone.InventoryItemInfo, 1, rough);
        Assert.AreEqual(HeldFlameResult.Ok, HeldFlame.Validate(_stone, ledger, rough));
        Assert.AreEqual(HeldFlameResult.NoStock, HeldFlame.Validate(_stone, ledger));
        Assert.AreNotEqual(HeldFlame.KeyOf(6, rough), HeldFlame.KeyOf(6, ItemQuality.Sound));
        Assert.AreEqual(6, HeldFlame.KeyOf(6, ItemQuality.Sound));
        Assert.Greater(HeldFlame.KeyOf(ushort.MaxValue, new ItemQuality(ItemQuality.MaxFlaw, ItemQuality.MaxDefect)), 0);
    }

    [Test]
    public void ARequestIsSentOnlyWhenTheWantedObjectDiffersAndTheCooldownPassed()
    {
        Assert.IsFalse(HeldFlame.NeedsRequest(-1, HeldFlame.None, 10.0, 0.0));
        Assert.IsFalse(HeldFlame.NeedsRequest(5, 5, 10.0, 0.0));
        Assert.IsTrue(HeldFlame.NeedsRequest(5, HeldFlame.None, 10.0, 0.0));
        Assert.IsTrue(HeldFlame.NeedsRequest(-1, 5, 10.0, 0.0));
        Assert.IsTrue(HeldFlame.NeedsRequest(6, 5, 10.0, 10.0));
        Assert.IsFalse(HeldFlame.NeedsRequest(5, HeldFlame.None, 10.0, 10.5));
    }

    [Test]
    public void HeldHeatIsAddedToTheFieldAndBookedAsASourceInTheLedger()
    {
        var warmth = new WarmthField(4f, 64);
        var ledger = new EnergyLedger();
        var at = new float2(3f, 7f);

        float heat = CreatureCore.EmitHeld(warmth, ledger, at, 0.5f, 0.25f);

        Assert.AreEqual(0.125f, heat, 1e-6f);
        Assert.AreEqual(0.125f, warmth.Total, 1e-6f);
        Assert.AreEqual(0.125f, warmth.Read(warmth.Index(at)), 1e-6f);
        Assert.AreEqual(0.125f, ledger.Flows.FuelHeat, 1e-6f);
        Assert.AreEqual(ledger.Flows.FuelHeat, ledger.Flows.WarmthEmit, 1e-6f);
        Assert.AreEqual(ledger.Flows.WarmthEmit, ledger.Flows.Inflow, 1e-6f);
    }

    [Test]
    public void HeldHeatIgnoresNoRateNoTimeAndBadValues()
    {
        var warmth = new WarmthField(4f, 64);
        var ledger = new EnergyLedger();
        var at = float2.zero;

        Assert.AreEqual(0f, CreatureCore.EmitHeld(warmth, ledger, at, 0f, 1f));
        Assert.AreEqual(0f, CreatureCore.EmitHeld(warmth, ledger, at, 0.5f, 0f));
        Assert.AreEqual(0f, CreatureCore.EmitHeld(warmth, ledger, at, 0.5f, -1f));
        Assert.AreEqual(0f, CreatureCore.EmitHeld(warmth, ledger, at, float.NaN, 1f));
        Assert.AreEqual(0f, CreatureCore.EmitHeld(warmth, ledger, at, float.PositiveInfinity, 1f));
        Assert.AreEqual(0f, CreatureCore.EmitHeld(null, ledger, at, 0.5f, 1f));
        Assert.AreEqual(0f, warmth.Total);
        Assert.AreEqual(0f, ledger.Flows.FuelHeat);
    }

    [Test]
    public void HeldHeatWithoutALedgerStillWarms()
    {
        var warmth = new WarmthField(4f, 64);
        Assert.AreEqual(0.5f, CreatureCore.EmitHeld(warmth, null, float2.zero, 0.5f, 1f), 1e-6f);
        Assert.AreEqual(0.5f, warmth.Total, 1e-6f);
    }

    [Test]
    public void TheDefaultRuleGivesAPositiveFiniteHeat()
    {
        float heat = SimulationRules.Frame.HeldFlameHeatPerSecond;
        Assert.IsTrue(heat > 0f && math.isfinite(heat));
    }
}
