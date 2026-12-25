using System.Reflection;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Base;
using UnityEngine;
using TheRavine.Inventory;
using TheRavine.InventoryElements;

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
        var idField = typeof(InventoryItemInfo).GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic);
        idField.SetValue(_a, "stone");
        idField.SetValue(_b, "wood");
        typeof(InventoryItemInfo).GetField("_maxItemsInInventorySlot", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_a, 2);
        typeof(InventoryItemInfo).GetField("_maxItemsInInventorySlot", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_b, 8);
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
        typeof(InventoryItemInfo).GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_a, "stone");
        typeof(InventoryItemInfo).GetField("_maxItemsInInventorySlot", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_a, 8);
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
    public void InventoryUiMovesAndSplitsRoundTripThroughLedger()
    {
        typeof(InventoryItemInfo).GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_a, "stone");
        typeof(InventoryItemInfo).GetField("_maxItemsInInventorySlot", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_a, 8);
        var catalog = ScriptableObject.CreateInstance<DataItems>();
        typeof(DataItems).GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(catalog, new System.Collections.Generic.List<InventoryItemInfo> { _a });
        var roots = new GameObject[4];
        var cells = new UIInventorySlot[4];
        var kinds = new[] { SlotKind.Bag, SlotKind.Bag, SlotKind.Bag, SlotKind.Hotbar };
        var proxy = new EventDrivenInventoryProxy(kinds);
        try
        {
            for (int i = 0; i < roots.Length; i++)
            {
                roots[i] = new GameObject("inventory slot");
                cells[i] = roots[i].AddComponent<UIInventorySlot>();
                cells[i].SetKind(kinds[i]);
                cells[i]._uiInventoryItem = roots[i].AddComponent<UIInventoryItem>();
            }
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
            foreach (var root in roots) if (root != null) Object.DestroyImmediate(root);
            Object.DestroyImmediate(catalog);
        }
    }
}
