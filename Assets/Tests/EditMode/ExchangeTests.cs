using System.Collections.Generic;
using NUnit.Framework;
using Random = System.Random;

[Category("Core")]
public class ExchangeTests
{
    private const int Good = 12;
    private const int Block = 40;
    private const int Buyer = -1;
    private const int A = 1, B = 2, C = 3;

    private sealed class Party : ITradeParty
    {
        public readonly GoodsBag Stock = new();
        public readonly List<(int lot, LotEnd end)> Ended = new();

        public bool TryEscrow(int good, int quantity) => Stock.TryRemove(good, quantity);
        public void Receive(int good, int quantity) => Stock.Add(good, quantity);
        public void LotEnded(in BookLot lot, LotEnd end) => Ended.Add((lot.Id, end));
    }

    private SimulationRules _rules;
    private MoneyAccounts _accounts;
    private ExchangeService _exchange;
    private readonly Dictionary<int, Party> _parties = new();

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _accounts = new MoneyAccounts();
        _exchange = new ExchangeService(_accounts, _rules);
        _parties.Clear();
        foreach (int owner in new[] { Buyer, A, B, C })
        {
            var party = new Party();
            party.Stock.Add(Good, 20);
            party.Stock.Add(Block, 20);
            _parties.Add(owner, party);
            _exchange.Attach(owner, party);
            _accounts.Mint(owner, 10_000);
        }
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private OrderResult Place(int owner, OrderSide side, int quantity, long price, out int lot, double now = 0d)
        => _exchange.Place(owner, Good, side, quantity, price, now, out lot, out _);

    [Test]
    public void TheBestPriceThenTheOlderLotFillsFirstAtTheirOwnPrice()
    {
        Place(A, OrderSide.Sell, 5, 1000, out int fromA);
        Place(B, OrderSide.Sell, 3, 900, out _);
        Place(C, OrderSide.Sell, 3, 900, out _);

        var result = _exchange.Place(Buyer, Good, OrderSide.Buy, 8, 1000, 0d, out _, out int filled);

        Assert.AreEqual(OrderResult.Filled, result);
        Assert.AreEqual(8, filled);
        Assert.AreEqual(28, _parties[Buyer].Stock.Of(Good));
        // 3 and 3 at 900, 2 at 1000; each side pays 2% of each fill and the unused reserve of the buyer returns.
        Assert.AreEqual(10_000 - 7400 - 148, _accounts.BalanceOf(Buyer));
        Assert.AreEqual(10_000 + 2700 - 54, _accounts.BalanceOf(B));
        Assert.AreEqual(10_000 + 2700 - 54, _accounts.BalanceOf(C));
        Assert.AreEqual(10_000 + 2000 - 40, _accounts.BalanceOf(A));
        Assert.AreEqual(296, _accounts.BalanceOf(MoneyAccounts.Vault));
        Assert.AreEqual(0, _accounts.BalanceOf(MoneyAccounts.Escrow));
        CollectionAssert.AreEqual(new[] { (fromA, LotEnd.Cancelled) }, CancelAndReadEnds(A, fromA));
        Assert.AreEqual(18, _parties[A].Stock.Of(Good), "three units came back with the cancelled rest");
    }

    private List<(int, LotEnd)> CancelAndReadEnds(int owner, int lot)
    {
        Assert.IsTrue(_exchange.Cancel(owner, lot));
        return _parties[owner].Ended;
    }

    [Test]
    public void AnIncomingSellTradesAtThePriceOfTheRestingBuy()
    {
        Place(Buyer, OrderSide.Buy, 2, 500, out _);
        Assert.AreEqual(OrderResult.Filled, Place(A, OrderSide.Sell, 2, 100, out _));

        Assert.AreEqual(10_000 - 1000 - 20, _accounts.BalanceOf(Buyer));
        Assert.AreEqual(10_000 + 1000 - 20, _accounts.BalanceOf(A));
    }

    [Test]
    public void ExpiryAndCancelReturnTheEscrowAndAreDifferentEvents()
    {
        Place(A, OrderSide.Sell, 4, 900, out int sell);
        Place(Buyer, OrderSide.Buy, 4, 100, out int buy);
        Assert.AreEqual(16, _parties[A].Stock.Of(Good));
        Assert.AreEqual(10_000 - 408, _accounts.BalanceOf(Buyer), "the fee is reserved with the price");
        Assert.IsFalse(_exchange.Cancel(B, sell), "only the owner cancels");

        Assert.IsTrue(_exchange.Cancel(Buyer, buy));
        _exchange.Step(_rules.LotLifetime - 1d);
        Assert.AreEqual(0, _parties[A].Ended.Count);
        _exchange.Step(_rules.LotLifetime);

        Assert.AreEqual(20, _parties[A].Stock.Of(Good));
        Assert.AreEqual(10_000, _accounts.BalanceOf(Buyer));
        CollectionAssert.AreEqual(new[] { (sell, LotEnd.Expired) }, _parties[A].Ended);
        CollectionAssert.AreEqual(new[] { (buy, LotEnd.Cancelled) }, _parties[Buyer].Ended);
    }

