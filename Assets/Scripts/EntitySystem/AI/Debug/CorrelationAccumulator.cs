public struct CorrelationAccumulator
{
    public int Count;
    private double _sx, _sy, _sxx, _syy, _sxy;

    public void Reset() => this = default;

    public void Add(float x, float y)
    {
        Count++;
        _sx += x;
        _sy += y;
        _sxx += (double)x * x;
        _syy += (double)y * y;
        _sxy += (double)x * y;
    }

    public bool TryGet(int minCount, out float r)
    {
        r = 0f;
        if (Count < minCount || Count < 2) return false;
        double n = Count;
        double vx = _sxx - _sx * _sx / n;
        double vy = _syy - _sy * _sy / n;
        if (!(vx > 1e-12) || !(vy > 1e-12)) return false;
        double c = _sxy - _sx * _sy / n;
        r = (float)System.Math.Max(-1d, System.Math.Min(1d, c / System.Math.Sqrt(vx * vy)));
        return true;
    }
}
