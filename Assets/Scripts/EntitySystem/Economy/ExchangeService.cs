using System;
using System.Collections.Generic;

public enum LotEnd : byte { Filled, Expired, Cancelled }

public enum OrderResult : byte { Resting, Filled, Closed, BadGood, BadPrice, BadQuantity, NoMoney, NoStock, TooManyLots }

// What an order pays on every trade of it, fixed by the place it was made at.
public readonly struct TradeFee
{
    public readonly int Recipient;
    public readonly float Rate;

    public TradeFee(int recipient, float rate)
    {
        Recipient = recipient;
        Rate = rate;
    }
}

// The goods side of an owner of lots. Calls arrive while the book is matching: a party must not place or cancel from them.
public interface ITradeParty
{
    // Takes goods out of the owner's stock for a sell lot.
    bool TryEscrow(int good, int quantity);
    // Goods leaving escrow: bought, or returned by a sell lot that ended.
    void Receive(int good, int quantity);
    void LotEnded(in BookLot lot, LotEnd end);
}

// The one exchange of a world: a sell lot holds goods, a buy lot holds money, a trade settles both at the price of the older lot.
public sealed class ExchangeService
{
    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly Dictionary<int, ITradeParty> _parties = new();
    private readonly Dictionary<int, long> _lastPrice = new();
    private int _lastId;
    private Action<int, long> _feePaid;

    public ExchangeService(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
    }

    public OrderBook Book { get; } = new();
    // Every trade is noted here when set.
    public PriceHistory History { get; set; }
    // Told of every fee that changed hands.
    public Action<int, long> FeePaid { set => _feePaid = value; }
    internal Action<int, int, int, int, long> Filled;
    public long Trades { get; private set; }
    public long Volume { get; private set; }

    public long LastPrice(int good) => _lastPrice.TryGetValue(good, out long price) ? price : 0L;

    public bool IsAttached(int owner) => _parties.ContainsKey(owner);
    public void Attach(int owner, ITradeParty party) => _parties[owner] = party;

    public void Detach(int owner)
    {
        CancelAll(owner);
        _parties.Remove(owner);
    }

    // What a buy lot of so many units reserves.
    public static long Reserve(long price, int quantity, float rate) => price * quantity + MoneyAccounts.Share(price * quantity, rate);

    // Without a place the order pays the nest fee to the vault; nobody pays a fee to itself.
    public OrderResult Place(int owner, int good, OrderSide side, int quantity, long price, double now, out int lotId, out int filled,
        TradeFee? place = null)
    {
        lotId = 0;
        filled = 0;
        if (!_parties.TryGetValue(owner, out var party)) return OrderResult.Closed;
        if (_rules.EconomyGoodIndex(good) < 0) return OrderResult.BadGood;
        if (price < 1 || price > _rules.MaxOrderPrice) return OrderResult.BadPrice;
        if (quantity < 1 || quantity > _rules.MaxOrderQuantity) return OrderResult.BadQuantity;
        if (OpenLots(owner, good) >= _rules.MaxLotsPerOwnerPerGood) return OrderResult.TooManyLots;

        TradeFee fee = place ?? new TradeFee(MoneyAccounts.Vault, _rules.NestFee);
        float rate = fee.Recipient == owner ? 0f : fee.Rate;
        long escrow = 0;
        if (side == OrderSide.Buy)
        {
            escrow = Reserve(price, quantity, rate);
            if (_accounts.TryTransfer(owner, MoneyAccounts.Escrow, escrow, MoneyReason.Escrow) != MoneyResult.Ok) return OrderResult.NoMoney;
        }
        else if (!party.TryEscrow(good, quantity)) return OrderResult.NoStock;

        var lot = new BookLot
        {
            Id = ++_lastId, Owner = owner, Good = good, Side = side, Price = price, Quantity = quantity, Escrow = escrow,
            Expires = now + _rules.LotLifetime, FeeTo = fee.Recipient, FeeRate = rate,
        };
        Match(ref lot);
        lotId = lot.Id;
        filled = quantity - lot.Quantity;
        if (lot.Quantity > 0)
        {
            Book.Add(in lot);
            return OrderResult.Resting;
        }
        End(in lot, LotEnd.Filled);
        return OrderResult.Filled;
    }

    public bool Cancel(int owner, int lotId)
    {
        if (!Book.TryFind(lotId, out int slot) || Book.At(slot).Owner != owner) return false;
        Close(slot, LotEnd.Cancelled);
        return true;
    }

    public void CancelAll(int owner)
    {
        for (int slot = 0; slot < Book.SlotCount; slot++)
            if (Book.At(slot).Quantity > 0 && Book.At(slot).Owner == owner) Close(slot, LotEnd.Cancelled);
    }

