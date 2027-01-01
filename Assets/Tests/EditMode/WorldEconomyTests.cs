using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using Unity.Mathematics;

[Category("Core")]
public class WorldEconomyTests
{
    [Test]
    public void ObservationRestoresTheOpenIntervalAndRejectsEmptyRatios()
    {
        var series = new MarketActivity(_rules);
        series.Record(12, 0, 0);
        series.Step(series.Seconds / 2, 0, 0, 0, 0, 0);
        var copy = new MarketActivity(_rules);
        Assert.True(copy.Restore(series.Capture()));
        copy.Step(series.Seconds / 2, 0, 0, 0, 0, 0);
        Assert.AreEqual(1, copy.Count);
        Assert.AreEqual(12, copy.Read(MarketActivity.Metric.Output));
        Assert.AreEqual(-1, copy.Read(MarketActivity.Metric.Food));
        Assert.AreEqual(-1, copy.Read(MarketActivity.Metric.Productivity));
        Assert.AreEqual(-1, copy.Read(MarketActivity.Metric.Index));
        Assert.AreEqual(MarketActivity.Phase.Unknown, copy.Diagnose());
    }

    [Test]
    public void PhasesSeparateHeadcountAndSingleGoodShocks()
    {
        MarketActivity.Phase Series(int[] output, bool moreWorkers, int direction, bool broad)
        {
            var a = new MarketActivity(_rules);
            for (int w = 0; w < 3; w++)
                for (int j = 0; j < a.Window; j++)
                {
                    for (int g = 0; g < a.Goods; g++)
                        a.Fill(g, 1, 100 + (broad || g == 0 ? direction * w * 10 : 0), false, false);
                    a.Record(output[w], 1, 1);
                    a.Step(a.Seconds, moreWorkers ? output[w] : 1, 100, 200, 1, 1);
                }
            return a.Diagnose();
        }
        var rising = new[] { 10, 20, 40 };
        Assert.True(Series(rising, false, 1, true).HasFlag(MarketActivity.Phase.Boom));
        var workforce = Series(rising, true, 1, false);
        Assert.False(workforce.HasFlag(MarketActivity.Phase.Boom));
        Assert.False(workforce.HasFlag(MarketActivity.Phase.Inflation));
        var falling = Series(new[] { 40, 30, 20 }, false, 1, true);
        Assert.True(falling.HasFlag(MarketActivity.Phase.Recession | MarketActivity.Phase.Inflation | MarketActivity.Phase.DebtStress));
        var cooling = Series(new[] { 10, 20, 21 }, false, -1, true);
        Assert.True(cooling.HasFlag(MarketActivity.Phase.Cooling | MarketActivity.Phase.Deflation));
        Assert.False(cooling.HasFlag(MarketActivity.Phase.Recession));
    }

    private const int Player = -1;

    private SimulationRules _rules;
    private ColonyRegistry _registry;

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _registry = new ColonyRegistry();
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private WorldEconomy NewWorld(int colonies)
    {
        for (int i = 0; i < colonies; i++) _registry.Add(new float2(i * 50f, 0f), null, 8);
        var economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(economy.Load(null));
        economy.Bind(true);
        return economy;
    }

    private long Treasury(WorldEconomy economy, int colony) => economy.Accounts.BalanceOf(WorldEconomy.AccountOf(_registry[colony]));
    private static long Vault(WorldEconomy economy) => economy.Accounts.BalanceOf(MoneyAccounts.Vault);

    [Test]
    public void MoneyIsMintedForTheVaultAndTheColoniesFoundedInANewWorld()
    {
        var economy = NewWorld(2);

        Assert.AreEqual(_rules.VaultStartMoney, Vault(economy));
        Assert.AreEqual(_rules.ColonyStartMoney, Treasury(economy, 0));
        Assert.AreEqual(_rules.ColonyStartMoney, Treasury(economy, 1));
        Assert.AreEqual(economy.Accounts.Ledger.Minted, economy.Accounts.Stock);

        var restored = new WorldEconomy(_registry, _rules);
        restored.Load(null);
        restored.Bind(false);
        Assert.AreEqual(0, Treasury(restored, 0), "a colony restored from a checkpoint is not founded again");
    }

