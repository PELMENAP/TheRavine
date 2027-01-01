using System;
using System.Collections.Generic;

public enum OrderSide : byte { Buy, Sell }

public struct BookLot
{
    public int Id;
    public int Owner;
    public int Good;
    public OrderSide Side;
    public long Price;
    // Still open.
    public int Quantity;
    // Money a buy lot still holds in escrow, its fee included.
    public long Escrow;
    // The fee of the place the lot was made at, and who gets it.
    public int FeeTo;
    public float FeeRate;
    public double Expires;
}

// The open lots of every good in price-time priority. Lots live in reused slots; a side lists its slots best first.
public sealed class OrderBook
{
    private BookLot[] _lots = new BookLot[64];
    private readonly Stack<int> _free = new(64);
    private readonly Dictionary<long, List<int>> _sides = new();
    private int _used;

    // Slots below this may hold a lot; an empty slot has no quantity.
    public int SlotCount => _used;
    public ref BookLot At(int slot) => ref _lots[slot];

    public List<int> Side(int good, OrderSide side)
    {
        long key = (long)good * 2 + (int)side;
        if (!_sides.TryGetValue(key, out var list)) _sides.Add(key, list = new List<int>(16));
        return list;
    }

    public int Add(in BookLot lot)
    {
        if (_free.Count == 0 && _used == _lots.Length) Array.Resize(ref _lots, _used * 2);
        int slot = _free.Count > 0 ? _free.Pop() : _used++;
        _lots[slot] = lot;

        var list = Side(lot.Good, lot.Side);
        int low = 0, high = list.Count;
        while (low < high)
        {
            int mid = (low + high) >> 1;
            if (Precedes(in _lots[list[mid]], in lot)) low = mid + 1;
            else high = mid;
        }
        list.Insert(low, slot);
        return slot;
    }

    public void Remove(int slot)
    {
        ref BookLot lot = ref _lots[slot];
        Side(lot.Good, lot.Side).Remove(slot);
        lot = default;
        _free.Push(slot);
    }

    public bool TryFind(int lotId, out int slot)
    {
        for (slot = 0; slot < _used; slot++)
            if (_lots[slot].Quantity > 0 && _lots[slot].Id == lotId) return true;
        return false;
    }

    // Better price first; the older lot first at one price (ids grow with time).
    private static bool Precedes(in BookLot a, in BookLot b)
    {
        if (a.Price != b.Price) return a.Side == OrderSide.Buy ? a.Price > b.Price : a.Price < b.Price;
        return a.Id < b.Id;
    }
}
