using Unity.Mathematics;
using TheRavine.Generator;

// Counts the tradable objects lying in the simulated chunks, a few chunks per step. A pass gives the density per chunk of every good
// and moves its slow average; density rather than the total, so the size of the window does not move prices.
public sealed class GoodsCensus
{
    private readonly int[] _goods;
    private readonly long[] _counts;
    private readonly float[] _density;
    private readonly float[] _average;
    private long[] _keys = new long[64];
    private int _keyCount;
    private int _cursor;
    private int _chunks;
    private double _lastPass = double.NaN;

    public GoodsCensus(int[] goods)
    {
        _goods = goods;
        _counts = new long[goods.Length];
        _density = new float[goods.Length];
        _average = new float[goods.Length];
    }

    public int GoodCount => _goods.Length;
    public int GoodAt(int index) => _goods[index];
    public int Passes { get; private set; }
    public float Density(int index) => _density[index];
    public float Average(int index) => _average[index];

    public void Step(MapGenerator map, int chunkBudget, double now, float averageSeconds)
    {
        if (_cursor >= _keyCount)
        {
            _keyCount = map.CopyLoadedChunkKeys(ref _keys);
            _cursor = 0;
            BeginPass();
        }

        long center = map.WindowCenter;
        int rings = map.NalRingCount;
        for (int n = 0; n < chunkBudget && _cursor < _keyCount; n++)
        {
            long key = _keys[_cursor++];
            if (MapGenerator.SimRingOf(center, rings, key) >= 0 && map.TryGetChunk(key, out ChunkData chunk)) Count(chunk);
        }

        if (_cursor >= _keyCount) EndPass(now, averageSeconds);
    }

    internal void BeginPass()
    {
        System.Array.Clear(_counts, 0, _counts.Length);
        _chunks = 0;
    }

    internal void Count(ChunkData chunk)
    {
        if (!chunk.Objects.IsCreated) return;
        _chunks++;
        var objects = chunk.Objects;
        for (int i = 0; i < objects.Length; i++)
        {
            var instance = objects[i];
            for (int g = 0; g < _goods.Length; g++)
            {
                if (instance.PrefabID != _goods[g]) continue;
                _counts[g] += math.max(instance.Amount, 0);
                break;
            }
        }
    }

    internal void EndPass(double now, float averageSeconds)
    {
        if (_chunks == 0) return;
        float alpha = double.IsNaN(_lastPass) ? 0f : 1f - math.exp(-(float)(now - _lastPass) / math.max(averageSeconds, 1f));
        _lastPass = now;
        for (int g = 0; g < _goods.Length; g++)
        {
            _density[g] = (float)_counts[g] / _chunks;
            // A good without history starts at what is seen; one restored from a save moves from its saved average.
            _average[g] = _average[g] > 0f ? math.lerp(_average[g], _density[g], alpha) : _density[g];
        }
        Passes++;
    }

    public void Capture(out int[] goods, out float[] averages)
    {
        goods = (int[])_goods.Clone();
        averages = (float[])_average.Clone();
    }

    public void Restore(int[] goods, float[] averages)
    {
        if (goods == null || averages == null) return;
        for (int i = 0; i < goods.Length && i < averages.Length; i++)
            for (int g = 0; g < _goods.Length; g++)
                if (_goods[g] == goods[i]) _average[g] = averages[i];
    }
}
