using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class ShadowMarketTests
{
    [Test]
    public void FirstTickWarmsOnlyNewMarketsWithoutAdvancingDecayOrMintingMoney()
    {
        long stock = _economy.Accounts.Stock;
        _economy.Tick(0d);
        Assert.Greater(_economy.History.Count, 0);
        Assert.AreEqual(0, _economy.DecayRound);
        Assert.AreEqual(stock, _economy.Accounts.Stock);

        var restored = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(restored.Load(_economy.Capture()));
        restored.Bind(false);
        restored.Shadows.Allowed = true;
        restored.Tick(0d);
        Assert.AreEqual(_economy.History.Count, restored.History.Count);
        Assert.AreEqual(_economy.Activity.WarmFills, restored.Activity.WarmFills);
        Assert.AreEqual(stock, restored.Accounts.Stock);
        Assert.Zero(restored.Activity.Count);
    }

    [Test]
    public void ZeroWarmupHasNoPrehistory()
    {
        Set("marketWarmupSteps", 0);
        _economy.Tick(0);
        Assert.Zero(_economy.History.Count);
        Assert.Zero(_economy.Activity.WarmFills);
        Assert.Zero(_economy.Activity.WarmVolume);
    }

    private const int Player = -1;

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;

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
        _registry = new ColonyRegistry();
        _economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(_economy.Load(null));
        _economy.Bind(true);
        _economy.Shadows.Allowed = true;
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private void Quote(double now, long reference = 20)
    {
        for (int i = 0; i < _rules.EconomyGoodCount; i++) _economy.Maker.Quote(i, reference, now);
    }

    private int Held(int good)
    {
        _economy.Shadows.Capture(out int[] goods, out int[] counts);
        int index = System.Array.IndexOf(goods, good);
        return index >= 0 ? counts[index] : 0;
    }

    private int ShadowLots()
    {
        int count = 0;
        for (int s = 0; s < _economy.Shadows.Count; s++)
            for (int i = 0; i < _rules.EconomyGoodCount; i++)
                count += _economy.Exchange.OpenLots(ShadowMarket.AccountOf(s), _rules.GoodAt(i).objectId);
        return count;
    }

    private sealed class Party : ITradeParty
    {
        public readonly GoodsBag Got = new();
        public bool TryEscrow(int good, int quantity) => true;
        public void Receive(int good, int quantity) => Got.Add(good, quantity);
        public void LotEnded(in BookLot lot, LotEnd end) { }
    }

    [Test]
    public void ShadowsTradeAmongThemselvesAndMakeNoMoney()
    {
        for (int i = 0; i < _rules.EconomyGoodCount; i++) _economy.Maker.Stock.Add(_rules.GoodAt(i).objectId, 5);
        long stock = _economy.Accounts.Stock;
        // The quotes jump, so offers of the last ones would meet the new ones.
        for (int t = 0; t < 600; t++)
        {
            if (t % 30 == 0) Quote(t, t % 60 == 0 ? 20 : 40);
            _economy.Shadows.Step(t);
        }

        Assert.Greater(_economy.Exchange.Trades, 0L);
        Assert.Greater(ShadowLots(), 0);
        Assert.AreEqual(stock, _economy.Accounts.Stock);
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));
        var maker = new GoodsBag();
        _economy.Maker.Stock.CopyTo(maker);
        _economy.Exchange.EscrowedGoods(MoneyAccounts.Vault, maker);
        for (int i = 0; i < _rules.EconomyGoodCount; i++)
        {
            Assert.AreEqual(5, maker.Of(_rules.GoodAt(i).objectId), "the maker never trades with a shadow");
            Assert.AreEqual(_rules.ShadowShelf, Held(_rules.GoodAt(i).objectId));
        }
    }

    [Test]
    public void WhatALivingBuyerTakesReturnsOnlyAtTheSupplyPace()
    {
        int good = _rules.GoodAt(0).objectId;
        var buyer = new Party();
        _economy.Join(Player, 100_000, 0);
        _economy.Exchange.Attach(Player, buyer);
        const int Seconds = 1200;
        Quote(0d);
        for (int t = 0; t < Seconds; t++)
        {
            _economy.Shadows.Step(t);
            _economy.Exchange.Place(Player, good, OrderSide.Buy, 64, 1000, t, out int lot, out _);
            _economy.Exchange.Cancel(Player, lot);
        }

        Assert.Greater(buyer.Got.Of(good), 0);
        Assert.LessOrEqual(buyer.Got.Of(good), _rules.ShadowShelf + (int)(Seconds / _rules.ShadowSupplyInterval));
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));
    }

    [Test]
    public void ShadowsLeaveAGoodToEnoughLivingTraders()
    {
        int good = _rules.GoodAt(0).objectId;
        _economy.Exchange.Attach(Player, new Party());
        Set("shadowYieldLots", 1);
        _economy.Exchange.Place(Player, good, OrderSide.Sell, 1, 1000, 0d, out _, out _);
        Quote(0d);
        for (int t = 0; t < 120; t++) _economy.Shadows.Step(t);

        for (int s = 0; s < _economy.Shadows.Count; s++) Assert.AreEqual(0, _economy.Exchange.OpenLots(ShadowMarket.AccountOf(s), good));
        Assert.Greater(ShadowLots(), 0);
    }

    [Test]
    public void TheRuleTurnedOffReturnsAllMoneyAndLeavesNoOffer()
    {
        long vault = _economy.Accounts.BalanceOf(MoneyAccounts.Vault);
        _economy.Shadows.Allowed = false;
        _economy.Shadows.Step(0d);
        Assert.IsFalse(_economy.Shadows.Active);
        Assert.AreEqual(vault, _economy.Accounts.BalanceOf(MoneyAccounts.Vault));

        _economy.Shadows.Allowed = true;
        Quote(0d);
        for (int t = 0; t < 60; t++) _economy.Shadows.Step(t);
        Assert.Greater(_economy.Shadows.Money, 0L);

        Set("shadowMarketEnabled", false);
        _economy.Shadows.Step(60d);
        Assert.AreEqual(0, ShadowLots());
        Assert.AreEqual(0L, _economy.Shadows.Money);
        Assert.AreEqual(vault, _economy.Holdings(MoneyAccounts.Vault));
    }

    [Test]
    public void ASaveGivesTheMoneyToTheVaultAndDoesNotRefillTheShelf()
    {
        long vault = _economy.Holdings(MoneyAccounts.Vault);
        Assert.IsNull(_economy.Capture().shadowGoods);
        Quote(0d);
        _economy.Shadows.Step(0d);
        int good = _rules.GoodAt(0).objectId;
        for (int s = 0; s < _economy.Shadows.Count; s++) _economy.Exchange.CancelAll(ShadowMarket.AccountOf(s));
        Assert.IsTrue(_economy.Shadows.Shelf.TryRemove(good, 1));

        var save = _economy.Capture().Clone();
        Assert.AreEqual(vault, save.vault);
        var restored = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(restored.Load(save));
        restored.Bind(false);
        restored.Shadows.Allowed = true;
        restored.Shadows.Step(0d);
        Assert.AreEqual(_rules.ShadowShelf - 1, restored.Shadows.Shelf.Of(good));
        Assert.AreEqual(vault, restored.Holdings(MoneyAccounts.Vault) + restored.Shadows.Money);

        save.shadowCounts = null;
        var broken = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(broken.Load(save));
        Assert.IsTrue(broken.PartsRejected);
        Assert.AreEqual(0, broken.Shadows.Shelf.Count);
    }
}
