using System;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

[Category("Core")]
public class MarketViewDataTests
{
    private const int Toadstool = 12;
    private const int Player = -1;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private static PriceBucket Newest(PriceHistory history)
    {
        var buckets = new PriceBucket[history.Capacity + 1];
        int n = history.Read(0, buckets, 0f);
        return buckets[n - 1];
    }

    [Test]
    public void ABucketHoldsTheWeightedPriceTheRangeAndTheVolume()
    {
        var history = new PriceHistory(1, 4, 10f);
        history.Step(0d, null);
        history.Record(0, 10, 2);
        history.Record(0, 16, 1);
        history.Step(10d, null);

        var buckets = new PriceBucket[5];
        Assert.AreEqual(2, history.Read(0, buckets, 0.5f));
        Assert.AreEqual(12, buckets[0].Price);
        Assert.AreEqual(10, buckets[0].Min);
        Assert.AreEqual(16, buckets[0].Max);
        Assert.AreEqual(3, buckets[0].Volume);
        Assert.AreEqual(0.5f, buckets[1].Density);
    }

    [Test]
    public void ABucketWithoutTradesKeepsTheLastPriceAndShowsNoVolume()
    {
        var history = new PriceHistory(1, 4, 10f);
        history.Step(0d, null);
        Assert.AreEqual(0, Newest(history).Price, "nothing was traded yet");

        history.Record(0, 10, 1);
        history.Record(0, 14, 1);
        history.Step(20d, null);

        PriceBucket idle = Newest(history);
        Assert.AreEqual(14, idle.Price);
        Assert.AreEqual(14, idle.Min);
        Assert.AreEqual(14, idle.Max);
        Assert.AreEqual(0, idle.Volume);
    }

    [Test]
    public void TheRingKeepsTheNewestBuckets()
    {
        var history = new PriceHistory(1, 3, 10f);
        history.Step(0d, null);
        for (int i = 1; i <= 5; i++)
        {
            history.Record(0, i, 1);
            history.Step(i * 10d, null);
        }

        var buckets = new PriceBucket[4];
        Assert.AreEqual(3, history.Count);
        Assert.AreEqual(4, history.Read(0, buckets, 0f));
        Assert.AreEqual(3, buckets[0].Price);
        Assert.AreEqual(5, buckets[2].Price);

        history.Step(100_000d, null);
        Assert.AreEqual(3, history.Count, "a long pause fills the ring once");
    }

    private MarketPacket Sample() => new()
    {
        Good = Toadstool,
        Balance = 120,
        Trade = MarketResult.NotAtNest,
        Fee = 0.02f,
        Density = 0.25f,
        Average = 0.5f,
        References = new long[] { 4, 4, 6, 5 },
        History = new[] { new PriceBucket { Price = 5, Min = 4, Max = 6, Volume = 3, Density = 0.25f }, new PriceBucket() },
        Bids = new[] { new DepthLevel { Price = 4, Quantity = 8 }, new DepthLevel { Price = 3, Quantity = 1 } },
        Asks = new[] { new DepthLevel { Price = 6, Quantity = 2 } },
        Own = new[] { new OwnLot { Id = 7, Good = Toadstool, Side = OrderSide.Sell, Price = 9, Quantity = 2 } },
    };

    [Test]
    public void APacketSurvivesTheCodec()
    {
        Assert.IsTrue(MarketPacket.TryDecode(Sample().Encode(), _rules, out var read));

        Assert.AreEqual(Toadstool, read.Good);
        Assert.AreEqual(120, read.Balance);
        Assert.AreEqual(MarketResult.NotAtNest, read.Trade);
        Assert.AreEqual(0.02f, read.Fee);
        CollectionAssert.AreEqual(new long[] { 4, 4, 6, 5 }, read.References);
        Assert.AreEqual(2, read.History.Length);
        Assert.AreEqual(6, read.History[0].Max);
        Assert.AreEqual(3, read.Bids[1].Price);
        Assert.AreEqual(2, read.Asks[0].Quantity);
        Assert.AreEqual(7, read.Own[0].Id);
        Assert.AreEqual(OrderSide.Sell, read.Own[0].Side);
    }

