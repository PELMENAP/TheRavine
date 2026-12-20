using System;
using Unity.Collections;

// One persistent native array of per-agent rows, `stride` elements per row. The column owns its allocation (a class, so a
// copy of the reference never owns a second one) and fills every fresh and every vacated row with its reset value,
// which is not always default. Jobs take Array and index it themselves; the column adds nothing to a job.
public sealed class NativeColumn<T> : IDisposable where T : unmanaged
{
    private NativeArray<T> _data;
    private readonly T _reset;
    private readonly bool _customReset;
    private readonly int _stride;
    private int _rows;

    public NativeColumn(int rows, int stride = 1)
    {
        _stride = Math.Max(stride, 1);
        _rows = Math.Max(rows, 1);
        _data = new NativeArray<T>(_rows * _stride, Allocator.Persistent);
    }

    public NativeColumn(int rows, int stride, T resetValue)
    {
        _stride = Math.Max(stride, 1);
        _rows = Math.Max(rows, 1);
        _reset = resetValue;
        _customReset = true;
        _data = new NativeArray<T>(_rows * _stride, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        Fill(0, _data.Length);
    }

    public int Rows => _rows;
    public int Stride => _stride;
    public bool IsCreated => _data.IsCreated;
    public T ResetValue => _reset;

    // The array a job reads or writes. Valid until EnsureCapacity or Dispose; never cache it across a resize.
    public NativeArray<T> Array => _data;

    public T this[int element]
    {
        get => _data[element];
        set => _data[element] = value;
    }

    public int Start(int row) => row * _stride;

    public void ResetRow(int row)
    {
        if ((uint)row >= (uint)_rows) return;
        Fill(row * _stride, _stride);
    }

    public void CopyRow(int from, int to)
    {
        if (from == to || (uint)from >= (uint)_rows || (uint)to >= (uint)_rows) return;
        NativeArray<T>.Copy(_data, from * _stride, _data, to * _stride, _stride);
    }

    // Row `last` moves into row `index`, then row `last` returns to the reset value. Out-of-range rows are ignored.
    public void RemoveSwapBack(int index, int last)
    {
        if ((uint)index >= (uint)_rows || (uint)last >= (uint)_rows) return;
        CopyRow(last, index);
        ResetRow(last);
    }

    // Grows by doubling, keeps the contents and fills the new rows with the reset value. Only outside a job.
    public void EnsureCapacity(int rows)
    {
        if (rows <= _rows) return;
        int newRows = Math.Max(rows, _rows * 2);
        var grown = new NativeArray<T>(newRows * _stride, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        NativeArray<T>.Copy(_data, 0, grown, 0, _data.Length);
        var old = _data;
        _data = grown;
        _rows = newRows;
        Fill(old.Length, _data.Length - old.Length);
        old.Dispose();
    }

    public void Dispose()
    {
        if (_data.IsCreated) _data.Dispose();
    }

    private void Fill(int start, int count)
    {
        T value = _customReset ? _reset : default;
        for (int i = 0; i < count; i++) _data[start + i] = value;
    }
}
