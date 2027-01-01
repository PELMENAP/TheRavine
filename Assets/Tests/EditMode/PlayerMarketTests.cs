using NUnit.Framework;
using TheRavine.EntityControl;
using Unity.Mathematics;

[Category("Core")]
public class PlayerMarketTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private MarketResult Check(bool present = true, bool alive = true, bool atNest = true, bool tradable = true,
        OrderSide side = OrderSide.Buy, int quantity = 2, long price = 10, int stock = 5, long balance = 100, bool room = true)
        => PlayerMarket.CheckOrder(present, alive, atNest, tradable, (byte)side, quantity, price, stock, balance, room, _rules);

    [Test]
    public void EveryRefusalNamesItsReason()
    {
        Assert.AreEqual(MarketResult.Resting, Check());
        Assert.AreEqual(MarketResult.NotReady, Check(present: false));
        Assert.AreEqual(MarketResult.Dead, Check(alive: false));
        Assert.AreEqual(MarketResult.NotAtNest, Check(atNest: false));
        Assert.AreEqual(MarketResult.BadGood, Check(tradable: false));
        Assert.AreEqual(MarketResult.BadSide, Check(side: (OrderSide)7));
        Assert.AreEqual(MarketResult.BadQuantity, Check(quantity: 0));
        Assert.AreEqual(MarketResult.BadQuantity, Check(quantity: _rules.MaxOrderQuantity + 1));
        Assert.AreEqual(MarketResult.BadPrice, Check(price: -1));
        Assert.AreEqual(MarketResult.BadPrice, Check(price: long.MaxValue));
        Assert.AreEqual(MarketResult.NoMoney, Check(balance: 19));
        Assert.AreEqual(MarketResult.NoRoom, Check(room: false));
        Assert.AreEqual(MarketResult.NoStock, Check(side: OrderSide.Sell, stock: 1));
        Assert.AreEqual(MarketResult.Resting, Check(side: OrderSide.Sell, balance: 0, room: false));
    }

    [Test]
    public void TradeHappensInsideTheNestOfAnyCivilColony()
    {
        using var colonies = new ColonyRegistry();
        colonies.Add(float2.zero, null, 8);
        var far = colonies.Add(new float2(500f, 0f), null, 8);
        colonies.Add(new float2(1000f, 0f), null, 8, true);

        Assert.IsTrue(PlayerMarket.AtCivilNest(colonies, far.Nest.Position));
        Assert.IsTrue(PlayerMarket.AtCivilNest(colonies, float2.zero));
        Assert.IsFalse(PlayerMarket.AtCivilNest(colonies, new float2(250f, 0f)));
        Assert.IsFalse(PlayerMarket.AtCivilNest(colonies, new float2(1000f, 0f)), "a predator nest is no market");
    }
}