    [Test]
    public void AMalformedPacketIsDropped()
    {
        byte[] good = Sample().Encode();
        Assert.IsFalse(MarketPacket.TryDecode(null, _rules, out _));
        Assert.IsFalse(MarketPacket.TryDecode(Array.Empty<byte>(), _rules, out _));
        Assert.IsFalse(MarketPacket.TryDecode(new byte[MarketPacket.MaxBytes + 1], _rules, out _));
        for (int length = 1; length < good.Length; length++)
            Assert.IsFalse(MarketPacket.TryDecode(good.AsSpan(0, length).ToArray(), _rules, out _), $"cut at {length}");

        var longer = new byte[good.Length + 1];
        good.CopyTo(longer, 0);
        Assert.IsFalse(MarketPacket.TryDecode(longer, _rules, out _));

        AssertDropped(p => p.Good = 9999);
        AssertDropped(p => p.Balance = -1);
        AssertDropped(p => p.Trade = (MarketResult)200);
        AssertDropped(p => p.Density = float.NaN);
        AssertDropped(p => p.Fee = 2f);
        AssertDropped(p => p.References = new long[] { 1 });
        AssertDropped(p => p.References[0] = -1);
        AssertDropped(p => p.History = new PriceBucket[_rules.PriceBucketCount + 2]);
        AssertDropped(p => p.History[0].Max = 4);
        AssertDropped(p => p.History[0].Volume = -1);
        AssertDropped(p => p.Bids[1].Price = 5);
        AssertDropped(p => p.Bids[0].Quantity = 0);
        AssertDropped(p => p.Asks = new[] { new DepthLevel { Price = 6, Quantity = 1 }, new DepthLevel { Price = 6, Quantity = 1 } });
        AssertDropped(p => p.Asks = new DepthLevel[MarketPacket.MaxDepth + 1]);
        AssertDropped(p => p.Own[0].Id = 0);
        AssertDropped(p => p.Own[0].Side = (OrderSide)5);
        AssertDropped(p => p.Own[0].Quantity = 0);
    }

    private void AssertDropped(Action<MarketPacket> spoil)
    {
        var packet = Sample();
        spoil(packet);
        Assert.IsFalse(MarketPacket.TryDecode(packet.Encode(), _rules, out var read));
        Assert.IsNull(read);
    }

    [Test]
    public void ThePacketCarriesTheTradesOfTheGoodAndTheOwnersLots()
    {
        Set("economyEnabled", true);
        using var registry = new ColonyRegistry();
        registry.Add(new float2(0f, 0f), null, 8);
        var economy = new WorldEconomy(registry, _rules);
        economy.Load(null);
        economy.Bind(true);
        economy.Tick(0d);
        int colony = WorldEconomy.AccountOf(registry[0]);
        var party = new Party();
        economy.Exchange.Attach(Player, party);
        economy.Exchange.Attach(colony, party);
        economy.Accounts.Join(Player, 100);

        economy.Exchange.Place(colony, Toadstool, OrderSide.Sell, 3, 5, 0d, out _, out _);
        economy.Exchange.Place(Player, Toadstool, OrderSide.Buy, 2, 5, 0d, out _, out _);
        economy.Exchange.Place(Player, Toadstool, OrderSide.Buy, 4, 2, 0d, out int resting, out _);

        var packet = MarketPacket.Build(economy, _rules, Player, Toadstool, MarketResult.Resting, 0.02f);

        Assert.AreEqual(5, packet.History[packet.History.Length - 1].Price);
        Assert.AreEqual(2, packet.History[packet.History.Length - 1].Volume);
        Assert.AreEqual(1, packet.Asks[0].Quantity);
        Assert.AreEqual(4, packet.Bids[0].Quantity);
        Assert.AreEqual(resting, packet.Own[0].Id);
        Assert.AreEqual(economy.Accounts.BalanceOf(Player), packet.Balance);
        Assert.IsTrue(MarketPacket.TryDecode(packet.Encode(), _rules, out _));
    }

    private sealed class Party : ITradeParty
    {
        public bool TryEscrow(int good, int quantity) => true;
        public void Receive(int good, int quantity) { }
        public void LotEnded(in BookLot lot, LotEnd end) { }
    }
}
