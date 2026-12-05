using System.Reflection;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Base;
using UnityEngine;
using TheRavine.Inventory;
using TheRavine.InventoryElements;

public class CraftModelTests
{
    private InventoryItemInfo _a, _b, _c, _x, _y;
    private int[] _deductions;

    [SetUp]
    public void SetUp()
    {
        _a = ScriptableObject.CreateInstance<InventoryItemInfo>();
        _b = ScriptableObject.CreateInstance<InventoryItemInfo>();
        _c = ScriptableObject.CreateInstance<InventoryItemInfo>();
        _x = ScriptableObject.CreateInstance<InventoryItemInfo>();
        _y = ScriptableObject.CreateInstance<InventoryItemInfo>();
        _deductions = new int[8];
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_a);
        Object.DestroyImmediate(_b);
        Object.DestroyImmediate(_c);
        Object.DestroyImmediate(_x);
        Object.DestroyImmediate(_y);
    }

    private CraftRecipe Recipe(InventoryItemInfo result, params (InventoryItemInfo info, int amount)[] ingredients)
    {
        var list = new CraftIngredient[ingredients.Length];
        for (int i = 0; i < ingredients.Length; i++)
            list[i] = new CraftIngredient { info = ingredients[i].info, amount = ingredients[i].amount };
        return new CraftRecipe(result, 1, 0, list);
    }

    private CraftRecipe CatalystRecipe(InventoryItemInfo result, InventoryItemInfo consumed, int consumedAmount, InventoryItemInfo catalyst, int catalystAmount)
    {
        var list = new[]
        {
            new CraftIngredient { info = consumed, amount = consumedAmount },
            new CraftIngredient { info = catalyst, amount = catalystAmount, isCatalyst = true }
        };
        return new CraftRecipe(result, 1, 0, list);
    }

    private static CraftStack Stack(IInventoryItemInfo info, int amount) => new CraftStack { Info = info, Amount = amount };

    [Test]
    public void MatchesIgnoringCellPositions()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 2), (_b, 1)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_b, 1);
        grid[3] = Stack(_a, 1);
        grid[5] = Stack(_a, 1);

        bool matched = model.TryPlan(grid, 8, _deductions, out CraftRecipe recipe);

        Assert.IsTrue(matched);
        Assert.AreSame(_y, recipe.Result);
        Assert.AreEqual(1, _deductions[0]);
        Assert.AreEqual(1, _deductions[3]);
        Assert.AreEqual(1, _deductions[5]);
        Assert.AreEqual(0, _deductions[1]);
    }

    [Test]
    public void LargerStackIsPartiallyConsumed()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 2), (_b, 1)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 5);
        grid[1] = Stack(_b, 1);

        Assert.IsTrue(model.TryPlan(grid, 8, _deductions, out _));
        Assert.AreEqual(2, _deductions[0]);
        Assert.AreEqual(1, _deductions[1]);
    }

    [Test]
    public void ExtraIngredientTypeBlocksMatch()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 1), (_b, 1)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 1);
        grid[1] = Stack(_b, 1);
        grid[2] = Stack(_c, 1);

        Assert.IsFalse(model.TryPlan(grid, 8, _deductions, out _));
    }

    [Test]
    public void InsufficientAmountBlocksMatch()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 2)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 1);
        grid[4] = Stack(_a, 0);

        Assert.IsFalse(model.TryPlan(grid, 8, _deductions, out _));
    }

    [Test]
    public void FirstMatchingRecipeWins()
    {
        var model = new CraftModel(new[] { Recipe(_x, (_a, 1)), Recipe(_y, (_a, 1)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 1);

        Assert.IsTrue(model.TryPlan(grid, 8, _deductions, out CraftRecipe recipe));
        Assert.AreSame(_x, recipe.Result);
    }

    [Test]
    public void CatalystIsMatchedButNotDeducted()
    {
        var model = new CraftModel(new[] { CatalystRecipe(_y, _a, 2, _b, 1) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 2);
        grid[1] = Stack(_b, 3);

        Assert.IsTrue(model.TryPlan(grid, 8, _deductions, out CraftRecipe recipe));
        Assert.AreSame(_y, recipe.Result);
        Assert.AreEqual(2, _deductions[0]);
        Assert.AreEqual(0, _deductions[1]);
    }

    [Test]
    public void MissingCatalystBlocksMatch()
    {
        var model = new CraftModel(new[] { CatalystRecipe(_y, _a, 1, _b, 2) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 1);
        grid[1] = Stack(_b, 1);

        Assert.IsFalse(model.TryPlan(grid, 8, _deductions, out _));

        grid[1] = default;

        Assert.IsFalse(model.TryPlan(grid, 8, _deductions, out _));
    }

    [Test]
    public void RegularIngredientIsDeducted()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 2), (_b, 1)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 2);
        grid[1] = Stack(_b, 4);

        Assert.IsTrue(model.TryPlan(grid, 8, _deductions, out _));
        Assert.AreEqual(2, _deductions[0]);
        Assert.AreEqual(1, _deductions[1]);
    }

    [Test]
    public void MergeKeepsCatalystOnlyWhenAllEntriesAreCatalysts()
    {
        var merged = CraftRecipe.Merge(new[] { _a, _b, _a }, new[] { 1, 1, 1 }, new[] { true, true, false });

        Assert.AreEqual(2, merged.Length);
        Assert.IsFalse(merged[0].isCatalyst);
        Assert.IsTrue(merged[1].isCatalyst);
    }

    [Test]
    public void EmptyGridMatchesNothing()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 1)) });
        var grid = new CraftStack[8];

        Assert.IsFalse(model.TryPlan(grid, 8, _deductions, out _));
    }

    [Test]
    public void MergeCombinesDuplicateIngredientsByReference()
    {
        var merged = CraftRecipe.Merge(new[] { _a, _b, _a, null }, new[] { 1, 4, 2, 9 });

        Assert.AreEqual(2, merged.Length);
        Assert.AreSame(_a, merged[0].info);
        Assert.AreEqual(3, merged[0].amount);
        Assert.AreSame(_b, merged[1].info);
        Assert.AreEqual(4, merged[1].amount);
    }

    [Test]
    public void ProjectCraftRecipesLoadFromResources()
    {
        var infos = Resources.LoadAll<InventoryCraftInfo>("CraftInfo");

        Assert.AreEqual(5, CraftModel.FromInfos(infos).Count);
    }

    [Test]
    public void ScoreCountsMatchedMissingAndForeign()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 3), (_b, 2)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 1);
        grid[2] = Stack(_a, 1);
        grid[3] = Stack(_b, 5);
        grid[4] = Stack(_c, 1);
        var results = new CraftMatch[1];

        model.Score(grid, 8, results);

        Assert.AreSame(model[0], results[0].Recipe);
        Assert.AreEqual(4, results[0].Matched);
        Assert.AreEqual(1, results[0].Missing);
        Assert.AreEqual(1, results[0].Foreign);
    }

    [Test]
    public void ScoreOnEmptyGridIsAllMissing()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 2), (_b, 1)) });
        var results = new CraftMatch[model.Count];

        model.Score(new CraftStack[8], 8, results);

        Assert.AreEqual(0, results[0].Matched);
        Assert.AreEqual(3, results[0].Missing);
        Assert.AreEqual(0, results[0].Foreign);
    }

    [Test]
    public void ScoreIsZeroAlloc()
    {
        var model = new CraftModel(new[] { Recipe(_y, (_a, 2), (_b, 1)), Recipe(_x, (_c, 1)) });
        var grid = new CraftStack[8];
        grid[0] = Stack(_a, 2);
        grid[1] = Stack(_c, 1);
        var results = new CraftMatch[model.Count];

        AllocationAssert.Zero(() => model.Score(grid, 8, results), 100, "CraftModel.Score");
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