    [Test]
    public void AnOwnerNeverTradesWithItself()
    {
        Place(A, OrderSide.Sell, 5, 100, out _);
        Assert.AreEqual(OrderResult.Resting, Place(A, OrderSide.Buy, 5, 120, out _));
        Assert.AreEqual(0, _exchange.Trades);

        Place(B, OrderSide.Buy, 2, 100, out _);
        Assert.AreEqual(1, _exchange.Trades);
        Assert.AreEqual(22, _parties[B].Stock.Of(Good));
    }

    [Test]
    public void AnOrderOutsideTheRulesIsRefusedAndTakesNothing()
    {
        Assert.AreEqual(OrderResult.BadGood, _exchange.Place(A, 9999, OrderSide.Sell, 1, 5, 0d, out _, out _));
        Assert.AreEqual(OrderResult.BadPrice, Place(A, OrderSide.Sell, 1, 0, out _));
        Assert.AreEqual(OrderResult.BadPrice, Place(A, OrderSide.Sell, 1, _rules.MaxOrderPrice + 1, out _));
        Assert.AreEqual(OrderResult.BadQuantity, Place(A, OrderSide.Sell, 0, 5, out _));
        Assert.AreEqual(OrderResult.NoStock, Place(A, OrderSide.Sell, 21, 5, out _));
        Assert.AreEqual(OrderResult.NoMoney, Place(A, OrderSide.Buy, 20, 600, out _));
        Assert.AreEqual(OrderResult.Closed, Place(77, OrderSide.Buy, 1, 5, out _));
        for (int i = 0; i < _rules.MaxLotsPerOwnerPerGood; i++) Assert.AreEqual(OrderResult.Resting, Place(A, OrderSide.Sell, 1, 500 + i, out _));
        Assert.AreEqual(OrderResult.TooManyLots, Place(A, OrderSide.Sell, 1, 5, out _));

        Assert.AreEqual(10_000, _accounts.BalanceOf(A));
        Assert.AreEqual(20 - _rules.MaxLotsPerOwnerPerGood, _parties[A].Stock.Of(Good));
    }

    [Test]
    public void DetachingAnOwnerCancelsItsLots()
    {
        Place(A, OrderSide.Sell, 5, 900, out _);
        Place(A, OrderSide.Buy, 2, 100, out _);

        _exchange.Detach(A);

        Assert.AreEqual(20, _parties[A].Stock.Of(Good));
        Assert.AreEqual(10_000, _accounts.BalanceOf(A));
        Assert.AreEqual(OrderResult.Closed, Place(A, OrderSide.Sell, 1, 5, out _));
    }

    [Test]
    [Category("Fuzz")]
    public void RandomOrdersConserveGoodsAndMoney()
    {
        var random = new Random(99);
        int[] owners = { Buyer, A, B, C };
        int[] goods = { Good, Block };
        long money = _accounts.Stock;
        var lots = new List<(int owner, int lot)>();
        var held = new GoodsBag();
        double now = 0d;

        for (int i = 0; i < 3000; i++)
        {
            int owner = owners[random.Next(owners.Length)];
            switch (random.Next(8))
            {
                case 0 when lots.Count > 0:
                    var (by, lot) = lots[random.Next(lots.Count)];
                    _exchange.Cancel(by, lot);
                    break;
                case 1:
                    now += random.Next(0, 200);
                    _exchange.Step(now);
                    break;
                default:
                    var side = random.Next(2) == 0 ? OrderSide.Buy : OrderSide.Sell;
                    _exchange.Place(owner, goods[random.Next(goods.Length)], side, random.Next(1, 8), random.Next(1, 60), now, out int id, out _);
                    if (id > 0) lots.Add((owner, id));
                    break;
            }

            long escrow = 0;
            held.Clear();
            foreach (int each in owners)
            {
                escrow += _exchange.EscrowedMoney(each);
                _exchange.EscrowedGoods(each, held);
                _parties[each].Stock.CopyTo(held);
            }
            Assert.AreEqual(escrow, _accounts.BalanceOf(MoneyAccounts.Escrow), $"operation {i}");
            Assert.AreEqual(money, _accounts.Stock, $"operation {i}");
            foreach (int good in goods) Assert.AreEqual(20 * owners.Length, held.Of(good), $"good {good}, operation {i}");
        }
        Assert.Greater(_exchange.Trades, 100);
    }
}
