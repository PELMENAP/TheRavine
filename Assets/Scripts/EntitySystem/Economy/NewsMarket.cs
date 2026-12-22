using System.Collections.Generic;
using Unity.Mathematics;

public enum NewsKind : byte { Food, Danger, Count }

// The ground truth of a claim and the whereabouts of those who check it. Only the server has it.
public interface INewsWorld
{
    bool Holds(NewsKind kind, float2 position);
    // Whether a body of the buyer is there: a member of a colony, or the player or creature itself.
    bool Visited(int buyer, float2 position, float radius);
}

public struct NewsOffer
{
    public int Id;
    public int Seller;
    public NewsKind Kind;
    public float2 Position;
    public long Price;
    public double Expires;
}

public struct NewsSale
{
    public int Id;
    public int Seller;
    public int Buyer;
    public NewsKind Kind;
    public float2 Position;
    // The second half, in escrow for the buyer until the claim is checked.
    public long Held;
    public double Deadline;
    // Told to nobody: whether the claim held when it was sold.
    public bool TrueAtSale;
}

public struct PendingTeaching
{
    public int Buyer;
    public int Seller;
    public long Held;
    public double Deadline;
}

// News of places, sold half at once and half after a body of the buyer has seen it hold, and paid lessons of prediction.
// A claim may be false or stale. Trust of a seller rises with confirmed claims, falls with false ones and drifts back to neutral.
// Offers, sales and teachings are not saved; a save returns their escrow to the buyers.
public sealed class NewsMarket : IDealBook
{
    public const float Neutral = 0.5f;
    private const float Forgotten = 1e-3f;

    private struct Memory
    {
        public int Buyer;
        public NewsKind Kind;
        public float2 Position;
    }

    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly NewsOffer[] _offers;
    private readonly NewsSale[] _sales;
    private readonly PendingTeaching[] _teachings;
    private readonly Memory[] _memory;
    private readonly Dictionary<int, float> _trust = new();
    private readonly List<int> _scratch = new();
    private int _offerCount;
    private int _saleCount;
    private int _teachingCount;
    private int _memoryCount;
    private int _memoryHead;
    private int _nextId;
    private int _cursor;
    private double _lastStep = double.NaN;

    public NewsMarket(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
        _offers = new NewsOffer[rules.NewsOfferCapacity];
        _sales = new NewsSale[rules.NewsSaleCapacity];
        _teachings = new PendingTeaching[rules.NewsSaleCapacity];
        _memory = new Memory[rules.NewsMemory];
    }

    public INewsWorld World { get; set; }
    public int OfferCount => _offerCount;
    public ref readonly NewsOffer OfferAt(int i) => ref _offers[i];
    public int SaleCount => _saleCount;
    public ref readonly NewsSale SaleAt(int i) => ref _sales[i];
    public int TeachingCount => _teachingCount;
    public long Confirmed { get; private set; }
    public long Refuted { get; private set; }
    public long Unchecked { get; private set; }

    public float Trust(int seller) => _trust.TryGetValue(seller, out float trust) ? trust : Neutral;

    public void SetTrust(int seller, float trust)
    {
        if (math.abs(trust - Neutral) < Forgotten) _trust.Remove(seller);
        else _trust[seller] = math.saturate(trust);
    }

    public void Forget(int seller) => _trust.Remove(seller);

    public void CaptureTrust(List<int> sellers)
    {
        sellers.Clear();
        foreach (var entry in _trust) sellers.Add(entry.Key);
    }

    // A claim of the same kind near an own open one renews it; a full board drops the claim that expires first.
    public DealResult Post(int seller, NewsKind kind, float2 position, long price, double now, out int id)
    {
        id = 0;
        if (!_rules.KnowledgeTradeEnabled) return DealResult.Closed;
        if (kind >= NewsKind.Count || !math.all(math.isfinite(position)) || price < 2 || price > _rules.NewsMaxPrice)
            return DealResult.BadRequest;

        int at = -1, own = 0, oldest = 0;
        float merge2 = _rules.NewsMergeRadius * _rules.NewsMergeRadius;
        for (int i = 0; i < _offerCount; i++)
        {
            ref readonly var o = ref _offers[i];
            if (o.Expires < _offers[oldest].Expires) oldest = i;
            if (o.Seller != seller) continue;
            own++;
            if (o.Kind == kind && math.distancesq(o.Position, position) <= merge2) at = i;
        }
        if (at < 0)
        {
            if (own >= _rules.NewsMaxPerSeller) return DealResult.Full;
            at = _offerCount < _offers.Length ? _offerCount++ : oldest;
            id = ++_nextId;
        }
        else id = _offers[at].Id;

        _offers[at] = new NewsOffer
        {
            Id = id, Seller = seller, Kind = kind, Position = position, Price = price, Expires = now + _rules.NewsOfferSeconds,
        };
        return DealResult.Ok;
    }

