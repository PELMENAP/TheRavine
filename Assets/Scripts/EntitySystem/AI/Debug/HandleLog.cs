using System;

// Who put what where, for the simulation log only: no sense, reward or rule reads it. A bounded ring; the oldest records are lost first.
public sealed class HandleLog
{
    public const int Capacity = 256;

    private struct Entry
    {
        public long Cell;
        public int  Who;
        public ColonyStats Stats;
    }

    private readonly Entry[] _entries = new Entry[Capacity];
    private int _next;

    // A thing or a pile put away from the nest; the counts belong to the colony of the one who put it.
    public void NotePut(long cell, int who, ColonyStats stats, float moved)
    {
        if (stats == null) return;
        stats.RecordThingPut(moved);
        TryForget(cell, out _);
        _entries[_next] = new Entry { Cell = cell, Who = who, Stats = stats };
        _next = (_next + 1) % Capacity;
    }

    public void NoteTaken(long cell, int who)
    {
        if (TryForget(cell, out Entry entry)) entry.Stats.RecordThingRetaken(entry.Who == who);
    }

    public void NoteCritter(long cell)
    {
        if (TryForget(cell, out Entry entry)) entry.Stats.RecordPileEatenByCritter();
    }

    private bool TryForget(long cell, out Entry entry)
    {
        for (int i = 0; i < Capacity; i++)
        {
            if (_entries[i].Stats == null || _entries[i].Cell != cell) continue;
            entry = _entries[i];
            _entries[i] = default;
            return true;
        }
        entry = default;
        return false;
    }

    public void Clear() => Array.Clear(_entries, 0, Capacity);
}
