using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.Extensions;

[Category("Core")]
public class SiteServicesTests
{
    private const int Toadstool = 12;
    private const int Block = 40;
    private const int Player = -1;

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;

    private sealed class Party : ITradeParty
    {
        public bool TryEscrow(int good, int quantity) => true;
        public void Receive(int good, int quantity) { }
        public void LotEnded(in BookLot lot, LotEnd end) { }
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        typeof(SimulationRules).GetField("economyEnabled", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, true);
        SimulationRules.Bind(_rules);
        _registry = new ColonyRegistry();
        for (int i = 0; i < 2; i++) _registry.Add(new float2(i * 50f, 0f), null, 8).AddMember(new EntityModel());
        _economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(_economy.Load(null));
        _economy.Bind(true);
        _economy.Join(Player, 5000, 0);
        foreach (int owner in new[] { Player, Account(0), Account(1) }) _economy.Exchange.Attach(owner, new Party());
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private int Account(int colony) => WorldEconomy.AccountOf(_registry[colony]);
    private long Money(int account) => _economy.Accounts.BalanceOf(account);

    private BuildSite Raise(int colony, int x, float storageShare, int standing, int cells = 5)
    {
        var site = _registry[colony].Sites.Slots[0];
        site.Plan.Clear();
        for (int i = 0; i < cells; i++) site.Plan.TryAdd(i, 0, 0, Block);
        site.Plan.StorageShare = storageShare;
        site.Begin(Position2Int.Pack(x, 0), 0d);
        for (int i = 0; i < standing; i++) site.MarkStanding(i, 0d);
        return site;
    }

    private void Trade(int seller, int buyer, TradeFee place)
    {
        _economy.Exchange.Place(seller, Toadstool, OrderSide.Sell, 1, 1000, 0d, out _, out _, new TradeFee(MoneyAccounts.Vault, 0f));
        Assert.AreEqual(OrderResult.Filled,
            _economy.Exchange.Place(buyer, Toadstool, OrderSide.Buy, 1, 1000, 0d, out _, out _, place));
    }

    [Test]
    public void ASiteIsAPostFromItsStorageShareAndItsStandingCells()
    {
        Assert.IsFalse(SiteServices.IsTradingPost(Raise(0, 0, _rules.PostStorageShare, 2), _rules), "two cells of five");
        Assert.IsTrue(SiteServices.IsTradingPost(Raise(0, 0, _rules.PostStorageShare, 3), _rules));
        Assert.IsFalse(SiteServices.IsTradingPost(Raise(0, 0, _rules.PostStorageShare - 0.01f, 5), _rules), "the genes keep no store");
    }

    [Test]
    public void APostServesItsNestAndItsFootprintAndTakesTheFee()
    {
        var nest = new float2(1f, 0f);
        Assert.IsNull(SiteServices.PostAt(_registry, nest, _rules));
        Assert.AreEqual(MoneyAccounts.Vault, SiteServices.FeeAt(_registry, nest, _rules).Recipient);
        Assert.AreEqual(_rules.NestFee, SiteServices.FeeAt(_registry, nest, _rules).Rate);

        Raise(0, 0, 0.5f, 5);
        TradeFee fee = SiteServices.FeeAt(_registry, nest, _rules);
        Assert.AreEqual(Account(0), fee.Recipient);
        Assert.AreEqual(_rules.PostFee, fee.Rate);
        Assert.Less(_rules.PostFee, _rules.NestFee);

        Raise(0, 100, 0.5f, 5);
        Assert.AreSame(_registry[0], SiteServices.PostAt(_registry, new float2(100f, 0f), _rules), "outside every nest");
        Assert.IsTrue(SiteServices.CanTradeAt(_registry, new float2(100f, 0f), _rules));
        Assert.IsFalse(SiteServices.CanTradeAt(_registry, new float2(200f, 0f), _rules));
    }

    [Test]
    public void TheHouseOfAMachineIsThePostThenTheNestThenTheVault()
    {
        Assert.AreEqual(Account(1), SiteServices.HouseAt(_registry, new float2(51f, 0f), _rules), "a nest without a post");
        Assert.AreEqual(MoneyAccounts.Vault, SiteServices.HouseAt(_registry, new float2(200f, 0f), _rules), "the wild");

        Raise(0, 44, 0.5f, 5);
        Assert.AreEqual(Account(0), SiteServices.HouseAt(_registry, new float2(44f, 0f), _rules), "a post stands in a foreign nest");
        Assert.AreEqual(Account(1), SiteServices.HouseAt(_registry, new float2(54f, 0f), _rules), "beside the post");
    }

    [Test]
    public void ACustomerPaysTheOwnerOfThePostAndNoMoneyIsMade()
    {
        Raise(0, 0, 0.5f, 5);
        long stock = _economy.Accounts.Stock;
        long owner = Money(Account(0));

        Trade(Account(1), Player, SiteServices.FeeAt(_registry, float2.zero, _rules));

        Assert.AreEqual(owner + 10, Money(Account(0)));
        Assert.AreEqual(10, _registry[0].Stats.PostIncome);
        Assert.AreEqual(5000 - 1010, Money(Player));
        Assert.AreEqual(stock, _economy.Accounts.Stock);
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(stock));
        Assert.AreEqual(0, Money(MoneyAccounts.Escrow));
    }

