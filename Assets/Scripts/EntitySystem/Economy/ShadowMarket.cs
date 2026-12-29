using Unity.Mathematics;

// Colonies that exist only on the exchange, so a market of few living traders still moves. A deliberate exception to a world where everything
// is real, under one rule. Their money is lent by the vault and never minted; their goods are made and used up at a slow fixed pace.
// They never trade with the market maker and leave a good alone while enough living owners trade it. Server only.
public sealed class ShadowMarket : ITradeParty
{
    // Accounts next to Escrow: no CodexAuthor range reaches them.
    private const int FirstAccount = MoneyAccounts.Escrow + 1;

    private readonly ExchangeService _exchange;
    private readonly MoneyAccounts _accounts;
    private readonly MarketMaker _maker;
    private readonly SimulationRules _rules;
    private readonly double[] _nextAt;
    // From -1, goods are cheap, to 1, goods are dear.
    private readonly float[] _mood;
    private readonly GoodsBag _held = new();
    private double _nextSupply;
    private bool _stocked;

    public ShadowMarket(ExchangeService exchange, MoneyAccounts accounts, MarketMaker maker, SimulationRules rules)
    {
        _exchange = exchange;
        _accounts = accounts;
        _maker = maker;
        _rules = rules;
        _nextAt = new double[rules.ShadowColonies];
        _mood = new float[rules.EconomyGoodCount];
        maker.Sentiment = Sentiment;
        maker.Quoting = Withdraw;
    }

    // Set for a world that is played; runs without a loaded world stay without shadows.
    public bool Allowed { get; set; }
    public bool Active { get; private set; }
    public int Count => _nextAt.Length;
    public float Mood(int index) => _mood[index];
    // Goods of all shadows together, their open lots aside.
    public GoodsBag Shelf { get; } = new();

    public static int AccountOf(int shadow) => FirstAccount + shadow;
    private bool IsShadow(int account) => account >= FirstAccount && account < FirstAccount + Count;

    public void Step(double now)
    {
        if (!Allowed || Count == 0 || !_rules.ShadowMarketEnabled)
        {
            if (Active) Close();
            return;
        }
        if (!Active) Open(now);

        if (now >= _nextSupply)
        {
            _nextSupply = now + _rules.ShadowSupplyInterval;
            Supply();
        }
        for (int s = 0; s < Count; s++)
        {
            if (now < _nextAt[s]) continue;
            _nextAt[s] = now + _rules.ShadowInterval * RavineRandom.RangeFloat(0.5f, 1.5f);
            Trade(AccountOf(s), now);
        }
    }

    // Everything held, the open lots counted as cancelled.
    public long Money
    {
        get
        {
            long sum = 0;
            for (int s = 0; s < Count; s++) sum += Holdings(AccountOf(s));
            return sum;
        }
    }

    // Null while the shelf was never stocked, so a world stocks it once.
    public void Capture(out int[] goods, out int[] counts)
    {
        goods = counts = null;
        if (!_stocked) return;
        CountHeld();
        _held.Capture(out goods, out counts);
    }

    public bool Restore(int[] goods, int[] counts)
    {
        // A rejected shelf stays empty and fills at the usual pace.
        _stocked = goods != null || counts != null;
        if (!GoodsBag.Valid(goods, counts)) return false;
        Shelf.Restore(goods, counts);
        return true;
    }

    public bool TryEscrow(int good, int quantity) => Shelf.TryRemove(good, quantity);
    public void Receive(int good, int quantity) => Shelf.Add(good, quantity);
    public void LotEnded(in BookLot lot, LotEnd end) { }

    private void Open(double now)
    {
        Active = true;
        _nextSupply = now + _rules.ShadowSupplyInterval;
        for (int s = 0; s < Count; s++)
        {
            _nextAt[s] = now;
            _exchange.Attach(AccountOf(s), this);
            Lend(AccountOf(s), _rules.ShadowPurse);
        }
        if (_stocked) return;
        _stocked = true;
        for (int i = 0; i < _mood.Length; i++) Shelf.Add(_rules.GoodAt(i).objectId, _rules.ShadowShelf);
    }

    private void Close()
    {
        Active = false;
        for (int s = 0; s < Count; s++)
        {
            int account = AccountOf(s);
            _exchange.Detach(account);
            _accounts.TryTransfer(account, MoneyAccounts.Vault, _accounts.BalanceOf(account), MoneyReason.Shadow);
            _accounts.Leave(account);
        }
        System.Array.Clear(_mood, 0, _mood.Length);
    }

