using System;
using System.Collections.Generic;

// Counts of goods by ObjectInfo id: the stock of the market maker and what is still owed to a player.
public sealed class GoodsBag
{
    public const int MaxEntries = 256;

    private readonly List<int> _goods = new();
    private readonly List<int> _counts = new();

    public int Count => _goods.Count;
    public int GoodAt(int index) => _goods[index];
    public int CountAt(int index) => _counts[index];

    public int Of(int good)
    {
        int index = _goods.IndexOf(good);
        return index >= 0 ? _counts[index] : 0;
    }

    public void Add(int good, int quantity)
    {
        if (quantity <= 0) return;
        int index = _goods.IndexOf(good);
        if (index >= 0) _counts[index] = (int)Math.Min((long)_counts[index] + quantity, int.MaxValue);
        else
        {
            _goods.Add(good);
            _counts.Add(quantity);
        }
    }

    public bool TryRemove(int good, int quantity)
    {
        int index = _goods.IndexOf(good);
        if (quantity <= 0 || index < 0 || _counts[index] < quantity) return false;
        _counts[index] -= quantity;
        if (_counts[index] == 0) RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index)
    {
        _goods.RemoveAt(index);
        _counts.RemoveAt(index);
    }

    public void Clear()
    {
        _goods.Clear();
        _counts.Clear();
    }

    public void CopyTo(GoodsBag target)
    {
        for (int i = 0; i < Count; i++) target.Add(_goods[i], _counts[i]);
    }

    public void Capture(out int[] goods, out int[] counts)
    {
        goods = _goods.ToArray();
        counts = _counts.ToArray();
    }

    public void Restore(int[] goods, int[] counts)
    {
        Clear();
        if (goods == null || counts == null) return;
        for (int i = 0; i < goods.Length && i < counts.Length; i++) Add(goods[i], counts[i]);
    }

    public static bool Valid(int[] goods, int[] counts)
    {
        if (goods == null || counts == null) return goods == null && counts == null;
        if (goods.Length != counts.Length || goods.Length > MaxEntries) return false;
        for (int i = 0; i < goods.Length; i++)
            if (goods[i] < 0 || counts[i] <= 0) return false;
        return true;
    }
}