    [Test]
    public void TheOwnerPaysNothingAtItsOwnPost()
    {
        Raise(0, 0, 0.5f, 5);
        long owner = Money(Account(0));

        Trade(Account(1), Account(0), SiteServices.FeeAt(_registry, float2.zero, _rules));

        Assert.AreEqual(owner - 1000, Money(Account(0)));
        Assert.AreEqual(0, _registry[0].Stats.PostIncome);
    }

    [Test]
    public void ADecayedSiteLosesTheService()
    {
        var site = Raise(0, 0, 0.5f, 3);
        Assert.IsNotNull(SiteServices.PostAt(_registry, float2.zero, _rules));

        site.MarkGone(0);

        Assert.IsNull(SiteServices.PostAt(_registry, float2.zero, _rules));
        long vault = Money(MoneyAccounts.Vault);
        Trade(Account(1), Player, SiteServices.FeeAt(_registry, float2.zero, _rules));
        Assert.AreEqual(vault + 20, Money(MoneyAccounts.Vault));
        Assert.AreEqual(0, _registry[0].Stats.PostIncome);
    }

    [Test]
    public void TheFeeOfAnExtinctOwnerGoesToTheVault()
    {
        Raise(0, 0, 0.5f, 5);
        _economy.Exchange.Place(Player, Toadstool, OrderSide.Buy, 1, 1000, 0d, out _, out _,
            SiteServices.FeeAt(_registry, float2.zero, _rules));
        _economy.ColonyExtinct(_registry[0]);
        long vault = Money(MoneyAccounts.Vault);

        _economy.Exchange.Place(Account(1), Toadstool, OrderSide.Sell, 1, 1000, 0d, out _, out _, new TradeFee(MoneyAccounts.Vault, 0f));

        Assert.AreEqual(0, Money(Account(0)));
        Assert.AreEqual(vault + 10, Money(MoneyAccounts.Vault));
        Assert.AreEqual(0, Money(MoneyAccounts.Escrow));
    }

    [Test]
    public void AGuestIsOnlyOfAForeignCivilNest()
    {
        Assert.AreSame(_registry[0], SiteServices.HostAt(_registry, _registry[1], float2.zero));
        Assert.AreSame(_registry[0], SiteServices.HostAt(_registry, null, float2.zero));
        Assert.IsNull(SiteServices.HostAt(_registry, _registry[0], float2.zero));
        Assert.IsNull(SiteServices.HostAt(_registry, _registry[1], new float2(25f, 0f)));
    }

    [Test]
    public void APlayerAndAColonyPayTheSameFeeForTheSameStay()
    {
        ColonyState host = _registry[0];
        var player = new GuestRest();
        var agent = new GuestRest();
        long playerMoney = Money(Player), colonyMoney = Money(Account(1)), hostMoney = Money(Account(0));

        for (int i = 0; i < 10; i++)
        {
            Assert.IsTrue(player.Step(_economy, host, Player, 1f, _rules));
            Assert.IsTrue(agent.Step(_economy, host, Account(1), 1f, _rules));
        }

        // Ten seconds at one fee per five seconds, in advance.
        Assert.AreEqual(playerMoney - 2 * _rules.GuestRestFee, Money(Player));
        Assert.AreEqual(colonyMoney - 2 * _rules.GuestRestFee, Money(Account(1)));
        Assert.AreEqual(hostMoney + 4 * _rules.GuestRestFee, Money(Account(0)));
        Assert.AreEqual(4 * _rules.GuestRestFee, host.Stats.RestIncome);
    }

    [Test]
    public void WithoutPaymentThereIsNoService()
    {
        var rest = new GuestRest();
        _economy.Join(-2, 0, 0);
        long hostMoney = Money(Account(0));

        Assert.IsFalse(rest.Step(_economy, _registry[0], -2, 1f, _rules), "no money");
        Assert.IsFalse(rest.Step(_economy, null, Player, 1f, _rules), "no host");
        Assert.IsFalse(rest.Step(null, _registry[0], Player, 1f, _rules), "no economy");
        Assert.IsFalse(rest.Step(_economy, _registry[0], Account(0), 1f, _rules), "a member is not a guest");

        Assert.AreEqual(hostMoney, Money(Account(0)));
        Assert.AreEqual(0, _registry[0].Stats.RestIncome);
    }

    [Test]
    public void NothingIsChargedWhileThereIsNothingToHeal()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);

        stats.Hp = 100f;
        stats.En = 90f;
        Assert.IsFalse(CreatureCore.CanHeal(stats, in r));

        stats.Hp = 40f;
        Assert.IsTrue(CreatureCore.CanHeal(stats, in r));

        stats.En = r.StarvationThreshold + r.RestMinEnergyReserve;
        Assert.IsFalse(CreatureCore.CanHeal(stats, in r));
    }
}