    public void Step(double now)
    {
        for (int slot = 0; slot < Book.SlotCount; slot++)
            if (Book.At(slot).Quantity > 0 && Book.At(slot).Expires <= now) Close(slot, LotEnd.Expired);
    }

    // Open lots whose fee went to an account that is gone pay the vault from now on.
    public void RedirectFees(int from)
    {
        for (int slot = 0; slot < Book.SlotCount; slot++)
        {
            ref BookLot lot = ref Book.At(slot);
            if (lot.Quantity > 0 && lot.FeeTo == from) lot.FeeTo = MoneyAccounts.Vault;
        }
    }

    public int OpenLots(int owner, int good)
    {
        int count = 0;
        for (int slot = 0; slot < Book.SlotCount; slot++)
        {
            ref BookLot lot = ref Book.At(slot);
            if (lot.Quantity > 0 && lot.Owner == owner && lot.Good == good) count++;
        }
        return count;
    }

    public long EscrowedMoney(int owner)
    {
        long sum = 0;
        for (int slot = 0; slot < Book.SlotCount; slot++)
        {
            ref BookLot lot = ref Book.At(slot);
            if (lot.Quantity > 0 && lot.Owner == owner) sum += lot.Escrow;
        }
        return sum;
    }

    // Adds what the sell lots of an owner hold, as if each were cancelled.
    public void EscrowedGoods(int owner, GoodsBag into)
    {
        for (int slot = 0; slot < Book.SlotCount; slot++)
        {
            ref BookLot lot = ref Book.At(slot);
            if (lot.Quantity > 0 && lot.Owner == owner && lot.Side == OrderSide.Sell) into.Add(lot.Good, lot.Quantity);
        }
    }

    private void Match(ref BookLot lot)
    {
        var opposite = Book.Side(lot.Good, lot.Side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy);
        for (int i = 0; i < opposite.Count && lot.Quantity > 0;)
        {
            int slot = opposite[i];
            ref BookLot rest = ref Book.At(slot);
            if (lot.Side == OrderSide.Buy ? rest.Price > lot.Price : rest.Price < lot.Price) break;
            if (rest.Owner == lot.Owner)
            {
                i++;
                continue;
            }

            int quantity = Math.Min(lot.Quantity, rest.Quantity);
            if (lot.Side == OrderSide.Buy) Settle(ref lot, ref rest, quantity, rest.Price);
            else Settle(ref rest, ref lot, quantity, rest.Price);

            if (rest.Quantity > 0) i++;
            else
            {
                var done = rest;
                Book.Remove(slot);
                End(in done, LotEnd.Filled);
            }
        }
    }

    private void Settle(ref BookLot buy, ref BookLot sell, int quantity, long price)
    {
        long value = price * quantity;
        long sellFee = MoneyAccounts.Share(value, sell.FeeRate);
        long buyFee = MoneyAccounts.Share(value, buy.FeeRate);
        _accounts.TryTransfer(MoneyAccounts.Escrow, sell.Owner, value - sellFee, MoneyReason.Trade);
        PayFee(sell.FeeTo, sellFee);
        PayFee(buy.FeeTo, buyFee);

        // The rest of the lot stays reserved at its limit; rounding down never leaves it short.
        long keep = Reserve(buy.Price, buy.Quantity - quantity, buy.FeeRate);
        long unused = buy.Escrow - value - buyFee - keep;
        if (unused > 0) _accounts.TryTransfer(MoneyAccounts.Escrow, buy.Owner, unused, MoneyReason.Refund);
        buy.Escrow = keep;
        buy.Quantity -= quantity;
        sell.Quantity -= quantity;

        Filled?.Invoke(buy.Owner, sell.Owner, buy.Good, quantity, price);
        Trades++;
        Volume += value;
        _lastPrice[buy.Good] = price;
        History?.Record(_rules.EconomyGoodIndex(buy.Good), price, quantity);
        _parties[buy.Owner].Receive(buy.Good, quantity);
    }

    private void PayFee(int recipient, long fee)
    {
        if (_accounts.TryTransfer(MoneyAccounts.Escrow, recipient, fee, MoneyReason.Fee) == MoneyResult.Ok) _feePaid?.Invoke(recipient, fee);
    }

    private void Close(int slot, LotEnd end)
    {
        var lot = Book.At(slot);
        Book.Remove(slot);
        End(in lot, end);
    }

    // Returns what the lot still holds, then tells its owner.
    private void End(in BookLot lot, LotEnd end)
    {
        var party = _parties[lot.Owner];
        if (lot.Escrow > 0) _accounts.TryTransfer(MoneyAccounts.Escrow, lot.Owner, lot.Escrow, MoneyReason.Refund);
        if (lot.Side == OrderSide.Sell && lot.Quantity > 0) party.Receive(lot.Good, lot.Quantity);
        party.LotEnded(in lot, end);
    }
}
