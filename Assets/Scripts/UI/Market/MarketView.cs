using Unity.Mathematics;

using TheRavine.EntityControl;

// What the market panel shows of one packet: scaling, steps and texts. No elements here.
public static class MarketView
{
    public const int CoarseStep = 10;
    private const float ScarceBelow = 0.8f;
    private const float PlentyAbove = 1.25f;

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
    {
        long delta = (long)direction * (coarse ? CoarseStep : 1);
        if (delta > 0 && value > long.MaxValue - delta) return max;
        if (delta < 0 && value < long.MinValue - delta) return min;
        return math.clamp(value + delta, min, max);
    }

    // The price an order form opens with: the best offer it would meet, otherwise the reference.
    public static long StartPrice(OrderSide side, DepthLevel[] bids, DepthLevel[] asks, long reference)
    {
        DepthLevel[] met = side == OrderSide.Buy ? asks : bids;
        return met != null && met.Length > 0 ? met[0].Price : math.max(reference, 1L);
    }

    public static string Price(long price) => price > 0 ? price.ToString(System.Globalization.CultureInfo.InvariantCulture) : "—";

    // A weighted mean cannot identify the last fill when the interval spans different prices.
    public static long LastTrade(PriceBucket[] history)
    {
        if (history == null || history.Length == 0) return 0;
        var last = history[^1];
        return last.Volume == 0 || last.Min == last.Max ? last.Price : 0;
    }

    public static bool Estimate(OrderSide side, long quantity, long price, float fee, out long total, out long paid)
    {
        total = paid = 0;
        if (quantity <= 0 || price <= 0 || price > long.MaxValue / quantity || !float.IsFinite(fee) || fee < 0 || fee > 1) return false;
        long value = quantity * price;
        paid = MoneyAccounts.Share(value, fee);
        if (side == OrderSide.Buy && value > long.MaxValue - paid) return false;
        total = side == OrderSide.Buy ? value + paid : value - paid;
        return true;
    }

    public static long VisibleVolume(OrderSide side, long limit, DepthLevel[] levels)
    {
        long volume = 0;
        if (levels != null)
            foreach (var level in levels)
            {
                if (side == OrderSide.Buy ? level.Price > limit : level.Price < limit) break;
                volume += level.Quantity;
            }
        return volume;
    }

    public static string Total(OrderSide side, long quantity, long price, float fee)
    {
        if (!Estimate(side, quantity, price, fee, out long total, out long paid)) return "—";
        return string.Concat(side == OrderSide.Buy ? Loc.Get("market.to_pay") : Loc.Get("market.to_receive"), total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Loc.Get("market.fee"), paid.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static string Balance(long balance) => Loc.Get("market.balance") + balance.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string TimeSpan(int bucketCount, float bucketSeconds)
    {
        if (bucketCount <= 0 || !float.IsFinite(bucketSeconds) || bucketSeconds <= 0f) return string.Empty;
        long total = (long)System.Math.Round(bucketCount * (double)bucketSeconds);
        if (total <= 0) return string.Empty;
        long hours = total / 3600;
        long minutes = (total % 3600) / 60;
        long seconds = total % 60;
        string clock = hours > 0
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", hours, minutes, seconds)
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1:00}", minutes, seconds);
        return Loc.Format("market.time_span", clock);
    }

    // How much of the good the world holds now against its own average; empty before the first census.
    public static string Scarcity(float density, float average)
    {
        if (!(average > 0f)) return string.Empty;
        float share = density / average;
        return share < ScarceBelow ? Loc.Get("market.rarer_than_usual_worldwide") : share > PlentyAbove ? Loc.Get("market.more_common_than_usual_worldwide") : Loc.Get("market.usual_worldwide_supply");
    }

    public static string LotText(in OwnLot lot, string good)
        => string.Concat(lot.Side == OrderSide.Buy ? Loc.Get("market.buy_2") : Loc.Get("market.sell_2"), good, " ", lot.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture), " × ", lot.Price.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static string Refusal(MarketResult result) => result switch
    {
        MarketResult.Resting => Loc.Get("market.order_queued"),
        MarketResult.Filled => Loc.Get("market.order_filled"),
        MarketResult.Cancelled => Loc.Get("market.order_cancelled"),
        MarketResult.Expired => Loc.Get("market.order_expired"),
        MarketResult.Busy => Loc.Get("market.too_many_requests"),
        MarketResult.Dead => Loc.Get("colony.body_dead"),
        MarketResult.NotAtNest => Loc.Get("market.outside_trading_area"),
        MarketResult.BadGood => Loc.Get("market.item_not_traded"),
        MarketResult.BadSide => Loc.Get("market.unknown_order_type"),
        MarketResult.BadQuantity => Loc.Get("market.invalid_volume"),
        MarketResult.BadPrice => Loc.Get("market.invalid_price"),
        MarketResult.NoStock => Loc.Get("market.insufficient_goods"),
        MarketResult.NoMoney => Loc.Get("market.insufficient_funds"),
        MarketResult.NoRoom => Loc.Get("market.inventory_full"),
        MarketResult.TooManyLots => Loc.Get("market.too_many_lots_of_this_item"),
        MarketResult.NoLot => Loc.Get("market.lot_not_found"),
        _ => Loc.Get("market.exchange_unavailable"),
    };

    // Why the panel is read only; empty while trading is open.
    public static string ReadOnlyReason(MarketResult state) => state switch
    {
        MarketResult.Resting => string.Empty,
        MarketResult.NotAtNest => Loc.Get("market.approach_a_trading_post_to_trade"),
        MarketResult.Dead => Loc.Get("market.view_only_body_dead"),
        _ => Loc.Get("market.view_only_exchange_unavailable"),
    };
}