    [Test]
    public void ReseedExtinctionAndBuddingMoveMoneyWithoutCreatingIt()
    {
        var economy = NewWorld(2);
        long stock = economy.Accounts.Stock;
        ColonyState parent = _registry[0], child = _registry[1];

        economy.ColonyExtinct(child);
        Assert.AreEqual(0, Treasury(economy, 1));
        Assert.AreEqual(_rules.VaultStartMoney + _rules.ColonyStartMoney, Vault(economy));

        economy.ColonyBudded(parent, child, 0.3f);
        Assert.AreEqual(300, Treasury(economy, 1));
        Assert.AreEqual(700, Treasury(economy, 0));

        economy.ColonyExtinct(child);
        economy.ColonyReseeded(child);
        Assert.AreEqual(_rules.ColonyStartMoney, Treasury(economy, 1));
        Assert.AreEqual(stock, economy.Accounts.Stock);
    }

    [Test]
    public void ADeadOwnerWithoutAnHeirLeavesItsMoneyToItsColonyOrTheVault()
    {
        var economy = NewWorld(2);
        _registry[0].AddMember(new EntityModel());

        economy.Join(Player, 50, 0);
        economy.Inherit(Player, _registry[0]);
        Assert.AreEqual(_rules.ColonyStartMoney + 50, Treasury(economy, 0));

        economy.Join(Player, 40, 0);
        economy.Inherit(Player, _registry[1]);
        Assert.AreEqual(_rules.VaultStartMoney + 40, Vault(economy), "an empty colony inherits nothing");

        economy.Join(Player, 30, 0);
        economy.Inherit(Player, null);
        Assert.AreEqual(_rules.VaultStartMoney + 70, Vault(economy));
        Assert.AreEqual(0, economy.Accounts.BalanceOf(Player));
    }

    [Test]
    public void ANewOwnerIsPaidFromTheVaultAndAnAbsentOneOwesTheDecayItMissed()
    {
        Set("playerStartMoney", 25L);
        Set("moneyDecayShare", 0.1f);
        Set("moneyDecayInterval", 10f);
        var economy = NewWorld(0);

        economy.Join(Player, 0, -1);
        Assert.AreEqual(25, economy.Accounts.BalanceOf(Player));
        Assert.AreEqual(_rules.VaultStartMoney - 25, Vault(economy));
        Assert.AreEqual(0, economy.Accounts.Ledger.Joined);

        economy.Tick(0d);
        economy.Tick(20d);
        Assert.AreEqual(2, economy.DecayRound);
        Assert.AreEqual(21, economy.Accounts.BalanceOf(Player));

        economy.Join(-2, 1000, 0);
        Assert.AreEqual(810, economy.Accounts.BalanceOf(-2));
        Assert.AreEqual(810, economy.Leave(-2));
        Assert.AreEqual(0, economy.Accounts.Ledger.Residual(economy.Accounts.Stock));
    }

    [Test]
    public void TheSaveRoundTripsThroughTheWorldState()
    {
        var economy = NewWorld(2);
        _registry[0].Nest.Stone = 3.5f;
        economy.ColonyBudded(_registry[0], _registry[1], 0.25f);
        economy.JoinHost(Player, 12);

        var state = new WorldState { economy = economy.Capture() };
        var bytes = SaveCodec.Serialize(state.Clone());
        var loaded = SaveCodec.Deserialize<WorldState>(bytes).economy;

        _registry[0].Nest.Stone = 0f;
        var restored = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(restored.Load(loaded));
        restored.Bind(false);

        Assert.AreEqual(3.5f, _registry[0].Nest.Stone);
        Assert.AreEqual(750, Treasury(restored, 0));
        Assert.AreEqual(1250, Treasury(restored, 1));
        Assert.AreEqual(_rules.VaultStartMoney, Vault(restored));
        Assert.AreEqual(0, restored.Accounts.Ledger.Minted);
        Assert.AreEqual(0, restored.Accounts.Ledger.Residual(restored.Accounts.Stock));
    }

    private sealed class Party : ITradeParty
    {
        public bool TryEscrow(int good, int quantity) => true;
        public void Receive(int good, int quantity) { }
        public void LotEnded(in BookLot lot, LotEnd end) { }
    }

    [Test]
    public void ASaveWithOpenLotsRestoresThemCancelledWithTheEscrowReturned()
    {
        var economy = NewWorld(1);
        int colony = WorldEconomy.AccountOf(_registry[0]);
        _registry[0].Nest.Stone = 5f;
        economy.Exchange.Attach(colony, new Party());
        economy.JoinHost(Player, 100);
        economy.Exchange.Attach(Player, new Party());
        economy.Exchange.Place(colony, 12, OrderSide.Buy, 3, 7, 0d, out _, out _);
        economy.Exchange.Place(colony, 40, OrderSide.Sell, 2, 50, 0d, out _, out _);
        economy.Exchange.Place(Player, 13, OrderSide.Sell, 4, 50, 0d, out _, out _);
        economy.Exchange.Place(Player, 37, OrderSide.Buy, 2, 10, 0d, out _, out _);
        _registry[0].Nest.Stone = 3f;

        Assert.IsTrue(economy.TryHostBalance(out long money));
        Assert.AreEqual(100, money);
        var save = economy.Capture();

        Assert.AreEqual(_rules.ColonyStartMoney, save.treasuries[0]);
        Assert.AreEqual(5f, save.stone[0]);
        CollectionAssert.AreEqual(new[] { 13 }, save.hostGoods);
        CollectionAssert.AreEqual(new[] { 4 }, save.hostCounts);

        var restored = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(restored.Load(save));
        restored.Bind(false);
        Assert.AreEqual(4, restored.HostReturns.Of(13));
        Assert.AreEqual(0, restored.Accounts.BalanceOf(MoneyAccounts.Escrow));
    }

