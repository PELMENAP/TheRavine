using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class ColonyTraderTests
{
    private const int Toadstool = 12;
    private const int Block = 40;

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;
    private EnergyLedger _ledger;
    private ColonyTrader _trader;

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        Set("economyEnabled", true);
        Set("eatEnergyFood", 20f);
        Set("nestStorageNorm", 200f);
        Set("taskStorageLow", 0.25f);
        _registry = new ColonyRegistry();
        _ledger = new EnergyLedger();
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private void NewWorld(int colonies)
    {
        for (int i = 0; i < colonies; i++)
        {
            var colony = _registry.Add(new float2(i * 50f, 0f), null, 8);
            colony.AddMember(new EntityModel());
            colony.TradeGenes = new ColonyTradeGenes { MoneyReserve = 0f, PriceTolerance = 1f };
        }
        _economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(_economy.Load(null));
        _economy.Bind(true);
        _trader = new ColonyTrader(_economy, _ledger, _rules, id => id != Block);
    }

    private int Account(int colony) => WorldEconomy.AccountOf(_registry[colony]);

    private bool TryLot(int colony, out BookLot found)
    {
        var book = _economy.Exchange.Book;
        for (int slot = 0; slot < book.SlotCount; slot++)
        {
            BookLot lot = book.At(slot);
            if (lot.Quantity <= 0 || lot.Owner != Account(colony)) continue;
            found = lot;
            return true;
        }
        found = default;
        return false;
    }

    [Test]
    public void LowStorageOrdersFoodAtALimitThatGrowsWithNeed()
    {
        NewWorld(2);
        _registry[1].Nest.Storage = 40f;

        _trader.Tick(_registry, 0d);

        Assert.IsTrue(TryLot(0, out var starving));
        Assert.IsTrue(TryLot(1, out var hungry));
        Assert.AreEqual(OrderSide.Buy, starving.Side);
        Assert.AreEqual(Toadstool, starving.Good);
        Assert.AreEqual(3, starving.Quantity);
        Assert.AreEqual(8, starving.Price);
        Assert.AreEqual(1, hungry.Quantity);
        Assert.AreEqual(5, hungry.Price);
    }

    [Test]
    public void ACaravanIsOrderedAboveTheHungerMarkAndOncePerInterval()
    {
        Set("caravansEnabled", true);
        NewWorld(2);
        float norm = SimulationRules.Frame.NestStorageNorm;
        var buyer = _registry[0];
        _registry[1].Nest.Storage = 2f * norm;
        buyer.Nest.Storage = _rules.CaravanFoodWant * norm - 0.5f * _rules.CaravanMinFood;
        _trader.Tick(_registry, 0d);
        Assert.AreEqual(0L, _economy.Caravans.Sent, "too little is missing for a caravan");

        double now = _rules.TradeWindow;
        buyer.Nest.Storage = _rules.CaravanFoodWant * norm - 2f * _rules.CaravanMinFood;
        Assert.Greater(buyer.Nest.Storage, SimulationRules.Frame.TaskStorageLow * norm, "the exchange does not buy yet");
        _trader.Tick(_registry, now);
        Assert.AreEqual(1L, _economy.Caravans.Sent);

        for (int i = 0; i < 1000 && _economy.Caravans.Count > 0; i++) _economy.Caravans.Step(1f, _registry);
        Assert.AreEqual(1L, _economy.Caravans.Arrived);
        buyer.Nest.Storage = 0f;
        _trader.Tick(_registry, now + _rules.CaravanInterval - 1d);
        Assert.AreEqual(1L, _economy.Caravans.Sent, "the interval holds");
        _trader.Tick(_registry, now + _rules.CaravanInterval + _rules.TradeWindow);
        Assert.AreEqual(2L, _economy.Caravans.Sent);
    }

    [Test]
    public void ThereIsNoOrderWithoutNeedOrMoney()
    {
        NewWorld(2);
        _registry[0].Nest.Storage = 100f;
        _economy.Accounts.TryTransfer(Account(1), MoneyAccounts.Vault, _rules.ColonyStartMoney, MoneyReason.Trade);

        _trader.Tick(_registry, 0d);

        Assert.IsFalse(TryLot(0, out _));
        Assert.IsFalse(TryLot(1, out _));
    }

    [Test]
    public void TheMoneyReserveIsNotSpent()
    {
        NewWorld(1);
        _registry[0].TradeGenes = new ColonyTradeGenes { MoneyReserve = 0.99f, PriceTolerance = 1f };

        _trader.Tick(_registry, 0d);

        Assert.IsTrue(TryLot(0, out var lot));
        Assert.AreEqual(1, lot.Quantity, "ten coins above the reserve pay for one unit at eight");
    }

    [Test]
    public void BoughtFoodBecomesStorageEnergyOnce()
    {
        NewWorld(1);
        _economy.Maker.Stock.Add(Toadstool, 10);
        _economy.Maker.Quote(_rules.EconomyGoodIndex(Toadstool), 4, 0d);

        _trader.Tick(_registry, 0d);

        Assert.AreEqual(60f, _registry[0].Nest.Storage);
        Assert.AreEqual(60f, _ledger.Flows.TradeIntake);
        Assert.AreEqual(60f, _ledger.Flows.Inflow - _ledger.Flows.Outflow);
        Assert.AreEqual(_rules.ColonyStartMoney - 15, _economy.Accounts.BalanceOf(Account(0)));
    }

    [Test]
    public void SurplusStoneIsSoldAsBlocksPaidFromStorage()
    {
        NewWorld(1);
        var nest = _registry[0].Nest;
        nest.Storage = 100f;
        nest.Stone = 3f;

        _trader.Tick(_registry, 0d);

        Assert.IsTrue(TryLot(0, out var lot));
        Assert.AreEqual(OrderSide.Sell, lot.Side);
        Assert.AreEqual(Block, lot.Good);
        Assert.AreEqual(3, lot.Quantity);
        Assert.AreEqual(4, lot.Price);
        Assert.AreEqual(0f, nest.Stone);
        Assert.AreEqual(100f - 3f * _rules.StoneBlockEnergy, nest.Storage);
        Assert.AreEqual(nest.Storage - 100f, _ledger.Flows.Inflow - _ledger.Flows.Outflow);

        _economy.Exchange.CancelAll(Account(0));

        Assert.AreEqual(3f, nest.Stone);
        Assert.AreEqual(100f, nest.Storage);
        Assert.AreEqual(0f, _ledger.Flows.Build);
    }

    [Test]
    public void ASaveKeepsTheGenesAndGivesBackUnsoldBlocks()
    {
        NewWorld(1);
        var colony = _registry[0];
        colony.TradeGenes = new ColonyTradeGenes { MoneyReserve = 0.25f, PriceTolerance = 1f };
        colony.Nest.Storage = 100f;
        colony.Nest.Stone = 3f;
        _trader.Tick(_registry, 0d);
        float storage = colony.Nest.Storage;

        var save = _economy.Capture();
        colony.Nest.Stone = 0f;
        colony.TradeGenes = default;
        var restored = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(restored.Load(save));
        restored.Bind(false);

        Assert.AreEqual(3f, colony.Nest.Stone);
        Assert.AreEqual(storage + 3f * _rules.StoneBlockEnergy, colony.Nest.Storage);
        Assert.AreEqual(0.25f, colony.TradeGenes.MoneyReserve);
        Assert.AreEqual(1f, colony.TradeGenes.PriceTolerance);
    }

    [Test]
    public void TradingGenesAreInheritedWithMutationInsideTheirRanges()
    {
        NewWorld(2);
        var parent = _registry[0];
        var child = _registry[1];
        parent.TradeGenes = new ColonyTradeGenes { MoneyReserve = 0.3f, PriceTolerance = 1.5f };

        Set("colonyGenomeMutationChance", 0f);
        child.InheritGenome(parent.Genome, parent.TradeGenes);
        Assert.AreEqual(0.3f, child.TradeGenes.MoneyReserve);
        Assert.AreEqual(1.5f, child.TradeGenes.PriceTolerance);

        Set("colonyGenomeMutationChance", 1f);
        for (int i = 0; i < 100; i++)
        {
            child.InheritGenome(child.Genome, child.TradeGenes);
            Assert.That(child.TradeGenes.MoneyReserve, Is.InRange(_rules.TradeReserveRange.x, _rules.TradeReserveRange.y));
            Assert.That(child.TradeGenes.PriceTolerance, Is.InRange(_rules.TradeToleranceRange.x, _rules.TradeToleranceRange.y));
        }
    }
}