    public DealResult Buy(int buyer, int offerId, double now, out int saleId, out long price)
    {
        saleId = 0;
        price = 0;
        if (!_rules.KnowledgeTradeEnabled) return DealResult.Closed;
        if (World == null) return DealResult.NotReady;
        int at = -1;
        for (int i = 0; i < _offerCount && at < 0; i++)
            if (_offers[i].Id == offerId && _offers[i].Expires > now) at = i;
        if (at < 0) return DealResult.NotFound;

        NewsOffer offer = _offers[at];
        if (offer.Seller == buyer) return DealResult.OwnDeal;
        if (Knows(buyer, offer.Kind, offer.Position)) return DealResult.AlreadyKnown;
        if (_saleCount == _sales.Length) return DealResult.Full;
        price = offer.Price;
        if (_accounts.BalanceOf(buyer) < price) return DealResult.NoMoney;

        long first = price / 2, second = price - first;
        if (first > 0 && _accounts.TryTransfer(buyer, offer.Seller, first, MoneyReason.News) != MoneyResult.Ok) return DealResult.NoMoney;
        if (_accounts.TryTransfer(buyer, MoneyAccounts.Escrow, second, MoneyReason.Escrow) != MoneyResult.Ok) return DealResult.NoMoney;

        saleId = ++_nextId;
        _sales[_saleCount++] = new NewsSale
        {
            Id = saleId, Seller = offer.Seller, Buyer = buyer, Kind = offer.Kind, Position = offer.Position, Held = second,
            Deadline = now + _rules.NewsCheckSeconds, TrueAtSale = World.Holds(offer.Kind, offer.Position),
        };
        Remember(buyer, offer.Kind, offer.Position);
        return DealResult.Ok;
    }

    public bool Knows(int buyer, NewsKind kind, float2 position)
    {
        float merge2 = _rules.NewsMergeRadius * _rules.NewsMergeRadius;
        for (int i = 0; i < _memoryCount; i++)
            if (_memory[i].Buyer == buyer && _memory[i].Kind == kind && math.distancesq(_memory[i].Position, position) <= merge2) return true;
        return false;
    }

    // A colony sells what its own board holds and buys, by need, the claim that costs least for the trust in its seller.
    public void TradeFor(ColonyState colony, float foodNeed, long budget, double now)
    {
        if (!_rules.KnowledgeTradeEnabled || colony.Pois == null) return;
        int account = CodexAuthor.ForColony(colony.ColonyId);
        var board = colony.Pois;
        for (int i = 0; i < board.Count; i++)
        {
            ref readonly var poi = ref board.At(i);
            if (poi.EnergyEma >= _rules.NewsSellEnergy) Post(account, NewsKind.Food, poi.Position, _rules.NewsColonyPrice, now, out _);
            if (board.DangerAt(i, now) >= _rules.NewsSellDanger)
                Post(account, NewsKind.Danger, poi.Position, _rules.NewsColonyPrice, now, out _);
        }

        budget -= BuyFor(colony, account, NewsKind.Food, foodNeed, budget, now);
        BuyFor(colony, account, NewsKind.Danger, colony.Pressure, budget, now);
    }

    private long BuyFor(ColonyState colony, int account, NewsKind kind, float need, long budget, double now)
    {
        if (!(need > 0f) || budget <= 0) return 0;
        int best = -1;
        float bestCost = float.MaxValue;
        for (int i = 0; i < _offerCount; i++)
        {
            ref readonly var o = ref _offers[i];
            if (o.Kind != kind || o.Seller == account || o.Expires <= now || o.Price > budget) continue;
            float trust = Trust(o.Seller);
            // The worth of a claim grows with the need and with the trust in who sells it.
            float worth = _rules.NewsColonyPrice * (1f + colony.TradeGenes.PriceTolerance * need) * (trust / Neutral);
            float cost = o.Price / math.max(trust, Forgotten);
            if (o.Price > worth || cost >= bestCost || Knows(account, kind, o.Position) ||
                colony.Pois.Has(o.Position, _rules.NewsMergeRadius)) continue;
            best = i;
            bestCost = cost;
        }
        if (best < 0) return 0;

        float2 position = _offers[best].Position;
        if (Buy(account, _offers[best].Id, now, out _, out long price) != DealResult.Ok) return 0;
        colony.Pois.Offer(position, kind == NewsKind.Food ? _rules.NewsFoodEnergy : 0f, kind == NewsKind.Danger ? _rules.NewsDanger : 0f);
        return price;
    }

    // Half of the price to the seller at once, half when the buyer's own search accepts what it was taught.
    public DealResult BuyTeaching(int buyer, int seller, double now)
    {
        if (!_rules.KnowledgeTradeEnabled) return DealResult.Closed;
        if (buyer == seller) return DealResult.OwnDeal;
        if (IsAwaiting(buyer) || _teachingCount == _teachings.Length) return DealResult.Full;
        long price = _rules.PredictionPrice;
        if (price < 2 || _accounts.BalanceOf(buyer) < price) return DealResult.NoMoney;

        long first = price / 2, second = price - first;
        if (_accounts.TryTransfer(buyer, seller, first, MoneyReason.Prediction) != MoneyResult.Ok) return DealResult.NoMoney;
        _accounts.TryTransfer(buyer, MoneyAccounts.Escrow, second, MoneyReason.Escrow);
        _teachings[_teachingCount++] = new PendingTeaching
        {
            Buyer = buyer, Seller = seller, Held = second, Deadline = now + _rules.PredictionSeconds,
        };
        return DealResult.Ok;
    }

