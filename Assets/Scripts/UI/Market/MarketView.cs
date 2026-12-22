using Unity.Mathematics;

using TheRavine.EntityControl;

// What the market panel shows of one packet: scaling, steps and texts. No elements here.
public static class MarketView
{
    public const int CoarseStep = 10;

    // The price range of the buckets that have a price; false while the good was never traded.
    public static bool TryRange(PriceBucket[] history, out long low, out long high)
    {
        low = long.MaxValue;
        high = 0;
        if (history != null)
            foreach (PriceBucket bucket in history)
            {
                if (bucket.Price <= 0) continue;
                low = math.min(low, bucket.Min);
                high = math.max(high, bucket.Max);
            }
        if (high > 0) return true;
        low = 0;
        return false;
    }

    // 0 at the bottom of the chart, 1 at its top; a flat price runs through the middle.
    public static float Height(long price, long low, long high)
        => high > low ? math.saturate((float)((double)(price - low) / (high - low))) : 0.5f;

    // The centre of a bucket along the chart.
    public static float Along(int index, int count) => count > 0 ? (index + 0.5f) / count : 0.5f;

    public static long MaxVolume(PriceBucket[] history)
    {
        long max = 0;
        if (history != null)
            foreach (PriceBucket bucket in history) max = math.max(max, bucket.Volume);
        return max;
    }

    public static float Share(long part, long whole) => whole > 0 ? math.saturate((float)((double)part / whole)) : 0f;

    public static long Total(DepthLevel[] levels)
    {
        long total = 0;
        if (levels != null)
            foreach (DepthLevel level in levels) total += level.Quantity;
        return total;
    }

    public static long Step(long value, int direction, bool coarse, long min, long max)
        => math.clamp(value + direction * (coarse ? CoarseStep : 1), min, max);

    // The price an order form opens with: the best offer it would meet, otherwise the reference.
    public static long StartPrice(OrderSide side, DepthLevel[] bids, DepthLevel[] asks, long reference)
    {
        DepthLevel[] met = side == OrderSide.Buy ? asks : bids;
        return met != null && met.Length > 0 ? met[0].Price : math.max(reference, 1L);
    }

    public static string Price(long price) => price > 0 ? price.ToString() : "—";

    // What a buy takes and a sell gives at this limit, with the fee of the place.
    public static string Total(OrderSide side, long quantity, long price, float fee)
    {
        long value = price * quantity;
        long paid = MoneyAccounts.Share(value, fee);
        return string.Concat(side == OrderSide.Buy ? "Pay " : "Get ", (side == OrderSide.Buy ? value + paid : value - paid).ToString(),
            ", fee ", paid.ToString());
    }

    public static string Density(float density, float average)
        => string.Concat("World density ", density.ToString("0.000"), " per chunk, average ", average.ToString("0.000"));

    public static string LotText(in OwnLot lot, string good)
        => string.Concat(lot.Side == OrderSide.Buy ? "Buy " : "Sell ", good, " ", lot.Quantity.ToString(), " × ", lot.Price.ToString());

    public static string Refusal(MarketResult result) => result switch
    {
        MarketResult.Resting => "Order waits in the book",
        MarketResult.Filled => "Order filled",
        MarketResult.Cancelled => "Order cancelled",
        MarketResult.Expired => "Order expired",
        MarketResult.Busy => "Too many requests",
        MarketResult.Dead => "The body is dead",
        MarketResult.NotAtNest => "Not at a trading place",
        MarketResult.BadGood => "This good is not traded",
        MarketResult.BadSide => "Unknown side",
        MarketResult.BadQuantity => "Quantity out of bounds",
        MarketResult.BadPrice => "Price out of bounds",
        MarketResult.NoStock => "Not enough goods",
        MarketResult.NoMoney => "Not enough money",
        MarketResult.NoRoom => "No room in the inventory",
        MarketResult.TooManyLots => "Too many open lots of this good",
        MarketResult.NoLot => "No such lot",
        _ => "Market is not ready",
    };

    // Why the panel is read only; empty while trading is open.
    public static string ReadOnlyReason(MarketResult state) => state switch
    {
        MarketResult.Resting => string.Empty,
        MarketResult.NotAtNest => "Read only: stand at a trading place to trade",
        MarketResult.Dead => "Read only: the body is dead",
        _ => "Read only: the market is not ready",
    };
}
