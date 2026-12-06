using System.Reflection;
using NUnit.Framework;
using TheRavine.Inventory;
using UnityEngine;

public class DevBlockGrantTests
{
    private const int Target = 100;

    private InventoryItemInfo _block;
    private InventoryItemInfo _other;

    [SetUp]
    public void SetUp()
    {
        _block = Item(DevBlockGrant.ItemId, 100);
        _other = Item("other", 100);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_block);
        Object.DestroyImmediate(_other);
    }

    private static InventoryItemInfo Item(string id, int stack)
    {
        var info = ScriptableObject.CreateInstance<InventoryItemInfo>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(InventoryItemInfo).GetField("_id", flags).SetValue(info, id);
        typeof(InventoryItemInfo).GetField("_maxItemsInInventorySlot", flags).SetValue(info, stack);
        return info;
    }

    private static EventDrivenInventoryProxy Proxy(int hotbar, int bag) =>
        new(Kinds(hotbar, bag));

    private static SlotKind[] Kinds(int hotbar, int bag)
    {
        var kinds = new SlotKind[hotbar + bag + 1];
        for (int i = 0; i < hotbar; i++) kinds[i] = SlotKind.Hotbar;
        for (int i = 0; i < bag; i++) kinds[hotbar + i] = SlotKind.Bag;
        kinds[hotbar + bag] = SlotKind.Craft;
        return kinds;
    }

    private static IInventoryItem Make(InventoryItemInfo info, int amount)
    {
        var item = new DefaultItem(info);
        item.state.amount = amount;
        return item;
    }

    private int Grant(EventDrivenInventoryProxy proxy, int target = Target, InventorySlot preferred = null) =>
        DevBlockGrant.TopUp(proxy, this, _block, amount => Make(_block, amount), target, preferred);

    private static void Put(EventDrivenInventoryProxy proxy, int slot, InventoryItemInfo info, int amount) =>
        Assert.IsTrue(proxy.TryToAddSlot(null, proxy.Slots[slot], Make(info, amount)));

    [Test]
    public void MissingNeverGoesNegative()
    {
        Assert.AreEqual(100, DevBlockGrant.Missing(100, 0));
        Assert.AreEqual(70, DevBlockGrant.Missing(100, 30));
        Assert.AreEqual(0, DevBlockGrant.Missing(100, 100));
        Assert.AreEqual(0, DevBlockGrant.Missing(100, 250));
    }

    [Test]
    public void EmptyInventoryReceivesTheWholeTargetInTheFirstHotbarSlot()
    {
        var proxy = Proxy(2, 3);

        Assert.AreEqual(Target, Grant(proxy));

        Assert.AreEqual(Target, proxy.GetItemAmount(_block.id));
        Assert.AreEqual(Target, proxy.Slots[0].amount);
        Assert.IsTrue(proxy.Slots[1].isEmpty);
    }

    [Test]
    public void PartiallyFilledInventoryReceivesOnlyTheMissingAmount()
    {
        var proxy = Proxy(2, 3);
        Put(proxy, 3, _block, 30);

        Assert.AreEqual(70, Grant(proxy));

        Assert.AreEqual(Target, proxy.GetItemAmount(_block.id));
    }

    [Test]
    public void ExactTargetGrantsNothing()
    {
        var proxy = Proxy(2, 3);
        Put(proxy, 0, _block, Target);

        Assert.AreEqual(0, Grant(proxy));

        Assert.AreEqual(Target, proxy.GetItemAmount(_block.id));
    }

    [Test]
    public void AboveTargetGrantsNothingAndKeepsTheSurplus()
    {
        var proxy = Proxy(2, 3);
        Put(proxy, 0, _block, 100);
        Put(proxy, 1, _block, 20);

        Assert.AreEqual(0, Grant(proxy));

        Assert.AreEqual(120, proxy.GetItemAmount(_block.id));
    }

    [Test]
    public void FullInventoryGrantsNothingAndDoesNotThrow()
    {
        var proxy = Proxy(2, 3);
        for (int i = 0; i < 5; i++) Put(proxy, i, _other, 10);

        int granted = -1;
        Assert.DoesNotThrow(() => granted = Grant(proxy));

        Assert.AreEqual(0, granted);
        Assert.AreEqual(0, proxy.GetItemAmount(_block.id));
    }

    [Test]
    public void NearlyFullInventoryGrantsWhatFits()
    {
        var small = Item("smallBlock", 40);
        var proxy = Proxy(2, 3);
        for (int i = 0; i < 4; i++) Put(proxy, i, _other, 10);

        int granted = DevBlockGrant.TopUp(proxy, this, small, amount => Make(small, amount), Target);

        Assert.AreEqual(40, granted);
        Assert.AreEqual(40, proxy.GetItemAmount("smallBlock"));
        Object.DestroyImmediate(small);
    }

    [Test]
    public void ExistingBagStackCountsTowardTheTargetAndTheHotbarIsStillUsed()
    {
        var small = Item("smallBlock", 40);
        var proxy = Proxy(2, 3);
        Put(proxy, 3, small, 10);

        int granted = DevBlockGrant.TopUp(proxy, this, small, amount => Make(small, amount), 50);

        Assert.AreEqual(40, granted);
        Assert.AreEqual(50, proxy.GetItemAmount("smallBlock"));
        Assert.AreEqual(40, proxy.Slots[0].amount);
        Assert.AreEqual(10, proxy.Slots[3].amount);
        Object.DestroyImmediate(small);
    }

    [Test]
    public void HotbarIsFilledBeforeTheBag()
    {
        var small = Item("smallBlock", 40);
        var proxy = Proxy(2, 3);

        int granted = DevBlockGrant.TopUp(proxy, this, small, amount => Make(small, amount), Target);

        Assert.AreEqual(Target, granted);
        Assert.AreEqual(40, proxy.Slots[0].amount);
        Assert.AreEqual(40, proxy.Slots[1].amount);
        Assert.AreEqual(20, proxy.Slots[2].amount);
        Assert.IsTrue(proxy.Slots[3].isEmpty);
        Object.DestroyImmediate(small);
    }

    [Test]
    public void PreferredSlotIsFilledFirst()
    {
        var proxy = Proxy(2, 3);

        Assert.AreEqual(Target, Grant(proxy, Target, proxy.Slots[1]));

        Assert.IsTrue(proxy.Slots[0].isEmpty);
        Assert.AreEqual(Target, proxy.Slots[1].amount);
    }

    [Test]
    public void SecondLoadGrantsNothing()
    {
        var proxy = Proxy(2, 3);
        Put(proxy, 2, _other, 5);

        int first = Grant(proxy);
        int second = Grant(proxy);

        Assert.AreEqual(Target, first);
        Assert.AreEqual(0, second);
        Assert.AreEqual(Target, proxy.GetItemAmount(_block.id));
    }

    [Test]
    public void SpentBlocksAreRestoredOnTheNextLoad()
    {
        var proxy = Proxy(2, 3);
        Grant(proxy);
        Assert.IsTrue(proxy.ConsumeFromSlot(null, proxy.Slots[0], 15));

        Assert.AreEqual(15, Grant(proxy));

        Assert.AreEqual(Target, proxy.GetItemAmount(_block.id));
    }

    [Test]
    public void NullArgumentsGrantNothing()
    {
        Assert.AreEqual(0, DevBlockGrant.TopUp(null, this, _block, amount => Make(_block, amount), Target));
        Assert.AreEqual(0, DevBlockGrant.TopUp(Proxy(1, 1), this, null, amount => Make(_block, amount), Target));
        Assert.AreEqual(0, DevBlockGrant.TopUp(Proxy(1, 1), this, _block, null, Target));
    }
}