    public bool IsAwaiting(int buyer)
    {
        for (int i = 0; i < _teachingCount; i++)
            if (_teachings[i].Buyer == buyer) return true;
        return false;
    }

    public void ResolveTeaching(int buyer, bool accepted)
    {
        for (int i = 0; i < _teachingCount; i++)
        {
            if (_teachings[i].Buyer != buyer) continue;
            EndTeaching(i, accepted);
            return;
        }
    }

    public void Step(double now)
    {
        float dt = double.IsNaN(_lastStep) ? 0f : (float)math.max(now - _lastStep, 0d);
        _lastStep = now;

        for (int i = _offerCount - 1; i >= 0; i--)
            if (_offers[i].Expires <= now) _offers[i] = _offers[--_offerCount];
        for (int i = _teachingCount - 1; i >= 0; i--)
            if (_teachings[i].Deadline <= now) EndTeaching(i, false);
        for (int i = _saleCount - 1; i >= 0; i--)
            if (_sales[i].Deadline <= now)
            {
                Unchecked++;
                EndSale(i, false);
            }

        Check();
        Drift(dt);
    }

    public long Refundable(int account)
    {
        long sum = 0;
        for (int i = 0; i < _saleCount; i++)
            if (_sales[i].Buyer == account) sum += _sales[i].Held;
        for (int i = 0; i < _teachingCount; i++)
            if (_teachings[i].Buyer == account) sum += _teachings[i].Held;
        return sum;
    }

    // Whoever leaves, buyer or seller, the unchecked half returns to the buyer. Trust stays with the account.
    public void Close(int account)
    {
        for (int i = _offerCount - 1; i >= 0; i--)
            if (_offers[i].Seller == account) _offers[i] = _offers[--_offerCount];
        for (int i = _saleCount - 1; i >= 0; i--)
            if (_sales[i].Buyer == account || _sales[i].Seller == account) EndSale(i, false);
        for (int i = _teachingCount - 1; i >= 0; i--)
            if (_teachings[i].Buyer == account || _teachings[i].Seller == account) EndTeaching(i, false);
    }

    // A few open sales are looked at each step: those a body of the buyer has reached are judged.
    private void Check()
    {
        if (World == null) return;
        for (int step = math.min(_saleCount, _rules.NewsChecksPerStep); step > 0 && _saleCount > 0; step--)
        {
            _cursor = _cursor + 1 < _saleCount ? _cursor + 1 : 0;
            NewsSale sale = _sales[_cursor];
            if (!World.Visited(sale.Buyer, sale.Position, _rules.NewsCheckRadius)) continue;

            bool holds = World.Holds(sale.Kind, sale.Position);
            float trust = Trust(sale.Seller);
            if (holds)
            {
                Confirmed++;
                SetTrust(sale.Seller, trust + _rules.NewsTrustGain * (1f - trust));
            }
            else
            {
                Refuted++;
                SetTrust(sale.Seller, trust - (sale.TrueAtSale ? _rules.NewsStaleLoss : _rules.NewsFalseLoss) * trust);
            }
            EndSale(_cursor, holds);
        }
    }

    private void Drift(float dt)
    {
        if (!(dt > 0f) || _trust.Count == 0) return;
        float keep = math.exp(-dt / _rules.NewsTrustTau);
        _scratch.Clear();
        foreach (var entry in _trust) _scratch.Add(entry.Key);
        for (int i = 0; i < _scratch.Count; i++)
            SetTrust(_scratch[i], Neutral + (_trust[_scratch[i]] - Neutral) * keep);
    }

    private void EndSale(int i, bool held)
    {
        NewsSale sale = _sales[i];
        _accounts.TryTransfer(MoneyAccounts.Escrow, held ? sale.Seller : sale.Buyer, sale.Held, held ? MoneyReason.News : MoneyReason.Refund);
        _sales[i] = _sales[--_saleCount];
        _sales[_saleCount] = default;
    }

    private void EndTeaching(int i, bool accepted)
    {
        PendingTeaching deal = _teachings[i];
        _accounts.TryTransfer(MoneyAccounts.Escrow, accepted ? deal.Seller : deal.Buyer, deal.Held,
            accepted ? MoneyReason.Prediction : MoneyReason.Refund);
        _teachings[i] = _teachings[--_teachingCount];
        _teachings[_teachingCount] = default;
    }

    private void Remember(int buyer, NewsKind kind, float2 position)
    {
        _memory[_memoryHead] = new Memory { Buyer = buyer, Kind = kind, Position = position };
        _memoryHead = (_memoryHead + 1) % _memory.Length;
        if (_memoryCount < _memory.Length) _memoryCount++;
    }
}
