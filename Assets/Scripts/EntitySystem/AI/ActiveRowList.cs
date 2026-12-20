using System;
using Unity.Collections;

// The agent rows whose inputs were written for the current tick batch, each exactly once. The instinct and utility
// jobs run over these rows and nothing else: a dense interval as a plain range, anything else through Rows.
// Indexing contract of the parallel jobs: every entry of Rows[0..Count) is unique and below Capacity, which TryAdd
// enforces with a per-row epoch stamp; so two job threads never write the same row.
// Begin and TryAdd must not run while a job scheduled from this list is in flight (the safety system throws).
public sealed class ActiveRowList : IDisposable
{
    private NativeArray<int> _rows;
    private readonly int[] _stamp;
    private int _epoch;
    private int _count;
    private int _min;
    private int _max;

    public ActiveRowList(int capacity)
    {
        capacity = Math.Max(capacity, 1);
        _rows  = new NativeArray<int>(capacity, Allocator.Persistent);
        _stamp = new int[capacity];
        Begin();
    }

    public int Capacity => _rows.IsCreated ? _rows.Length : 0;
    public int Count => _count;
    public int Min => _count > 0 ? _min : -1;
    public int Max => _count > 0 ? _max : -1;
    public NativeArray<int> Rows => _rows;

    // The rows form the interval Min..Max without gaps; true for one row, false for none.
    public bool IsContiguous => _count > 0 && _max - _min + 1 == _count;

    // Rows a contiguous range schedule would cover: Min..Max, inactive rows between them included.
    public int Span => _count > 0 ? _max - _min + 1 : 0;

    public AgentIdx RowAt(int position) => (uint)position < (uint)_count ? new AgentIdx(_rows[position]) : AgentIdx.Invalid;

    public void Begin()
    {
        if (_epoch >= int.MaxValue - 1)
        {
            Array.Clear(_stamp, 0, _stamp.Length);
            _epoch = 0;
        }
        _epoch++;
        _count = 0;
        _min = int.MaxValue;
        _max = -1;
    }

    // False for an invalid or out-of-range row and for a row already in the list; the list is unchanged then.
    public bool TryAdd(AgentIdx row)
    {
        int i = row.Value;
        if ((uint)i >= (uint)_stamp.Length || _stamp[i] == _epoch) return false;

        _stamp[i] = _epoch;
        _rows[_count++] = i;
        if (i < _min) _min = i;
        if (i > _max) _max = i;
        return true;
    }

    public void Dispose()
    {
        if (_rows.IsCreated) _rows.Dispose();
    }
}
