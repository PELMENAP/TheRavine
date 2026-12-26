using Unity.Mathematics;

public sealed class WarmthField
{
    private readonly float[] _heat;
    private readonly float[] _protectedHeat;
    private readonly int[] _protectedCells;
    private int _protectedCount;
    private readonly int     _mask;
    private readonly float   _invCell;
    private readonly float   _cellSize;
    private float _scale = 1f;

    private const float RenormalizeBelow = 1e-12f;

    public float Total { get; private set; }
    public float CellSize => _cellSize;

    public WarmthField(float cellSize, int buckets)
    {
        int n = math.ceilpow2(math.max(buckets, 1));
        _heat     = new float[n];
        _protectedHeat = new float[n];
        _protectedCells = new int[n];
        _mask     = n - 1;
        _cellSize = math.max(cellSize, 0.01f);
        _invCell  = 1f / _cellSize;
    }

    public int Index(float2 position)
        => EntitySpatialGrid.HashCell((int)math.floor(position.x * _invCell), (int)math.floor(position.y * _invCell), _mask);

    public float Read(int index) => _heat[index] * _scale;

    public void Add(int index, float amount)
    {
        _heat[index] += amount / _scale;
        Total        += amount;
    }

    // Overlapping footprints protect each heat bucket once, at the strongest enclosure.
    internal void Protect(int index, float share)
    {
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
            Add(index, restore);
            held += restore;
        }
        _protectedCount = 0;
        return lost - held;
    }

    public float Decay(float factor)
    {
        float lost = Total * (1f - factor);
        Total  *= factor;
        _scale *= factor;
        if (_scale < RenormalizeBelow) Renormalize();
        return lost;
    }

    private void Renormalize()
    {
        float total = 0f;
        for (int i = 0; i < _heat.Length; i++)
        {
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