    [Test]
    public void ATreasuryOfAMissingColonyGoesToTheVault()
    {
        var economy = NewWorld(2);
        var save = economy.Capture();
        save.colonyIds[1] = 999;

        var restored = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(restored.Load(save));
        restored.Bind(false);

        Assert.AreEqual(_rules.VaultStartMoney + _rules.ColonyStartMoney, Vault(restored));
        Assert.AreEqual(0, Treasury(restored, 1));
    }

    [Test]
    public void AnInvalidBlockLoadsAsAnEmptyEconomy()
    {
        var valid = NewWorld(2).Capture();
        Assert.IsTrue(WorldEconomy.Valid(valid));

        var corrupted = new Action<EconomySave>[]
        {
            s => s.version = 0,
            s => s.version = WorldEconomy.SaveVersion + 1,
            s => s.vault = -1,
            s => s.treasuries = null,
            s => s.treasuries = new long[1],
            s => s.treasuries[0] = -1,
            s => s.stone[0] = float.NaN,
            s => s.colonyIds[1] = s.colonyIds[0],
            s => s.hostDecayRound = s.decayRound + 1,
            s => s.decayElapsed = float.PositiveInfinity,
            s => s.vaultCounts = new int[s.vaultGoods.Length + 1],
            s => s.censusAverages = null,
        };
        foreach (var corrupt in corrupted)
        {
            var save = valid.Clone();
            corrupt(save);
            var economy = new WorldEconomy(_registry, _rules);
            Assert.IsFalse(economy.Load(save));
            economy.Bind(true);
            Assert.AreEqual(0, economy.Accounts.Stock);
        }
    }

    [Test]
    public void AProfileKeepsItsMoneyAndAnOlderOneLoadsWithNone()
    {
        string world = "pm_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var profile = store.Issue(out _);
            Assert.IsTrue(store.TryLoad(profile.Id, out var issued));
            Assert.AreEqual(-1, issued.MoneyRound);

            profile.Money = 5_000_000_000L;
            profile.MoneyRound = 7;
            profile.ReturnGoods = new[] { 12 };
            profile.ReturnCounts = new[] { 3 };
            profile.Deeds = 5u;
            profile.Generation = 3;
            store.Save(profile);
            Assert.IsTrue(store.TryLoad(profile.Id, out var loaded));
            Assert.AreEqual(5_000_000_000L, loaded.Money);
            Assert.AreEqual(7, loaded.MoneyRound);
            CollectionAssert.AreEqual(new[] { 12 }, loaded.ReturnGoods);
            CollectionAssert.AreEqual(new[] { 3 }, loaded.ReturnCounts);
            Assert.AreEqual(5u, loaded.Deeds);
            Assert.AreEqual(3, loaded.Generation);

            profile.ReturnGoods = null;
            profile.ReturnCounts = null;
            store.Save(profile);

            string path = Path.Combine(root, "players", profile.Id.ToString("N") + ".player");
            byte[] bytes = File.ReadAllBytes(path);
            // Strip v6 (Money, MoneyRound, return count), v7 (Deeds, Generation) and v9 (Recipes); empty inventory has no v8 item bytes.
            byte[] older = new byte[bytes.Length - 3 * sizeof(long) - sizeof(int) - 2 * sizeof(int)];
            Array.Copy(bytes, older, older.Length);
            BitConverter.GetBytes(5).CopyTo(older, 4);
            File.WriteAllBytes(path, older);
            Assert.IsTrue(store.TryLoad(profile.Id, out var old));
            Assert.AreEqual(0, old.Money);
            Assert.AreEqual(0, old.MoneyRound);
            Assert.AreEqual(0u, old.Deeds);
            Assert.AreEqual(1, old.Generation);

            profile.Money = -1;
            Assert.Throws<ArgumentException>(() => store.Save(profile));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
