using Unity.Mathematics;

public sealed class WarmthField
{
    private readonly float[] _heat;
    private readonly float[] _protectedHeat;
    private readonly int[] _protectedCells;
    private int _protectedCount;
    private readonly System.Collections.Generic.Dictionary<long, int> _slots;
    private readonly long[] _keys;
    private readonly float[] _combustion;
    public float UsefulFuel { get; private set; }
    public float Insulated { get; private set; }
    private readonly float[] _fuel;
    private readonly int[] _burning;
    private int _fires, _cursor;
    public float Reserve { get; private set; }
    public float Displaced { get; private set; }
    public int Saturations { get; private set; }
    private readonly float   _invCell;
    private readonly float   _cellSize;
    private float _scale = 1f;

    private const float RenormalizeBelow = 1e-12f;

    public float Total { get; private set; }
    public float CellSize => _cellSize;

    public WarmthField(float cellSize, int buckets)
    {
        int n = math.max(buckets, 16);
        _heat     = new float[n];
        _protectedHeat = new float[n];
        _protectedCells = new int[n];
        _slots = new System.Collections.Generic.Dictionary<long, int>(n);
        _keys = new long[n];
        _combustion = new float[n];
        _fuel = new float[n];
        _burning = new int[n];
        _cellSize = math.max(cellSize, 0.01f);
        _invCell  = 1f / _cellSize;
    }

    private long Key(float2 position)
        => ((long)(int)math.floor(position.x * _invCell) << 32) | (uint)(int)math.floor(position.y * _invCell);

    public int Index(float2 position) => Slot(Key(position));
    public int Find(float2 position) => _slots.TryGetValue(Key(position), out int index) ? index : -1;

    private int Slot(long key)
    {
        if (_slots.TryGetValue(key, out int index)) return index;
        index = _slots.Count;
        if (index == _keys.Length)
        {
            Saturations++;
            for (int i = 0; i < _keys.Length; i++)
            {
                int next = _cursor++;
                if (_cursor == _keys.Length) _cursor = 0;
                if (_fuel[next] > 0f || _protectedHeat[next] > 0f) continue;
                index = next;
                break;
            }
            if (index == _keys.Length) return -1;
            _slots.Remove(_keys[index]);
            Displaced += Read(index);
            Total -= Read(index);
            _combustion[index] = 0f;
            _heat[index] = 0f;
        }
        _keys[index] = key;
        _slots.Add(key, index);
        return index;
    }

    public float Fuel(int index) => index < 0 ? 0f : _fuel[index];

    public void Store(int index, float energy)
    {
        if (index < 0 || !(energy > 0f)) return;
        if (_fuel[index] == 0f) _burning[_fires++] = index;
        _fuel[index] += energy;
        Reserve += energy;
    }

    public float Burn(float budgetPerSite)
    {
        if (!(budgetPerSite > 0f)) return 0f;
        float burned = 0f;
        for (int i = _fires - 1; i >= 0; i--)
        {
            int cell = _burning[i];
            float amount = math.min(_fuel[cell], budgetPerSite);
            _fuel[cell] -= amount;
            if (_fuel[cell] == 0f) _burning[i] = _burning[--_fires];
            AddFuel(cell, amount);
            burned += amount;
        }
        Reserve = _fires == 0 ? 0f : math.max(0f, Reserve - burned);
        return burned;
    }

    public System.Collections.Generic.Dictionary<long, float> CaptureFuel()
    {
        var result = new System.Collections.Generic.Dictionary<long, float>(_fires);
        for (int i = 0; i < _fires; i++) result.Add(_keys[_burning[i]], _fuel[_burning[i]]);
        return result;
    }

    public void RestoreFuel(System.Collections.Generic.Dictionary<long, float> fuel)
    {
        if (fuel == null) return;
        if (fuel.Count > _keys.Length) throw new System.IO.InvalidDataException("Fuel exceeds warmth capacity");
        foreach (var pair in fuel) Store(Slot(pair.Key), pair.Value);
    }

    public float Read(int index) => index < 0 ? 0f : _heat[index] * _scale;

    public void AddFuel(int index, float amount)
    {
        Add(index, amount);
        _combustion[index] += amount / _scale;
    }

    public void Exchange(int index, float drawn, float emitted, float metabolism)
    {
        if (index >= 0 && drawn > 0f && _heat[index] > 0f)
        {
            float fuel = drawn * math.saturate(_combustion[index] / _heat[index]);
            UsefulFuel += fuel * metabolism;
            _combustion[index] = math.max(0f, _combustion[index] - fuel / _scale);
        }
        Add(index, emitted - drawn);
    }

    public void Add(int index, float amount)
    {
        if (index < 0) { Displaced += amount; return; }
        _heat[index] += amount / _scale;
        Total        += amount;
    }

    // Overlapping footprints protect each heat bucket once, at the strongest enclosure.
    internal void Protect(int index, float share)
    {
        if (index < 0) return;
        float heat = Read(index) * share;
        if (!(heat > _protectedHeat[index])) return;
        if (_protectedHeat[index] == 0f) _protectedCells[_protectedCount++] = index;
        _protectedHeat[index] = heat;
    }

    internal float DecayProtected(float factor)
    {
        float lost = Decay(factor);
        float held = 0f;
        for (int i = 0; i < _protectedCount; i++)
        {
            int index = _protectedCells[i];
            float restore = _protectedHeat[index] * (1f - factor);
            _protectedHeat[index] = 0f;
            if (_heat[index] > 0f) _combustion[index] += restore / _scale * math.saturate(_combustion[index] / _heat[index]);
            Add(index, restore);
            held += restore;
        }
        _protectedCount = 0;
        Insulated += held;
        return lost - held;
    }

    public float Decay(float factor)
    {
        float lost = Total * (1f - factor);
        Total  *= factor;
        _scale *= factor;
        if (_scale < RenormalizeBelow) Renormalize();
        lost += Displaced;
        Displaced = 0f;
        return lost;
    }

    private void Renormalize()
    {
        float total = 0f;
        for (int i = 0; i < _heat.Length; i++)
        {
            _combustion[i] *= _scale;
            float h = _heat[i];
            if (h == 0f) continue;
            h *= _scale;
            total += h;
            _heat[i] = h;
        }
        Total  = total;
        _scale = 1f;
    }
}
