using Unity.Mathematics;

// One time bucket of a good. Without trades it keeps the last price and shows no volume.
public struct PriceBucket
{
    // Volume-weighted price of the trades; zero while the good was never traded.
    public long Price;
    public long Min;
    public long Max;
    public long Volume;
    // Objects per chunk of the world when the bucket closed.
    public float Density;
}

// The price of every good over time: a fixed ring of buckets per good, filled by the trades of the exchange.
public sealed class PriceHistory
{
    private struct Open
    {
        public double Value;
        public long Volume;
        public long Min;
        public long Max;
        public long Last;
    }

    private readonly PriceBucket[] _closed;
    private readonly Open[] _open;
    private readonly double _seconds;
    private double _end = double.NaN;
    private int _head;

    public PriceHistory(int goods, int capacity, float bucketSeconds)
    {
        Capacity = math.max(capacity, 1);
        _closed = new PriceBucket[goods * Capacity];
        _open = new Open[goods];
        _seconds = math.max(bucketSeconds, 1f);
    }

    public int GoodCount => _open.Length;
    public int Capacity { get; }
    // Closed buckets of every good.
    public int Count { get; private set; }

    public void Record(int good, long price, int quantity)
    {
        if ((uint)good >= (uint)_open.Length || price <= 0 || quantity <= 0) return;
        ref Open open = ref _open[good];
        open.Value += (double)price * quantity;
        open.Min = open.Volume == 0 ? price : math.min(open.Min, price);
        open.Max = math.max(open.Max, price);
        open.Volume += quantity;
        open.Last = price;
    }

    public void Step(double now, GoodsCensus census)
    {
        if (double.IsNaN(_end)) _end = now + _seconds;
        // A long pause fills the ring once and no more.
        for (int i = 0; i < Capacity && now >= _end; i++)
        {
            for (int g = 0; g < _open.Length; g++)
            {
                _closed[g * Capacity + _head] = Current(g, Density(census, g));
                _open[g] = new Open { Last = _open[g].Last };
            }
            _head = (_head + 1) % Capacity;
            if (Count < Capacity) Count++;
            _end += _seconds;
        }
        if (now >= _end) _end = now + _seconds;
    }

    // The closed buckets oldest first and then the open one; returns how many were written.
    public int Read(int good, PriceBucket[] into, float density)
    {
        if ((uint)good >= (uint)_open.Length) return 0;
        int n = 0;
        for (int i = 0; i < Count && n < into.Length; i++)
            into[n++] = _closed[good * Capacity + (_head - Count + i + Capacity) % Capacity];
        if (n < into.Length) into[n++] = Current(good, density);
        return n;
    }

    private PriceBucket Current(int good, float density)
    {
        ref readonly Open open = ref _open[good];
        if (open.Volume == 0) return new PriceBucket { Price = open.Last, Min = open.Last, Max = open.Last, Density = density };
        long price = math.clamp((long)math.round(open.Value / open.Volume), open.Min, open.Max);
        return new PriceBucket { Price = price, Min = open.Min, Max = open.Max, Volume = open.Volume, Density = density };
    }

    private static float Density(GoodsCensus census, int good) => census != null && good < census.GoodCount ? census.Density(good) : 0f;
}
