using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Inventory;
using UnityEngine;

[Category("Regression")]
public class InventoryMirrorTests
{
    [Test]
    public void SameItemSpendsFromSelectedSlotThenCraftGridBeforeOtherStacks()
    {
        var proxy = new EventDrivenInventoryProxy(new[] { SlotKind.Craft, SlotKind.Hotbar, SlotKind.Bag });
        foreach (var slot in proxy.Slots)
        {
            var item = new DefaultItem(_wall);
            item.state.amount = 3;
            slot.SetItem(item);
        }

        Assert.AreEqual(1, InventoryMirror.Consume(proxy, this, _wall.id, 1, ItemQuality.Sound, preferred: 1));
        Assert.AreEqual(2, proxy.Slots[1].amount);
        Assert.AreEqual(2, InventoryMirror.Consume(proxy, this, _wall.id, 2, ItemQuality.Sound, craftFirst: true));
        Assert.AreEqual(1, proxy.Slots[0].amount);
        Assert.AreEqual(3, proxy.Slots[2].amount);
    }

    private const int Wall = 1;
    private const int Roof = 2;

    private readonly List<InventoryItemInfo> _items = new();
    private InventoryItemInfo _wall;
    private InventoryItemInfo _roof;
    private BlueprintInfo _mixed;

    [SetUp]
    public void SetUp()
    {
        _wall = Item("wall");
        _roof = Item("roof");
        _mixed = BlueprintFixtures.MakeBlueprint(3, 16, 4,
            BlueprintFixtures.Cell(0, 0, 0, Wall),
            BlueprintFixtures.Cell(1, 0, 0, Wall),
            BlueprintFixtures.Cell(0, 1, 0, Wall),
            BlueprintFixtures.Cell(1, 1, 0, Wall),
            BlueprintFixtures.Cell(0, 0, 1, Roof));
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var item in _items) Object.DestroyImmediate(item);
        Object.DestroyImmediate(_mixed);
    }

    private InventoryItemInfo Item(string id)
    {
        var info = ScriptableObject.CreateInstance<InventoryItemInfo>();
        info.ConfigureForTests(id, 10);
        _items.Add(info);
        return info;
    }

    private static EventDrivenInventoryProxy Stocked(InventoryItemInfo info, int amount)
    {
        var proxy = new EventDrivenInventoryProxy(6);
        var item = new DefaultItem(info);
        item.state.amount = amount;
        Assert.IsTrue(proxy.TryToAdd(null, item));
        return proxy;
    }

    [Test]
    public void AMixedBlueprintNeedsTheRightCountPerObjectId()
    {
        var ids = new int[BlueprintInfo.CellCap];
        var counts = new int[BlueprintInfo.CellCap];
        int kinds = _mixed.Tally(_mixed.CellCount, ids, counts);
        Assert.AreEqual(2, kinds);
        Assert.AreEqual(Wall, ids[0]);
        Assert.AreEqual(4, counts[0]);
        Assert.AreEqual(Roof, ids[1]);
        Assert.AreEqual(1, counts[1]);
    }

    [Test]
    public void ABlueprintPrefixCountsOnlyItsCells()
    {
        var ids = new int[BlueprintInfo.CellCap];
        var counts = new int[BlueprintInfo.CellCap];
        int kinds = _mixed.Tally(2, ids, counts);
        Assert.AreEqual(1, kinds);
        Assert.AreEqual(Wall, ids[0]);
        Assert.AreEqual(2, counts[0]);

        kinds = _mixed.Tally(5, ids, counts);
        Assert.AreEqual(2, kinds);
        Assert.AreEqual(1, counts[1]);
    }

    [TestCase(0)]
    [TestCase(-3)]
    public void ZeroOrNegativePlacedCountsNothing(int placed)
    {
        var ids = new int[BlueprintInfo.CellCap];
        var counts = new int[BlueprintInfo.CellCap];
        Assert.AreEqual(0, _mixed.Tally(placed, ids, counts));
    }

    [Test]
    public void MorePlacedThanCellsIsClampedToTheBlueprint()
    {
        var ids = new int[BlueprintInfo.CellCap];
        var counts = new int[BlueprintInfo.CellCap];
        int kinds = _mixed.Tally(99, ids, counts);
        Assert.AreEqual(2, kinds);
        Assert.AreEqual(4, counts[0]);
        Assert.AreEqual(1, counts[1]);
    }

    [Test]
    public void OnlyTheOkDepositConsumes()
    {
        Assert.AreEqual(1, InventoryMirror.DepositUnits((byte)FuelDepositResult.Ok));
        foreach (FuelDepositResult result in System.Enum.GetValues(typeof(FuelDepositResult)))
            if (result != FuelDepositResult.Ok)
                Assert.AreEqual(0, InventoryMirror.DepositUnits((byte)result), result.ToString());
    }

    [Test]
    public void ConsumeTakesWhatItCanAndReportsIt()
    {
        var proxy = Stocked(_wall, 5);
        Assert.AreEqual(2, InventoryMirror.Consume(proxy, this, "wall", 2));
        Assert.AreEqual(3, proxy.GetItemAmount("wall"));
        Assert.AreEqual(3, InventoryMirror.Consume(proxy, this, "wall", 10));
        Assert.AreEqual(0, proxy.GetItemAmount("wall"));
        Assert.AreEqual(0, InventoryMirror.Consume(proxy, this, "wall", 1));
        Assert.AreEqual(0, InventoryMirror.Consume(proxy, this, "missing", 1));
        Assert.AreEqual(0, InventoryMirror.Consume(proxy, this, null, 1));
        Assert.AreEqual(0, InventoryMirror.Consume(proxy, this, "wall", 0));
    }

    [Test]
    public void APlacedPrefixConsumesOnlyThePlacedMaterials()
    {
        var proxy = Stocked(_wall, 8);
        var roofs = new DefaultItem(_roof);
        roofs.state.amount = 8;
        Assert.IsTrue(proxy.TryToAdd(null, roofs));

        var ids = new int[BlueprintInfo.CellCap];
        var counts = new int[BlueprintInfo.CellCap];
        int kinds = _mixed.Tally(3, ids, counts);
        for (int i = 0; i < kinds; i++)
            InventoryMirror.Consume(proxy, this, ids[i] == Wall ? "wall" : "roof", counts[i]);

        Assert.AreEqual(5, proxy.GetItemAmount("wall"));
        Assert.AreEqual(8, proxy.GetItemAmount("roof"));
    }

    [Test]
    public void AZeroPlacedResultLeavesTheInventoryAlone()
    {
        var proxy = Stocked(_wall, 8);
        int changes = 0;
        proxy.OnInventoryStateChangedEvent += _ => changes++;
        var ids = new int[BlueprintInfo.CellCap];
        var counts = new int[BlueprintInfo.CellCap];
        int kinds = _mixed.Tally(0, ids, counts);
        for (int i = 0; i < kinds; i++) InventoryMirror.Consume(proxy, this, "wall", counts[i]);
        Assert.AreEqual(8, proxy.GetItemAmount("wall"));
        Assert.AreEqual(0, changes);
    }

    [Test]
    public void ConsumeNotifiesOnce()
    {
        var proxy = Stocked(_wall, 8);
        int changes = 0;
        proxy.OnInventoryStateChangedEvent += _ => changes++;
        InventoryMirror.Consume(proxy, this, "wall", 3);
        Assert.AreEqual(1, changes);
    }

    [Test]
    public void AReservationStopsASecondSendOfTheSameStock()
    {
        var reservation = new SpendReservation();
        Assert.IsTrue(reservation.Fits("wall", 1, 1));
        reservation.Reserve("wall", 1);
        Assert.IsFalse(reservation.Fits("wall", 1, 1));
        reservation.Release("wall", 1);
        Assert.IsTrue(reservation.Fits("wall", 1, 1));
        Assert.AreEqual(0, reservation.Reserved("wall"));
    }

    [Test]
    public void AReservationRefusesWhatTheInventoryDoesNotHold()
    {
        var reservation = new SpendReservation();
        Assert.IsFalse(reservation.Fits("wall", 5, 4));
        Assert.IsFalse(reservation.Fits(null, 1, 4));
        Assert.IsFalse(reservation.Fits("wall", 0, 4));
        reservation.Reserve("wall", 3);
        Assert.IsTrue(reservation.Fits("wall", 1, 4));
        Assert.IsFalse(reservation.Fits("wall", 2, 4));
        reservation.Clear();
        Assert.IsTrue(reservation.Fits("wall", 4, 4));
    }
}