    // One unit of each good and a little money at a time, towards the usual shelf and purse: what living traders can take is bounded by this pace.
    private void Supply()
    {
        CountHeld();
        for (int i = 0; i < _mood.Length; i++)
        {
            int good = _rules.GoodAt(i).objectId, held = _held.Of(good);
            if (held < _rules.ShadowShelf) Shelf.Add(good, 1);
            else if (held > _rules.ShadowShelf) Shelf.TryRemove(good, 1);
        }
        for (int s = 0; s < Count; s++)
        {
            int account = AccountOf(s);
            long missing = _rules.ShadowPurse - Holdings(account);
            if (missing > 0) Lend(account, math.min(missing, _rules.ShadowPurseStep));
            else if (missing < 0)
                _accounts.TryTransfer(account, MoneyAccounts.Vault, math.min(-missing, _accounts.BalanceOf(account)), MoneyReason.Shadow);
        }
    }

    private void Lend(int account, long amount)
        => _accounts.TryTransfer(MoneyAccounts.Vault, account, math.min(amount, _accounts.BalanceOf(MoneyAccounts.Vault)), MoneyReason.Shadow);

    // New offers on every good, around the reference price and strictly inside the quotes of the maker on the side that would meet them.
    private void Trade(int account, double now)
    {
        _exchange.CancelAll(account);
        for (int i = 0; i < _mood.Length; i++)
        {
            long reference = _maker.Reference(i);
            int good = _rules.GoodAt(i).objectId;
            if (reference <= 0 || LivingLots(good) >= _rules.ShadowYieldLots) continue;

            _maker.Quotes(reference, out long bid, out long ask);
            int quantity = RavineRandom.RangeInt(1, _rules.ShadowQuantity + 1);
            if (RavineRandom.RangeBool())
            {
                quantity = math.min(quantity, Shelf.Of(good));
                long price = Between(bid + 1, math.max(ask + (ask - reference), bid + 1));
                if (quantity > 0 && price <= _rules.MaxOrderPrice)
                    _exchange.Place(account, good, OrderSide.Sell, quantity, price, now, out _, out _);
            }
            else
            {
                if (ask <= 1) continue;
                long price = Between(math.clamp(bid - (reference - bid), 1L, ask - 1), ask - 1);
                quantity = (int)math.min(quantity, _accounts.BalanceOf(account) / price);
                while (quantity > 0 && ExchangeService.Reserve(price, quantity, _rules.NestFee) > _accounts.BalanceOf(account)) quantity--;
                if (quantity > 0) _exchange.Place(account, good, OrderSide.Buy, quantity, price, now, out _, out _);
            }
        }
    }

    private static long Between(long low, long high)
        => low + (long)math.floor((high - low + 1) * (double)RavineRandom.RangeFloat(0f, 0.9999f));

    private int LivingLots(int good) => LivingLots(good, OrderSide.Buy) + LivingLots(good, OrderSide.Sell);

    private int LivingLots(int good, OrderSide side)
    {
        var lots = _exchange.Book.Side(good, side);
        int count = 0;
        for (int i = 0; i < lots.Count; i++)
        {
            int owner = _exchange.Book.At(lots[i]).Owner;
            if (owner != MoneyAccounts.Vault && !IsShadow(owner)) count++;
        }
        return count;
    }

    // The price the maker quotes around: an empty shelf raises it and a full one lowers it, with some wandering.
    private long Sentiment(int index, long price)
    {
        if (!Active) return price;
        CountHeld();
        float usual = math.max(_rules.ShadowShelf, 1);
        float pull = math.clamp((usual - _held.Of(_rules.GoodAt(index).objectId)) / usual, -1f, 1f);
        float wander = _rules.ShadowMoodWander;
        _mood[index] = math.clamp(math.lerp(_mood[index], pull, _rules.ShadowMoodPull) + RavineRandom.RangeFloat(-wander, wander), -1f, 1f);
        return math.max(1L, (long)math.round(price * (1d + _rules.ShadowPriceSwing * _mood[index])));
    }

    // The maker is about to quote: offers it would trade with are taken back first.
    private void Withdraw(int index, long bid, long ask)
    {
        if (!Active) return;
        int good = _rules.GoodAt(index).objectId;
        Withdraw(good, OrderSide.Sell, bid);
        Withdraw(good, OrderSide.Buy, ask);
    }

    private void Withdraw(int good, OrderSide side, long quote)
    {
        var lots = _exchange.Book.Side(good, side);
        for (int i = lots.Count - 1; i >= 0; i--)
        {
            BookLot lot = _exchange.Book.At(lots[i]);
            if (IsShadow(lot.Owner) && (side == OrderSide.Sell ? lot.Price <= quote : lot.Price >= quote)) _exchange.Cancel(lot.Owner, lot.Id);
        }
    }

    private long Holdings(int account) => _accounts.BalanceOf(account) + _exchange.EscrowedMoney(account);

    private void CountHeld()
    {
        _held.Clear();
        Shelf.CopyTo(_held);
        for (int s = 0; s < Count; s++) _exchange.EscrowedGoods(AccountOf(s), _held);
    }
}
