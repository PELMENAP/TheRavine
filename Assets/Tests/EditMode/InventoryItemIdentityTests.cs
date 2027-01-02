using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using TheRavine.Inventory;

[Category("Core")]
public class InventoryItemIdentityTests
{
    private InventoryItemInfo _birch, _aspen;

    [SetUp]
    public void SetUp()
    {
        _birch = Make("BirchBolete");
        _aspen = Make("AspenBolete");
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_birch);
        Object.DestroyImmediate(_aspen);
    }

    private static InventoryItemInfo Make(string id)
    {
        var info = ScriptableObject.CreateInstance<InventoryItemInfo>();
        var so = new SerializedObject(info);
        so.FindProperty("_id").stringValue = id;
        so.FindProperty("_maxItemsInInventorySlot").intValue = 10;
        so.ApplyModifiedPropertiesWithoutUndo();
        return info;
    }

    private static IInventoryItem Item(InventoryItemInfo info, int amount)
    {
        var item = new DefaultItem(info);
        item.state.amount = amount;
        return item;
    }

    [Test]
    public void DefaultItemsWithDifferentIdsDoNotStack()
    {
        var model = new InventoryModel(2);
        Assert.IsTrue(model.TryToAdd(Item(_birch, 3)));
        Assert.IsTrue(model.TryToAdd(Item(_aspen, 2)));
        Assert.AreEqual("BirchBolete", model.Slots[0].itemId);
        Assert.AreEqual("AspenBolete", model.Slots[1].itemId);
        Assert.AreEqual(3, model.GetItemAmount("BirchBolete"));
        Assert.AreEqual(2, model.GetItemAmount("AspenBolete"));
    }

    [Test]
    public void PendingPickupsShareEmptySlotsAndKeepPartialStacksAvailable()
    {
        using var inventory = new EventDrivenInventoryProxy(2);
        Assert.IsTrue(inventory.TryToAdd(this, Item(_birch, 8)));
        var pending = new PickUpReservation();
        Assert.IsTrue(pending.TryReserve(_aspen, 1, inventory.FreeRoomFor(_aspen)));
        Assert.AreEqual(2, pending.Available(_birch, inventory));
        Assert.IsTrue(pending.TryReserve(_birch, 2, inventory.FreeRoomFor(_birch)));
        Assert.AreEqual(0, pending.Available(_birch, inventory));
        Assert.AreEqual(9, pending.Available(_aspen, inventory));
        pending.Release(_aspen, 1);
        Assert.AreEqual(10, pending.Available(_birch, inventory));
        Assert.IsFalse(pending.TryReserve(_birch, int.MaxValue, int.MaxValue));
    }

    [Test]
    public void ReplacedSlotsCannotMoveOrConsumeItemsInNewLayout()
    {
        var model = new InventoryModel(2);
        Assert.IsTrue(model.TryToAdd(Item(_birch, 5)));
        var old = model.Slots[0];
        model.ReplaceSlots(new System.Collections.Generic.List<InventorySlot> { new(), new() });
        Assert.IsTrue(model.TryToAdd(Item(_aspen, 4)));
        Assert.IsFalse(model.TransitFromSlotToSlot(old, model.Slots[1]));
        Assert.IsFalse(model.TransitFromSlotToSlot(model.Slots[0], old));
        Assert.IsFalse(model.TryToAddSlot(old, Item(_birch, 2)));
        Assert.IsFalse(model.TrySplit(old, 1, out _));
        Assert.IsFalse(model.ConsumeFromSlot(old, 5));
        Assert.AreEqual(5, old.amount);
        Assert.AreEqual(4, model.GetItemAmount(_aspen.id));
        Assert.AreEqual(1, model.FreeSlots);
    }

    [Test]
    public void RefusedOverflowDoesNotPartiallyFillOrPublish()
    {
        using var inventory = new EventDrivenInventoryProxy(1);
        Assert.IsTrue(inventory.TryToAdd(this, Item(_birch, 8)));
        int updates = 0;
        inventory.OnInventoryStateChangedEvent += _ => updates++;
        Assert.IsFalse(inventory.TryToAddSlot(this, inventory.Slots[0], Item(_birch, 3)));
        Assert.AreEqual(8, inventory.Slots[0].amount);
        Assert.AreEqual(0, updates);
    }

    [Test]
    public void GatheringReservesMaximumYieldWhileMiningUsesTheSourceStack()
    {
        var source = ScriptableObject.CreateInstance<ObjectInfo>();
        var product = ScriptableObject.CreateInstance<ObjectInfo>();
        try
        {
            source.ConfigurePlacementForTests(_birch);
            product.ConfigurePlacementForTests(_aspen);
            source.EditorAssignGather(product, 3);
            Assert.AreSame(_aspen, source.PickupStack(2, 1.5f, false, out int gathered));
            Assert.AreEqual(5, gathered);
            Assert.AreSame(_birch, source.PickupStack(2, 1.5f, true, out int mined));
            Assert.AreEqual(2, mined);
        }
        finally
        {
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(product);
        }
    }

    [Test]
    public void SameIdStacks()
    {
        var model = new InventoryModel(2);
        Assert.IsTrue(model.TryToAdd(Item(_birch, 3)));
        Assert.IsTrue(model.TryToAdd(Item(_birch, 4)));
        Assert.AreEqual(7, model.Slots[0].amount);
        Assert.IsTrue(model.Slots[1].isEmpty);
    }

    [Test]
    public void FullSlotRejectsOtherId()
    {
        var model = new InventoryModel(1);
        Assert.IsTrue(model.TryToAdd(Item(_birch, 3)));
        Assert.IsFalse(model.TryToAdd(Item(_aspen, 1)));
    }

    [Test]
    public void HasItemOfNullIdIsFalseWithEmptySlots()
    {
        var model = new InventoryModel(2);
        Assert.IsFalse(model.HasItem((string)null));
    }

    [Test]
    public void RemoveById()
    {
        var model = new InventoryModel(2);
        model.TryToAdd(Item(_birch, 3));
        model.TryToAdd(Item(_aspen, 2));
        Assert.IsTrue(model.Remove("BirchBolete", 3));
        Assert.IsFalse(model.HasItem("BirchBolete"));
        Assert.IsTrue(model.HasItem("AspenBolete"));
    }

    [Test]
    public void AddPrefersHotbarSlotsOverBagSlots()
    {
        var model = new InventoryModel(new[] { SlotKind.Bag, SlotKind.Bag, SlotKind.Hotbar, SlotKind.Hotbar });

        Assert.IsTrue(model.TryToAdd(Item(_birch, 4)));
        Assert.IsTrue(model.Slots[0].isEmpty);
        Assert.AreEqual(4, model.Slots[2].amount);

        // With partial stacks in both bag and hotbar, hotbar fills first.
        Assert.IsTrue(model.TryToAddSlot(model.Slots[0], Item(_birch, 3)));
        Assert.IsTrue(model.TryToAdd(Item(_birch, 7)));
        Assert.AreEqual(10, model.Slots[2].amount);
        Assert.AreEqual(4, model.Slots[0].amount);

        // When hotbar slots are occupied, new items fall back to bag.
        Assert.IsTrue(model.TryToAdd(Item(_aspen, 5)));
        Assert.AreEqual("AspenBolete", model.Slots[3].itemId);
        Assert.IsTrue(model.TryToAdd(Item(_aspen, 8)));
        Assert.AreEqual(10, model.Slots[3].amount);
        Assert.AreEqual("AspenBolete", model.Slots[1].itemId);
        Assert.AreEqual(3, model.Slots[1].amount);
    }
}
