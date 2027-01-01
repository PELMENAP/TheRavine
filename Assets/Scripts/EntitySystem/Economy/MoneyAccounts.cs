using System;
using System.Collections.Generic;

public enum MoneyResult : byte { Ok, NotPositive, Overdraft, Overflow }

// The balances of a world, keyed by the CodexAuthor id ranges of players, creatures and colonies, plus the vault of the market maker.
// No rule here branches on the kind of owner. Money enters only through Open, Mint and Join, and leaves only through Leave.
public sealed class MoneyAccounts
{
    public const int Vault = CodexAuthor.None;
    // What buy lots hold; no CodexAuthor range reaches it.
    public const int Escrow = int.MinValue;

    private readonly Dictionary<int, int> _rows = new();
    private int[] _ids = new int[16];
    private long[] _balances = new long[16];
    private int _count;

    public MoneyLedger Ledger { get; } = new();
    public int Count => _count;
    public int IdAt(int row) => _ids[row];
    public long BalanceAt(int row) => _balances[row];
    public long BalanceOf(int id) => _rows.TryGetValue(id, out int row) ? _balances[row] : 0L;

    public long Stock
    {
        get
        {
            long sum = 0;
            for (int i = 0; i < _count; i++) sum = unchecked(sum + _balances[i]);
            return sum;
        }
    }

    public MoneyResult Open(int id, long amount)
    {
        var result = Add(id, amount);
        if (result == MoneyResult.Ok) Ledger.NoteOpening(amount);
        return result;
    }

    public MoneyResult Mint(int id, long amount)
    {
        if (amount <= 0) return MoneyResult.NotPositive;
        var result = Add(id, amount);
        if (result == MoneyResult.Ok) Ledger.NoteMint(amount);
        return result;
    }

    // An owner enters the world with the balance it kept outside.
    public MoneyResult Join(int id, long amount)
    {
        var result = Add(id, amount);
        if (result == MoneyResult.Ok) Ledger.NoteJoin(amount);
        return result;
    }

    // Removes the account and returns what it held, for the caller to keep outside the world.
    public long Leave(int id)
    {
        if (!_rows.TryGetValue(id, out int row)) return 0L;
        long balance = _balances[row];
        int last = --_count;
        if (row != last)
        {
            _ids[row] = _ids[last];
            _balances[row] = _balances[last];
            _rows[_ids[row]] = row;
        }
        _rows.Remove(id);
        Ledger.NoteLeave(balance);
        return balance;
    }

    public MoneyResult TryTransfer(int from, int to, long amount, MoneyReason reason)
    {
        if (amount <= 0) return MoneyResult.NotPositive;
        if (!_rows.TryGetValue(from, out int source) || _balances[source] < amount) return MoneyResult.Overdraft;
        if (from != to)
        {
            int target = RowOf(to);
            if (_balances[target] > long.MaxValue - amount) return MoneyResult.Overflow;
            _balances[source] -= amount;
            _balances[target] += amount;
        }
        Ledger.NoteMove(reason, amount);
        return MoneyResult.Ok;
    }

    // The share of an amount, rounded down, exact for any balance.
    public static long Share(long amount, double share)
    {
        if (amount <= 0 || !(share > 0d)) return 0L;
        if (share >= 1d) return amount;
        const long Parts = 1_000_000L;
        long parts = (long)Math.Round(share * Parts);
        return amount / Parts * parts + amount % Parts * parts / Parts;
    }

    // Every owner pays the same share to the vault. Money held in escrow belongs to a lot until the lot ends.
    public void Decay(double share)
    {
        for (int i = 0; i < _count; i++)
        {
            int id = _ids[i];
            if (id != Vault && id != Escrow) Decay(id, share, 1L);
        }
    }

    // The same rule for rounds an owner spent outside the world.
    public void Decay(int id, double share, long rounds)
    {
        for (long r = 0; r < rounds; r++)
        {
            long due = Share(BalanceOf(id), share);
            if (due <= 0 || TryTransfer(id, Vault, due, MoneyReason.Decay) != MoneyResult.Ok) return;
        }
    }

    private MoneyResult Add(int id, long amount)
    {
        if (amount < 0) return MoneyResult.NotPositive;
        int row = RowOf(id);
        if (_balances[row] > long.MaxValue - amount) return MoneyResult.Overflow;
        _balances[row] += amount;
        return MoneyResult.Ok;
    }

    private int RowOf(int id)
    {
        if (_rows.TryGetValue(id, out int row)) return row;
        if (_count == _ids.Length)
        {
            Array.Resize(ref _ids, _count * 2);
            Array.Resize(ref _balances, _count * 2);
        }
        _ids[_count] = id;
        _balances[_count] = 0L;
        _rows.Add(id, _count);
        return _count++;
    }
}
