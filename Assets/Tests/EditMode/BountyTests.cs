using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class BountyTests
{
    private const int Creature = 5;
    private const int Other = 6;
    private static readonly int Funder = CodexAuthor.ForPlayer(1);
    private static readonly int Second = CodexAuthor.ForPlayer(2);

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
        Set("bountiesEnabled", true);
        Set("eatEnergyFood", 20f);
        Set("nestStorageNorm", 200f);
        Set("taskStorageLow", 0.25f);
        _registry = new ColonyRegistry();
        _registry.Add(float2.zero, null, 8).AddMember(new EntityModel());
        _economy = NewEconomy(null, true);
        _economy.Accounts.Mint(Funder, 100);
        _economy.Accounts.Mint(Second, 100);
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private ColonyState Colony => _registry[0];
    private int Treasury => WorldEconomy.AccountOf(Colony);
    private BountyBoard Board => _economy.Bounties;
    private long Balance(int id) => _economy.Accounts.BalanceOf(id);

    private WorldEconomy NewEconomy(TheRavine.Base.EconomySave save, bool founded)
    {
        var economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(economy.Load(save));
        economy.Bind(founded);
        return economy;
    }

    private void Conserved() => Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));

    private int Fund(int funder, float rate, long total, float seconds = 100f)
    {
        Assert.AreEqual(DealResult.Ok, Board.Fund(funder, Colony, TaskKind.BringFood, rate, total, seconds, 0d, out int id));
        return id;
    }

    private long Pay(int performer, float energy, float need = 1f, double now = 1d)
        => Board.Pay(Colony.ColonyId, TaskKind.BringFood, performer, energy, need, now);

    [Test]
    public void ADeadCreatureLeavesItsMoneyToItsColonyOrTheVault()
    {
        _economy.Accounts.Mint(Creature, 40);
        _economy.Accounts.Mint(Other, 30);
        long treasury = Balance(Treasury), vault = Balance(MoneyAccounts.Vault);
        int accounts = _economy.Accounts.Count;

        _economy.CreatureDied(Creature, Colony);
        _economy.CreatureDied(Other, null);

        Assert.AreEqual(treasury + 40, Balance(Treasury));
        Assert.AreEqual(vault + 30, Balance(MoneyAccounts.Vault));
        Assert.AreEqual(accounts - 2, _economy.Accounts.Count);
        Conserved();
    }

    [Test]
    public void ACreatureThatBecomesAPlayersBodyLeavesThatPlayerItsMoney()
    {
        _economy.Accounts.Mint(Creature, 40);

        _economy.CreatureBecomes(Creature, Funder);

        Assert.AreEqual(140, Balance(Funder));
        Assert.AreEqual(0, Balance(Creature));
        Conserved();
    }

    [Test]
    public void WalletsAreSavedAndOneWithoutALivingOwnerGoesToTheVault()
    {
        _economy.Accounts.Mint(Creature, 50);
        _economy.Accounts.Mint(Other, 70);
        var save = _economy.Capture();

        var loaded = NewEconomy(save.Clone(), false);
        long vault = loaded.Accounts.BalanceOf(MoneyAccounts.Vault);
        loaded.SettleCreatures(id => id == Creature);

        Assert.AreEqual(50, loaded.Accounts.BalanceOf(Creature));
        Assert.AreEqual(0, loaded.Accounts.BalanceOf(Other));
        Assert.AreEqual(vault + 70, loaded.Accounts.BalanceOf(MoneyAccounts.Vault));

        // Founders of a new population own none of the saved wallets.
        var founded = NewEconomy(save.Clone(), true);
        Assert.AreEqual(0, founded.CreatureMoney);
        Assert.AreEqual(save.vault + 120, founded.Accounts.BalanceOf(MoneyAccounts.Vault));
    }

    [Test]
    public void InvalidWalletsLoadEmptyAndMakeNoMoney()
    {
        _economy.Accounts.Mint(Creature, 50);
        var save = _economy.Capture();
        save.creatureMoney[0] = -1;

        var loaded = NewEconomy(save, false);

        Assert.IsTrue(loaded.PartsRejected);
        Assert.AreEqual(0, loaded.CreatureMoney);
        Assert.AreEqual(save.vault + save.treasuries[0], loaded.Accounts.Stock);
    }

    [Test]
    public void PayFollowsTheDeliveredEnergyRoundedDownUpToTheRest()
    {
        Fund(Funder, 2.5f, 20);

        Assert.AreEqual(7, Pay(Creature, 3f));
        Assert.AreEqual(13, Board.At(0).Remaining);
        Assert.AreEqual(13, Pay(Creature, 100f));

        Assert.AreEqual(0, Board.Count);
        Assert.AreEqual(20, Balance(Creature));
        Assert.AreEqual(80, Balance(Funder));
        Conserved();
    }

    [Test]
    public void NothingIsPaidWithoutNeedOrForOnesOwnBounty()
    {
        Fund(Funder, 2f, 20);

        Assert.AreEqual(0, Pay(Creature, 5f, 0f));
        Assert.AreEqual(0, Pay(Funder, 5f));
        Assert.AreEqual(0, Board.Pay(Colony.ColonyId, TaskKind.BringFuel, Creature, 5f, 1f, 1d));

        Assert.AreEqual(20, Board.At(0).Remaining);
    }

    [Test]
    public void TheBestOpenBountyNotFundedByThePerformerPays()
    {
        Fund(Funder, 3f, 30);
        Fund(Second, 2f, 30);

        Assert.AreEqual(12, Pay(Creature, 4f));
        Assert.AreEqual(8, Pay(Funder, 4f));

        Assert.AreEqual(18, Board.Refundable(Funder));
        Assert.AreEqual(22, Board.Refundable(Second));
    }

    [Test]
    public void ExpiryCancelAndExtinctionReturnTheRest()
    {
        Fund(Funder, 1f, 30, 10f);
        int cancelled = Fund(Funder, 1f, 20);
        Fund(Second, 1f, 40);

        Assert.AreEqual(DealResult.NotYours, Board.Cancel(Second, cancelled, out _));
        Assert.AreEqual(DealResult.Ok, Board.Cancel(Funder, cancelled, out long returned));
        Assert.AreEqual(20, returned);

        _economy.Tick(11d);
        Assert.AreEqual(100, Balance(Funder));

        _economy.ColonyExtinct(Colony);
        Assert.AreEqual(100, Balance(Second));
        Assert.AreEqual(0, Board.Count);
        Conserved();
    }

    [Test]
    public void ASaveIsWrittenAsIfEveryBountyWereCancelled()
    {
        Fund(Funder, 1f, 30);
        _economy.Accounts.Mint(Creature, 10);
        Fund(Creature, 1f, 10);
        long treasury = Balance(Treasury);
        Assert.AreEqual(DealResult.Ok, Board.Fund(Treasury, Colony, TaskKind.BringFuel, 1f, 25, 100f, 0d, out _));

        Assert.AreEqual(100, _economy.Holdings(Funder));
        var save = _economy.Capture();
        var loaded = NewEconomy(save, false);

        Assert.AreEqual(0, loaded.Bounties.Count);
        Assert.AreEqual(treasury, loaded.Accounts.BalanceOf(Treasury));
        Assert.AreEqual(10, loaded.Accounts.BalanceOf(Creature));
    }

    [Test]
    public void AnUnsoundBountyIsRefusedAndTakesNothing()
    {
        DealResult Try(float rate, long total, float seconds, TaskKind kind = TaskKind.BringFood)
            => Board.Fund(Funder, Colony, kind, rate, total, seconds, 0d, out _);

        Assert.AreEqual(DealResult.BadRequest, Try(0f, 10, 10f));
        Assert.AreEqual(DealResult.BadRequest, Try(float.NaN, 10, 10f));
        Assert.AreEqual(DealResult.BadRequest, Try(1f, 0, 10f));
        Assert.AreEqual(DealResult.BadRequest, Try(1f, 10, _rules.BountyMaxSeconds + 1f));
        Assert.AreEqual(DealResult.BadRequest, Try(1f, 10, 10f, TaskKind.None));
        Assert.AreEqual(DealResult.NoMoney, Try(1f, 101, 10f));
        Assert.AreEqual(DealResult.NoColony, Board.Fund(Funder, null, TaskKind.BringFood, 1f, 10, 10f, 0d, out _));
        for (int i = 0; i < _rules.BountyMaxPerFunder; i++) Assert.AreEqual(DealResult.Ok, Try(1f, 1, 10f));
        Assert.AreEqual(DealResult.Full, Try(1f, 1, 10f));
        Set("bountiesEnabled", false);
        Assert.AreEqual(DealResult.Closed, Try(1f, 1, 10f));

        Assert.AreEqual(100 - _rules.BountyMaxPerFunder, Balance(Funder));
    }

    [Test]
    public void AColonyFundsItsNeedAndTheTaskStandsOnlyWhileTheNeedDoes()
    {
        Colony.TradeGenes = new ColonyTradeGenes { MoneyReserve = 0.5f, PriceTolerance = 1f };
        var trader = new ColonyTrader(_economy, new EnergyLedger(), _rules, _ => true);
        long treasury = Balance(Treasury);
        Colony.Nest.Storage = 10f;

        trader.Tick(_registry, 0d);
        trader.Tick(_registry, 1d);

        Assert.IsTrue(Board.HasOpen(Treasury, Colony.ColonyId, TaskKind.BringFood));
        Assert.GreaterOrEqual(Balance(Treasury), treasury / 2 - 1);
        Assert.AreEqual(1, Colony.Tasks.Count);
        Assert.IsTrue(Colony.Tasks.At(0).Funded);

        Colony.Nest.Storage = 200f;
        trader.Tick(_registry, 2d);
        Assert.AreEqual(0, Colony.Tasks.Count);
        Conserved();
    }

    [Test]
    public void ABountyListCrossesTheWireAndABrokenOneIsDropped()
    {
        int id = Fund(Funder, 1.5f, 30);
        var packet = new DealPacket();
        DealDesk.Build(packet, DealTab.Bounties, _economy, _registry, new DealActor(Funder, float2.zero), 10d);

        byte[] data = packet.Encode();
        Assert.IsTrue(DealPacket.TryDecode(data, out var read));

        Assert.AreEqual(70, read.Balance);
        Assert.AreEqual(1, read.Count);
        Assert.AreEqual(id, read.Rows[0].Id);
        Assert.AreEqual(90f, read.Rows[0].Seconds);
        Assert.AreEqual(DealFlags.Own | DealFlags.CanAct, read.Rows[0].Flags);

        Assert.IsFalse(DealPacket.TryDecode(null, out _));
        for (int length = 0; length < data.Length; length++)
            Assert.IsFalse(DealPacket.TryDecode(data[..length], out _), $"cut at {length}");
        var longer = new byte[data.Length + 1];
        data.CopyTo(longer, 0);
        Assert.IsFalse(DealPacket.TryDecode(longer, out _));
        data[1] = (byte)DealTab.Count;
        Assert.IsFalse(DealPacket.TryDecode(data, out _));

        packet.Reset(DealTab.Bounties, 0);
        Assert.IsTrue(DealPacket.TryDecode(packet.Encode(), out var empty));
        Assert.AreEqual(0, empty.Count);
    }

    [Test]
    public void EveryRequestGoesThroughTheDesk()
    {
        var actor = new DealActor(Funder, float2.zero);
        DealResult Submit(DealRequest request, out int id) => DealDesk.Submit(_economy, _registry, actor, request, 0d, out id, out _);

        Assert.AreEqual(DealResult.BadRequest, Submit(new DealRequest { Verb = DealVerb.Count }, out _));
        Assert.AreEqual(DealResult.BadRequest, Submit(new DealRequest { Verb = DealVerb.FundBounty, Amount = -1 }, out _));
        Assert.AreEqual(DealResult.Ok, Submit(new DealRequest
        {
            Verb = DealVerb.FundBounty, Target = Colony.ColonyId, Subject = (int)TaskKind.BringFuel, Value = 1f, Amount = 10, Seconds = 10f,
        }, out int funded));
        Assert.AreEqual(DealResult.Ok, Submit(new DealRequest { Verb = DealVerb.CancelBounty, Target = funded }, out _));
        Assert.AreEqual(100, Balance(Funder));
    }
}
