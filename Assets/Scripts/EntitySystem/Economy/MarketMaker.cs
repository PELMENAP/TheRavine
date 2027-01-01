using System;
using Unity.Mathematics;

// Quotes a buy and a sell lot around a reference price that follows the scarcity of the good.
// It trades from the vault and from the stock it bought: it creates neither money nor goods.
public sealed class MarketMaker : ITradeParty
{
    private readonly ExchangeService _exchange;
    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly long[] _reference;
    private readonly int[] _buyLots;
    private readonly int[] _sellLots;

    public MarketMaker(ExchangeService exchange, MoneyAccounts accounts, SimulationRules rules)
    {
        _exchange = exchange;
        _accounts = accounts;
        _rules = rules;
        _reference = new long[rules.EconomyGoodCount];
        _buyLots = new int[rules.EconomyGoodCount];
        _sellLots = new int[rules.EconomyGoodCount];
        exchange.Attach(MoneyAccounts.Vault, this);
    }

    public GoodsBag Stock { get; } = new();
    // Moves the reference price of a good before it is quoted; its price is unchanged when not set.
    public Func<int, long, long> Sentiment { private get; set; }
    // Told the good, the bid and the ask just before both are placed.
    public Action<int, long, long> Quoting { private get; set; }
    public long Reference(int index) => _reference[index];

    // base * (average / density) ^ elasticity, inside the bounds of the rules; a good nobody has seen keeps its base price.
    public static long ReferencePrice(long basePrice, float average, float density, float elasticity, float minMul, float maxMul)
    {
        float factor = !(average > 0f) ? 1f : !(density > 0f) ? maxMul : math.pow(average / density, elasticity);
        factor = math.clamp(factor, minMul, maxMul);
        return math.max(1L, (long)math.round(basePrice * (double)factor));
    }

    public void QuoteBasePrices(double now)
    {
        for (int i = 0; i < _reference.Length; i++)
        {
            long price = _rules.GoodAt(i).basePrice;
            Quote(i, Sentiment != null ? Sentiment(i, price) : price, now);
        }
    }

    public void Refresh(GoodsCensus census, double now)
    {
        if (census.Passes == 0) return;
        for (int i = 0; i < census.GoodCount; i++)
        {
            long price = ReferencePrice(_rules.GoodAt(i).basePrice, census.Average(i), census.Density(i),
                _rules.PriceElasticity, _rules.PriceMinMul, _rules.PriceMaxMul);
            Quote(i, Sentiment != null ? Sentiment(i, price) : price, now);
        }
    }

    public void Quote(int index, long reference, double now)
    {
        _reference[index] = reference;
        int good = _rules.GoodAt(index).objectId;
        _exchange.Cancel(MoneyAccounts.Vault, _buyLots[index]);
        _exchange.Cancel(MoneyAccounts.Vault, _sellLots[index]);

        Quotes(reference, out long bid, out long ask);
        Quoting?.Invoke(index, bid, ask);
        int limit = math.min(_rules.MakerQuantity, _rules.MaxOrderQuantity);

        int sell = math.min(limit, Stock.Of(good));
        if (sell > 0) _exchange.Place(MoneyAccounts.Vault, good, OrderSide.Sell, sell, ask, now, out _sellLots[index], out _);
        int buy = (int)math.min(limit, _accounts.BalanceOf(MoneyAccounts.Vault) / bid);
        if (buy > 0) _exchange.Place(MoneyAccounts.Vault, good, OrderSide.Buy, buy, bid, now, out _buyLots[index], out _);
    }

    // At least one unit of spread, so a cheap good is not bought and sold at one price.
    public void Quotes(long reference, out long bid, out long ask)
    {
        float spread = _rules.MakerSpread;
        long margin = math.max(MoneyAccounts.Share(reference, spread), spread > 0f ? 1L : 0L);
        bid = math.clamp(reference - margin, 1L, _rules.MaxOrderPrice);
        ask = math.clamp(reference + margin, 1L, _rules.MaxOrderPrice);
    }

    public bool TryEscrow(int good, int quantity) => Stock.TryRemove(good, quantity);
    public void Receive(int good, int quantity) => Stock.Add(good, quantity);
    public void LotEnded(in BookLot lot, LotEnd end) { }
}
