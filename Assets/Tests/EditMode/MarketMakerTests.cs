using NUnit.Framework;

[Category("Core")]
public class MarketMakerTests
{
    private SimulationRules _rules;
    private MoneyAccounts _accounts;
    private ExchangeService _exchange;
    private MarketMaker _maker;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _accounts = new MoneyAccounts();
        _exchange = new ExchangeService(_accounts, _rules);
        _maker = new MarketMaker(_exchange, _accounts, _rules);
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static long Price(float average, float density) => MarketMaker.ReferencePrice(100, average, density, 0.5f, 0.25f, 4f);

    [Test]
    public void ScarcityRaisesThePriceAndAbundanceLowersItInsideTheBounds()
    {
        Assert.AreEqual(100, Price(2f, 2f));
        Assert.AreEqual(200, Price(2f, 0.5f));
        Assert.AreEqual(50, Price(2f, 8f));
        Assert.AreEqual(400, Price(2f, 0f));
        Assert.AreEqual(25, Price(2f, 1000f));
        Assert.AreEqual(100, Price(0f, 0f), "a good nobody has seen keeps its base price");
        Assert.AreEqual(1, MarketMaker.ReferencePrice(1, 1f, 100f, 1f, 0.01f, 4f));
    }

    private int Open(OrderSide side) => _exchange.Book.Side(_rules.GoodAt(0).objectId, side).Count;

    [Test]
    public void AnEmptyVaultStopsBuyingAndAnEmptyStockStopsSelling()
    {
        _maker.Quote(0, 100, 0d);
        Assert.AreEqual(0, Open(OrderSide.Buy));
        Assert.AreEqual(0, Open(OrderSide.Sell));

        _accounts.Mint(MoneyAccounts.Vault, 200);
        _maker.Stock.Add(_rules.GoodAt(0).objectId, 3);
        _maker.Quote(0, 100, 0d);

        Assert.AreEqual(1, Open(OrderSide.Buy));
        Assert.AreEqual(1, Open(OrderSide.Sell));
        Assert.AreEqual(200 - 2 * 90, _accounts.BalanceOf(MoneyAccounts.Vault), "two units at 90 are all the vault can pay for");
        Assert.AreEqual(0, _maker.Stock.Of(_rules.GoodAt(0).objectId));
    }

    [Test]
    public void ANewQuoteReplacesTheOldOneAndCreatesNothing()
    {
        int good = _rules.GoodAt(0).objectId;
        _accounts.Mint(MoneyAccounts.Vault, 10_000);
        _maker.Stock.Add(good, 3);
        for (int i = 0; i < 5; i++) _maker.Quote(0, 100 + i * 10, i);

        Assert.AreEqual(1, Open(OrderSide.Buy));
        Assert.AreEqual(1, Open(OrderSide.Sell));
        Assert.AreEqual(10_000, _accounts.BalanceOf(MoneyAccounts.Vault) + _exchange.EscrowedMoney(MoneyAccounts.Vault));
        var held = new GoodsBag();
        _exchange.EscrowedGoods(MoneyAccounts.Vault, held);
        Assert.AreEqual(3, held.Of(good) + _maker.Stock.Of(good));
    }
}
