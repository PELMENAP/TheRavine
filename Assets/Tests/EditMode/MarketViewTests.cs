using System;
using NUnit.Framework;

using TheRavine.EntityControl;

[Category("Core")]
public class MarketViewTests : RussianUiTests
{
    private static PriceBucket Trade(long min, long price, long max, long volume)
        => new() { Price = price, Min = min, Max = max, Volume = volume };

    [Test]
    public void TheChartSpansTheTradedRange()
    {
        var history = new[] { new PriceBucket(), Trade(4, 5, 8, 2), Trade(6, 10, 12, 6) };

        Assert.IsTrue(MarketView.TryRange(history, out long low, out long high));
        Assert.AreEqual(4, low, "a bucket before the first trade does not stretch the scale");
        Assert.AreEqual(12, high);
        Assert.AreEqual(0f, MarketView.Height(4, low, high));
        Assert.AreEqual(1f, MarketView.Height(12, low, high));
        Assert.AreEqual(0.25f, MarketView.Height(6, low, high));
        Assert.AreEqual(6, MarketView.MaxVolume(history));
        Assert.AreEqual(0.5f, MarketView.Along(1, 3));
    }

    [Test]
    public void AnEmptyHistoryHasNoRange()
    {
        foreach (var history in new[] { null, Array.Empty<PriceBucket>(), new[] { new PriceBucket(), new PriceBucket() } })
        {
            Assert.IsFalse(MarketView.TryRange(history, out long low, out long high));
            Assert.AreEqual(0, low);
            Assert.AreEqual(0, high);
            Assert.AreEqual(0, MarketView.MaxVolume(history));
        }
        Assert.AreEqual(0f, MarketView.Share(0, 0));
        Assert.AreEqual("—", MarketView.Price(0));
    }

    [Test]
    public void AFlatPriceRunsThroughTheMiddle()
    {
        var history = new[] { Trade(7, 7, 7, 1), Trade(7, 7, 7, 0), Trade(7, 7, 7, 0) };

        Assert.IsTrue(MarketView.TryRange(history, out long low, out long high));
        Assert.AreEqual(7, low);
        Assert.AreEqual(7, high);
        foreach (PriceBucket bucket in history) Assert.AreEqual(0.5f, MarketView.Height(bucket.Price, low, high));
    }

    [Test]
    public void TheFormStaysInsideItsBoundsAndOpensAtTheBestOffer()
    {
        Assert.AreEqual(1, MarketView.Step(1, -1, false, 1, 64));
        Assert.AreEqual(11, MarketView.Step(1, 1, true, 1, 64));
        Assert.AreEqual(64, MarketView.Step(60, 1, true, 1, 64));

        var bids = new[] { new DepthLevel { Price = 4, Quantity = 2 }, new DepthLevel { Price = 3, Quantity = 5 } };
        var asks = new[] { new DepthLevel { Price = 6, Quantity = 1 } };
        Assert.AreEqual(6, MarketView.StartPrice(OrderSide.Buy, bids, asks, 5));
        Assert.AreEqual(4, MarketView.StartPrice(OrderSide.Sell, bids, asks, 5));
        Assert.AreEqual(5, MarketView.StartPrice(OrderSide.Buy, bids, Array.Empty<DepthLevel>(), 5));
        Assert.AreEqual(1, MarketView.StartPrice(OrderSide.Sell, null, null, 0));
        Assert.AreEqual(7, MarketView.Total(bids));
        Assert.AreEqual("К оплате 1020, сбор 20", MarketView.Total(OrderSide.Buy, 2, 500, 0.02f));
        Assert.AreEqual("К получению 980, сбор 20", MarketView.Total(OrderSide.Sell, 2, 500, 0.02f));
    }

    [Test]
    public void EveryRefusalSaysItsReason()
    {
        foreach (MarketResult result in Enum.GetValues(typeof(MarketResult)))
        {
            string text = MarketView.Refusal(result);
            Assert.IsNotEmpty(text, result.ToString());
            StringAssert.DoesNotContain("!", text);
            if (result != MarketResult.NotReady) Assert.AreNotEqual(MarketView.Refusal(MarketResult.NotReady), text, result.ToString());
        }
        Assert.AreEqual("Вы вне места торговли", MarketView.Refusal(MarketResult.NotAtNest));
        Assert.AreEqual("Не хватает денег", MarketView.Refusal(MarketResult.NoMoney));
    }

    [Test]
    public void ThePanelIsReadOnlyAwayFromATradingPlaceAndSaysWhy()
    {
        Assert.AreEqual(string.Empty, MarketView.ReadOnlyReason(MarketResult.Resting));
        Assert.AreEqual("Для сделок подойдите к месту торговли", MarketView.ReadOnlyReason(MarketResult.NotAtNest));
        Assert.AreEqual("Только просмотр, тело погибло", MarketView.ReadOnlyReason(MarketResult.Dead));
        Assert.AreEqual("Только просмотр, биржа пока недоступна", MarketView.ReadOnlyReason(MarketResult.NotReady));
    }

    [Test]
    public void ScarcityComparesTheWorldWithItsOwnAverage()
    {
        Assert.IsEmpty(MarketView.Scarcity(1f, 0f));
        string rare = MarketView.Scarcity(0.5f, 1f), usual = MarketView.Scarcity(1f, 1f), plenty = MarketView.Scarcity(2f, 1f);
        Assert.AreNotEqual(rare, usual);
        Assert.AreNotEqual(plenty, usual);
        Assert.AreNotEqual(rare, plenty);
    }

    [Test]
    public void MarketTabWrapsExchangeAndDealsAndLocalizesKnownGoods()
    {
        string topTab = System.Array.Find(WindowTab.All, t => t.Action == HintAction.Market).Name;
        string exchangeSubTab = DealPanelView.TabName(DealTab.Count);
        Assert.AreEqual("Рынок", topTab);
        Assert.AreEqual("Биржа", exchangeSubTab);
        Assert.AreNotEqual(topTab, exchangeSubTab);

        Assert.AreEqual("Мухомор", MarketPanel.ResolveGoodName("Toadstool", "Toadstool", 12));
        Assert.AreEqual("Белый гриб", MarketPanel.ResolveGoodName("Porchini", "Porchini", 13));
        Assert.AreEqual("Рыжик", MarketPanel.ResolveGoodName("Saffron", "Saffron", 37));
        Assert.AreEqual("Каменный блок", MarketPanel.ResolveGoodName("SolidBlock", "SolidBlock", 40));
        Assert.AreEqual("Fallback Title", MarketPanel.ResolveGoodName("UnknownItem", "Fallback Title", 99));
        Assert.AreEqual("UnknownItem", MarketPanel.ResolveGoodName("UnknownItem", "", 99));
        Assert.AreEqual("#99", MarketPanel.ResolveGoodName("", "", 99));
    }

    [Test]
    public void TimeSpanFormatsMinutesAndHoursAndRejectsInvalidValues()
    {
        Assert.AreEqual(string.Empty, MarketView.TimeSpan(0, 60f));
        Assert.AreEqual(string.Empty, MarketView.TimeSpan(10, 0f));
        Assert.AreEqual(string.Empty, MarketView.TimeSpan(10, float.NaN));
        StringAssert.Contains("15:00", MarketView.TimeSpan(15, 60f));
        StringAssert.Contains("1:00:00", MarketView.TimeSpan(60, 60f));
    }
}
