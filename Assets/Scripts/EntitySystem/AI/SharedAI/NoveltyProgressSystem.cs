using System;
using Unity.Mathematics;

public sealed class NoveltyProgressSystem : IAgentSoaTable, IDisposable
{
    private readonly int _capacity;
    private readonly NativeColumn<float> _fast;
    private readonly NativeColumn<float> _slow;
    private readonly NativeColumn<byte>  _primed;

    public NoveltyProgressSystem(int capacity)
    {
        _capacity = math.max(capacity, 1);
        _fast   = new NativeColumn<float>(_capacity);
        _slow   = new NativeColumn<float>(_capacity);
        _primed = new NativeColumn<byte>(_capacity);
    }

    public void Reset(int index)
    {
        if ((uint)index >= (uint)_capacity) return;
        _fast[index]   = 0f;
        _slow[index]   = 0f;
        _primed[index] = 0;
    }

    public float Fast(int index) => _fast[index];
    public float Slow(int index) => _slow[index];

    public float Step(int index, float error, float fastRate, float slowRate)
    {
        if ((uint)index >= (uint)_capacity || !math.isfinite(error)) return 0f;

        if (_primed[index] == 0)
        {
            _fast[index]   = error;
            _slow[index]   = error;
            _primed[index] = 1;
            return 0f;
        }

        float fast = _fast[index] + fastRate * (error - _fast[index]);
        float slow = _slow[index] + slowRate * (error - _slow[index]);
        _fast[index] = fast;
        _slow[index] = slow;
        return math.max(0f, slow - fast);
    }

    public void RemoveSwapBack(int index, int last)
    {
        _fast.RemoveSwapBack(index, last);
        _slow.RemoveSwapBack(index, last);
        _primed.RemoveSwapBack(index, last);
    }

    public void Dispose()
    {
        _fast.Dispose();
        _slow.Dispose();
        _primed.Dispose();
    }
}
