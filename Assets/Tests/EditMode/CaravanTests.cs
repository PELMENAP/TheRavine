using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class CaravanTests
{
    private const int Guardian = 5;
    private const int Raider = 6;
    private static readonly int Player = CodexAuthor.ForPlayer(1);

    // Guards stand wherever the caravan is; land with x above Wall cannot be crossed.
    private sealed class FakeWorld : ICaravanWorld
    {
        public int[] Near = new int[0];
        public float Wall = float.MaxValue;
        public float2 RockAt;
        public float RockRadius;
        // A wall across the way with one gate far aside; a caravan that only feels its way never finds it.
        public float FenceAt = float.MaxValue;
        public float GateAt;
        public int Recruited;

        public float Speed(float2 from, float2 to)
            => to.x > Wall || math.distance(to, RockAt) < RockRadius || (math.abs(to.x - FenceAt) < 3f && math.abs(to.y - GateAt) > 4f) ? 0f : 1f;

        public int Bodies(float2 position, float radius, int[] accounts)
        {
            Near.CopyTo(accounts, 0);
            return Near.Length;
        }

        public int Recruit(float2 position, float radius, int count, int[] excluded, int excludedCount) => Recruited += count;
        public void Follow(int account, float2 position) { }
    }

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;
    private EnergyLedger _ledger;
    private FakeWorld _world;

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
        Set("caravansEnabled", true);
        Set("nestStorageNorm", 200f);
        Set("nestRaidPortion", 10f);
        _registry = new ColonyRegistry();
        _registry.Add(float2.zero, null, 8).AddMember(new EntityModel());
        _registry.Add(new float2(40f, 0f), null, 8).AddMember(new EntityModel());
        _economy = NewEconomy(null, true);
        _world = new FakeWorld();
        _ledger = new EnergyLedger();
        _economy.Caravans.World = _world;
        _economy.Caravans.Energy = _ledger;
        Seller.Nest.Storage = 300f;
        Buyer.Nest.Storage = 0f;
        _economy.Accounts.Mint(Account(Buyer), 1000);
        _economy.Accounts.Mint(Player, 2000);
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private ColonyState Seller => _registry[0];
    private ColonyState Buyer => _registry[1];
    private CaravanTrade Trade => _economy.Caravans;
    private static int Account(ColonyState colony) => WorldEconomy.AccountOf(colony);
    private long Balance(int id) => _economy.Accounts.BalanceOf(id);
    private float FoodEverywhere => Seller.Nest.Storage + Buyer.Nest.Storage + Trade.FoodInTransit;

    private void Conserved() => Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));

    private WorldEconomy NewEconomy(TheRavine.Base.EconomySave save, bool founded)
    {
        var economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(economy.Load(save));
        economy.Bind(founded);
        return economy;
    }

    private int Order(int payer, float amount = 50f, long price = 100)
    {
        Assert.AreEqual(DealResult.Ok, Trade.Order(payer, Buyer, Seller, CargoKind.Food, amount, price, out int id));
        return id;
    }

    private void Travel(int steps = 200)
    {
        for (int i = 0; i < steps && Trade.Count > 0; i++) Trade.Step(1f, _registry);
    }

    [Test]
    public void CargoLeavesAtOnce_ArrivesLater_AndTheSellerIsPaid()
    {
        long seller = Balance(Account(Seller)), buyer = Balance(Account(Buyer));
        _economy.Accounts.Mint(Account(Seller), 10);
        Order(Account(Buyer));
        Assert.AreEqual(250f, Seller.Nest.Storage);
        Assert.AreEqual(0f, Buyer.Nest.Storage);
        Assert.AreEqual(300f, FoodEverywhere);
        Assert.AreEqual(buyer - 100, Balance(Account(Buyer)));

        Travel();
        Assert.AreEqual(50f, Buyer.Nest.Storage);
        Assert.AreEqual(300f, FoodEverywhere);
        // The unspent guard fund returns, so the seller ends with the whole price.
        Assert.AreEqual(seller + 110, Balance(Account(Seller)));
        Assert.AreEqual(0f, _ledger.Flows.CaravanOut);
        Conserved();
    }

    [Test]
    public void ABittenCargo_PaysOnlyForWhatArrives()
    {
        long buyer = Balance(Account(Buyer)), seller = Balance(Account(Seller));
        Order(Account(Buyer));
        Assert.AreEqual(10f, Trade.Bite(float2.zero, -1, Raider, 10f));
        Travel();
        Assert.AreEqual(40f, Buyer.Nest.Storage);
        Assert.AreEqual(seller + 80, Balance(Account(Seller)));
        Assert.AreEqual(buyer - 80, Balance(Account(Buyer)));
        Conserved();
    }

    [Test]
    public void TheTwoColoniesAndThePayer_DoNotRaid_EveryoneElseByOneLaw()
    {
        Order(Player, 100f);
        Assert.AreEqual(0f, Trade.Bite(float2.zero, Buyer.ColonyId, Raider, 10f));
        Assert.AreEqual(0f, Trade.Bite(float2.zero, Seller.ColonyId, Raider, 10f));
        Assert.AreEqual(0f, Trade.Bite(float2.zero, -1, Player, 10f));
        Assert.AreEqual(10f, Trade.Bite(float2.zero, -1, Raider, 10f));
        Assert.AreEqual(10f, Trade.Bite(float2.zero, -1, CodexAuthor.ForPlayer(2), 10f));
        Assert.AreEqual(10f, Trade.Bite(float2.zero, -1, 0, 10f));
        Assert.AreEqual(0f, Trade.Bite(new float2(100f, 0f), -1, Raider, 10f));
    }

    [Test]
    public void DeadBuyer_TheCargoReturns()
    {
        Order(Account(Buyer));
        Travel(5);
        long vault = Balance(MoneyAccounts.Vault);
        long treasury = Balance(Account(Buyer));
        _economy.ColonyExtinct(Buyer);
        Travel();
        Assert.AreEqual(300f, Seller.Nest.Storage);
        Assert.AreEqual(vault + treasury + 100, Balance(MoneyAccounts.Vault));
        Assert.AreEqual(1, Trade.Returned);
        Conserved();
    }

    [Test]
    public void DeadSeller_TheCargoGoesOn_AndItsDueStaysWithTheVault()
    {
        Order(Account(Buyer));
        _economy.ColonyExtinct(Seller);
        long vault = Balance(MoneyAccounts.Vault);
        Travel();
        Assert.AreEqual(50f, Buyer.Nest.Storage);
        Assert.Greater(Balance(MoneyAccounts.Vault), vault);
        Assert.AreEqual(1, Trade.Arrived);
        Conserved();
    }

    [Test]
    public void BothGone_TheCargoIsLostOnce()
    {
        Order(Player);
        _economy.ColonyExtinct(Seller);
        _economy.ColonyExtinct(Buyer);
        Travel();
        Assert.AreEqual(0, Trade.Count);
        Assert.AreEqual(50f, _ledger.Flows.CaravanOut);
        Assert.AreEqual(2000, Balance(Player));
        Conserved();
    }

    [Test]
    public void AnObstacleIsPassed_AndAWallTurnsTheCaravanBack()
    {
        _world.RockAt = new float2(20f, 0f);
        _world.RockRadius = 4f;
        Order(Account(Buyer));
        Travel();
        Assert.AreEqual(50f, Buyer.Nest.Storage);

        _world.RockRadius = 0f;
        _world.Wall = 10f;
        long buyer = Balance(Account(Buyer));
        Order(Account(Buyer));
        Travel(1000);
        Assert.AreEqual(1, Trade.Returned);
        Assert.AreEqual(buyer, Balance(Account(Buyer)));
        Assert.AreEqual(250f, Seller.Nest.Storage);
        Conserved();
    }

    [Test]
    public void AGateFarAsideIsFound()
    {
        _world.FenceAt = 20f;
        _world.GateAt = 45f;
        Assert.IsTrue(Trade.CanReach(float2.zero, new float2(40f, 0f)));
        Order(Account(Buyer));
        Travel();
        Assert.AreEqual(1, Trade.Arrived);
        Assert.AreEqual(50f, Buyer.Nest.Storage);

        _world.GateAt = 1000f;
        Assert.IsFalse(Trade.CanReach(float2.zero, new float2(40f, 0f)));
    }

    [Test]
    public void GuardsBluntTheBite_AndArePaidOnTheWayAndOnArrival()
    {
        _world.Near = new[] { Guardian };
        int id = Order(Account(Buyer));
        Assert.AreEqual(DealResult.Ok, Trade.Sponsor(Player, id, 790));
        Trade.Step(1f, _registry);
        Assert.Greater(_world.Recruited, 0);
        Assert.AreEqual(8f, Trade.Bite(Trade.At(0).Position, -1, Raider, 10f), 1e-4f);

        Travel(10);
        long onTheWay = Balance(Guardian);
        Assert.Greater(onTheWay, 0);
        Travel();
        // Of one slot's 200: half by the way covered, half by the cargo kept.
        Assert.That(Balance(Guardian), Is.InRange(onTheWay + 50, 200));
        Assert.Greater(Balance(Player), 2000 - 790);
        Conserved();
    }

    [Test]
    public void ARaidingGuard_AndAnAbsentOne_GetNothingMore()
    {
        _world.Near = new[] { Guardian };
        int id = Order(Account(Buyer));
        Trade.Sponsor(Player, id, 790);
        Travel(5);
        long paid = Balance(Guardian);
        Assert.Greater(Trade.Bite(Trade.At(0).Position, -1, Guardian, 10f), 0f);
        Travel();
        Assert.AreEqual(paid, Balance(Guardian));

        _world.Near = new int[0];
        id = Order(Account(Buyer));
        Trade.Sponsor(Player, id, 400);
        long before = Balance(Player);
        Travel();
        Assert.AreEqual(paid, Balance(Guardian));
        Assert.AreEqual(before + 400, Balance(Player));
        Conserved();
    }

    [Test]
    public void SavedCaravans_Return_AndAPlayersOneIsSavedTurnedBack()
    {
        Order(Account(Buyer));
        long buyer = Balance(Account(Buyer));
        var save = _economy.Capture();
        var loaded = NewEconomy(save, false);
        Assert.AreEqual(1, loaded.Caravans.Count);
        Assert.AreEqual(100, loaded.Caravans.At(0).Price);
        Assert.AreEqual(buyer, loaded.Accounts.BalanceOf(Account(Buyer)));
        Assert.AreEqual(0, loaded.Accounts.Ledger.Residual(loaded.Accounts.Stock));

        Travel();
        Order(Player);
        Assert.AreEqual(2000, _economy.Holdings(Player));
        var caravan = _economy.Capture().caravans[0];
        Assert.IsTrue(caravan.returning);
        Assert.AreEqual(0, caravan.price);
    }

    [Test]
    public void AnUnsoundSavedCaravan_IsDroppedAndMakesNoMoney()
    {
        Order(Account(Buyer));
        var save = _economy.Capture();
        save.caravans[0].price = -5;
        var loaded = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(loaded.Load(save));
        Assert.IsTrue(loaded.PartsRejected);
        Assert.AreEqual(0, loaded.Caravans.Count);
        Assert.AreEqual(0, loaded.Accounts.Ledger.Residual(loaded.Accounts.Stock));
    }

    [Test]
    public void OrdersNeedASurplusAndMoney()
    {
        Seller.Nest.Storage = 150f;
        Assert.AreEqual(DealResult.NoGoods, Trade.Order(Player, Buyer, Seller, CargoKind.Food, 51f, 10, out _));
        Assert.AreEqual(DealResult.NoGoods, Trade.Order(Player, Buyer, Seller, CargoKind.Stone, 1f, 10, out _));
        Assert.AreEqual(DealResult.NoMoney, Trade.Order(Player, Buyer, Seller, CargoKind.Food, 10f, 5000, out _));
        Assert.AreEqual(DealResult.NoColony, Trade.Order(Player, Buyer, Buyer, CargoKind.Food, 10f, 10, out _));
        Assert.AreEqual(150f, Seller.Nest.Storage);

        Set("caravansEnabled", false);
        Assert.AreEqual(DealResult.Closed, Trade.Order(Player, Buyer, Seller, CargoKind.Food, 10f, 10, out _));
    }

    [Test]
    public void SnapshotCodec_RoundTrips_AndRejectsMalformed()
    {
        var buffer = new byte[CaravanSnapshotCodec.MaxMessageSize];
        var sent = new CaravanSnapshotCodec.Entry
        {
            Id = 3, Position = new float2(-12.5f, 40f), Cargo = 17f, Kind = CargoKind.Stone, Guards = 2,
        };
        CaravanSnapshotCodec.WriteEntry(buffer, 0, in sent);
        CaravanSnapshotCodec.WriteHeader(buffer, 1, 1000);
        int length = CaravanSnapshotCodec.HeaderSize + CaravanSnapshotCodec.EntrySize;

        Assert.IsTrue(CaravanSnapshotCodec.TryReadHeader(buffer, length, out int count, out int ttl));
        Assert.AreEqual(1, count);
        Assert.AreEqual(1000, ttl);
        Assert.IsTrue(CaravanSnapshotCodec.TryReadEntry(buffer, 0, out var read));
        Assert.AreEqual(sent.Position, read.Position);
        Assert.AreEqual(sent.Cargo, read.Cargo);
        Assert.AreEqual(sent.Kind, read.Kind);
        Assert.AreEqual(sent.Guards, read.Guards);

        Assert.IsFalse(CaravanSnapshotCodec.TryReadHeader(buffer, length - 1, out _, out _));
        Assert.IsFalse(CaravanSnapshotCodec.TryReadHeader(buffer, length + 1, out _, out _));
        buffer[1] = 200;
        Assert.IsFalse(CaravanSnapshotCodec.TryReadHeader(buffer, length, out _, out _));
        buffer[1] = 1;
        buffer[0] = 9;
        Assert.IsFalse(CaravanSnapshotCodec.TryReadHeader(buffer, length, out _, out _));

        sent.Kind = CargoKind.Goods;
        CaravanSnapshotCodec.WriteEntry(buffer, 0, in sent);
        Assert.IsTrue(CaravanSnapshotCodec.TryReadEntry(buffer, 0, out read));
        Assert.AreEqual(CargoKind.Goods, read.Kind);

        sent.Cargo = float.NaN;
        CaravanSnapshotCodec.WriteEntry(buffer, 0, in sent);
        Assert.IsFalse(CaravanSnapshotCodec.TryReadEntry(buffer, 0, out _));
        sent.Cargo = 1f;
        sent.Kind = CargoKind.Count;
        CaravanSnapshotCodec.WriteEntry(buffer, 0, in sent);
        Assert.IsFalse(CaravanSnapshotCodec.TryReadEntry(buffer, 0, out _));
    }
}
