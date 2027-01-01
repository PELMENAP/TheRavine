using System.Reflection;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Inventory;
using TheRavine.InventoryElements;

[Category("Core")]
public class PlayerItemLedgerTests
{
    private InventoryItemInfo _a, _b;

    [SetUp]
    public void SetUp()
    {
        _a = ScriptableObject.CreateInstance<InventoryItemInfo>();
        _b = ScriptableObject.CreateInstance<InventoryItemInfo>();
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_a);
        Object.DestroyImmediate(_b);
    }

    [Test]
    public void PlayerLedgerRoundTripsItemsAndRejectsInvalidRestore()
    {
        _a.ConfigureForTests("stone", 2);
        _b.ConfigureForTests("wood", 8);
        var source = new PlayerItemLedger();
        source.Credit(_a, 5);
        source.Credit(_b, 3);
        Assert.IsTrue(source.TryDebit(_a, 2));
        var snapshot = source.Capture();
        int stoneStacks = 0;
        foreach (var slot in snapshot)
            if (slot.title == "stone") { stoneStacks++; Assert.LessOrEqual(slot.amount, 2); }
        Assert.AreEqual(2, stoneStacks);
        var restored = new PlayerItemLedger();
        Assert.IsTrue(restored.Restore(snapshot));
        Assert.AreEqual(3, restored.Count(_a));
        Assert.AreEqual(3, restored.Count(_b));
        var recaptured = restored.Capture();
        foreach (var slot in recaptured)
            if (slot.title == "wood") Assert.AreEqual(8, slot.maxStack);
        Assert.IsFalse(restored.CanCredit(_a, PlayerProfileStore.MaxSlots * 2));
        Assert.AreEqual(3, restored.Count(_a));
        var bad = new[] { new SerializableInventorySlot { title = "stone", amount = -5, isEmpty = false } };
        Assert.IsFalse(restored.Restore(bad));
        Assert.AreEqual(3, restored.Count(_a));
        Assert.AreEqual(3, restored.Count(_b));
    }

    [Test]
    public void PlayerLedgerValidatesAndPreservesSplitStacksAndHotbar()
    {
        _a.ConfigureForTests("stone", 8);
        var ledger = new PlayerItemLedger();
        ledger.Credit(_a, 7);
        var kinds = new[] { SlotKind.Bag, SlotKind.Bag, SlotKind.Hotbar, SlotKind.Head };
        var slots = new[]
        {
            new SerializableInventorySlot { title = "stone", amount = 3, isEmpty = false },
            new SerializableInventorySlot(),
            new SerializableInventorySlot { title = "stone", amount = 4, isEmpty = false },
            new SerializableInventorySlot()
        };
        Assert.IsTrue(ledger.TryUpdateLayout(slots, kinds, id => id == "stone" ? _a : null));
        var saved = ledger.Capture();
        Assert.AreEqual(3, saved[0].amount);
        Assert.IsTrue(saved[1].isEmpty);
        Assert.AreEqual(4, saved[2].amount);
        var restored = new PlayerItemLedger();
        Assert.IsTrue(restored.Restore(saved));
        Assert.AreEqual(4, restored.Capture()[2].amount);
        slots[0].amount = 4;
        Assert.IsFalse(ledger.TryUpdateLayout(slots, kinds, id => id == "stone" ? _a : null));
        Assert.AreEqual(3, ledger.Capture()[0].amount);
        slots[0].amount = 3;
        slots[3] = slots[2];
        slots[2] = new SerializableInventorySlot();
        Assert.IsFalse(ledger.TryUpdateLayout(slots, kinds, id => id == "stone" ? _a : null));
        Assert.AreEqual(7, ledger.Count(_a));
        Assert.IsTrue(ledger.TryDebit(_a, 1));
        var afterDebit = ledger.Capture();
        Assert.AreEqual(3, afterDebit[0].amount);
        Assert.IsTrue(afterDebit[1].isEmpty);
        Assert.AreEqual(3, afterDebit[2].amount);
        ledger.Credit(_a, 1);
        var afterCredit = ledger.Capture();
        Assert.AreEqual(4, afterCredit[0].amount);
        Assert.IsTrue(afterCredit[1].isEmpty);
        Assert.AreEqual(3, afterCredit[2].amount);
    }

    [Test]
    public void EquipmentCaptionReturnsOnlyWhenTheSlotIsEmpty()
    {
        _a.ConfigureForTests("hood", 1);
        var cell = new UIInventorySlot(SlotKind.Head);
        cell.Build(new VisualElement(), "zone-equip", "Голова");
        var caption = cell.View.Q<Label>(className: "inventory-placeholder");
        Assert.AreEqual("Голова", caption.text);
        Assert.AreEqual(DisplayStyle.Flex, caption.style.display.value);
        var filled = new InventorySlot(SlotKind.Head);
        var hood = new DefaultItem(_a);
        hood.state.amount = 1;
        filled.SetItem(hood);
        cell.SetSlot(filled, 0);
        cell.Refresh();
        Assert.AreEqual(DisplayStyle.None, caption.style.display.value);
        Assert.IsTrue(cell.View.ClassListContains("inventory-filled"));
        cell.SetSlot(new InventorySlot(SlotKind.Head), 0);
        cell.Refresh();
        Assert.IsFalse(cell.View.ClassListContains("inventory-filled"));
        Assert.AreEqual(DisplayStyle.Flex, caption.style.display.value);
    }

    [Test]
    public void InventoryDefaultsKeepSavedSlotIndices()
    {
        var root = new GameObject("Inventory");
        try
        {
            var inventory = root.AddComponent<UIInventory>();
            var kinds = (System.Collections.Generic.List<SlotKind>)typeof(UIInventory)
                .GetField("slotKinds", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(inventory);
            Assert.AreEqual(89, kinds.Count);
            Assert.AreEqual(SlotKind.CraftResult, kinds[0]);
            Assert.That(kinds.GetRange(1, 5), Is.All.EqualTo(SlotKind.Craft));
            Assert.That(kinds.GetRange(6, 3), Is.All.EqualTo(SlotKind.CraftSpare));
            Assert.That(kinds.GetRange(9, 50), Is.All.EqualTo(SlotKind.Bag));
            Assert.That(kinds.GetRange(59, 8), Is.All.EqualTo(SlotKind.Artifact));
            CollectionAssert.AreEqual(new[] { SlotKind.Head, SlotKind.Chest, SlotKind.Legs, SlotKind.Boots }, kinds.GetRange(67, 4));
            Assert.That(kinds.GetRange(71, 10), Is.All.EqualTo(SlotKind.Bag));
            Assert.That(kinds.GetRange(81, 8), Is.All.EqualTo(SlotKind.Hotbar));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void InventoryUiMovesAndSplitsRoundTripThroughLedger()
    {
        _a.ConfigureForTests("stone", 8);
        var catalog = ScriptableObject.CreateInstance<DataItems>();
        typeof(DataItems).GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(catalog, new System.Collections.Generic.List<InventoryItemInfo> { _a });
        var cells = new UIInventorySlot[4];
        var kinds = new[] { SlotKind.Bag, SlotKind.Bag, SlotKind.Bag, SlotKind.Hotbar };
        var proxy = new EventDrivenInventoryProxy(kinds);
        try
        {
            for (int i = 0; i < cells.Length; i++) cells[i] = new UIInventorySlot(kinds[i]);
            var tester = new InventoryTester(cells, new InfoManager(catalog), proxy);
            tester.SetDataFromSerializableList(new[]
            {
                new SerializableInventorySlot { title = "stone", amount = 7, isEmpty = false },
                new SerializableInventorySlot(), new SerializableInventorySlot(), new SerializableInventorySlot()
            });
            Assert.IsTrue(proxy.TrySplit(this, proxy.Slots[0], 4, out var split));
            Assert.IsTrue(proxy.TransitFromSlotToSlot(this, split, proxy.Slots[3]));
            var ledger = new PlayerItemLedger();
            ledger.Credit(_a, 7);
            Assert.IsTrue(ledger.TryUpdateLayout(tester.Serialize(), kinds, id => id == "stone" ? _a : null));
            var restored = new PlayerItemLedger();
            Assert.IsTrue(restored.Restore(ledger.Capture()));
            tester.SetDataFromSerializableList(restored.Capture());
            Assert.AreEqual(3, proxy.Slots[0].amount);
            Assert.IsTrue(proxy.Slots[1].isEmpty);
            Assert.IsTrue(proxy.Slots[2].isEmpty);
            Assert.AreEqual(4, proxy.Slots[3].amount);
            tester.Dispose();
        }
        finally
        {
            proxy.Dispose();
            Object.DestroyImmediate(catalog);
        }
    }
}
