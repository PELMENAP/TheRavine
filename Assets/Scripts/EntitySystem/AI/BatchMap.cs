using System;

// Compact survey slots of one tick batch: the n-th agent that wrote a survey query gets batch slot n, so the survey
// job has no gaps, and an agent that wrote none has no slot (BatchIdx.Invalid), never a stale one.
public sealed class BatchMap
{
    private BatchIdx[] _slot;
    private int _length;
    private int _count;

    public BatchMap(int capacity) => _slot = new BatchIdx[Math.Max(capacity, 1)];

    public int Capacity => _slot.Length;
    public int Count => _count;

    // Between batches only, never inside the tick.
    public void EnsureCapacity(int capacity)
    {
        if (capacity > _slot.Length) _slot = new BatchIdx[capacity];
    }

    // `length` positions of the tick snapshot, all unmapped.
    public void Begin(int length)
    {
        _length = Math.Min(length, _slot.Length);
        _count = 0;
        Array.Clear(_slot, 0, _length);
    }

    public BatchIdx Next => new BatchIdx(_count);

    // Binds the next compact slot to a snapshot position; `slot` is the value of Next taken before the write.
    public void Commit(int position, BatchIdx slot)
    {
        if ((uint)position >= (uint)_length || slot != Next) return;
        _slot[position] = slot;
        _count++;
    }

    public BatchIdx SlotOf(int position) => (uint)position < (uint)_length ? _slot[position] : BatchIdx.Invalid;
}
