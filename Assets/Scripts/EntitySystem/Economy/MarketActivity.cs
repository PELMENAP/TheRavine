using System;
using Unity.Mathematics;

// Closed observations and a separate open row. Missing ratios use -1, never a zero price or NaN.
public sealed class MarketActivity
{
    public enum Metric { Output, Workers, Productivity, Turnover, Velocity, Debt, Food, Fuel, Shadow, Vault, Index, Coverage, Count }
    [Flags] public enum Phase { Unknown = 0, Stable = 1, Boom = 2, Cooling = 4, Recession = 8, Inflation = 16, Deflation = 32, DebtStress = 64 }
    private const int Prices = (int)Metric.Count;
    private readonly double[] _rows;
    private readonly SimulationRules _rules;
    private readonly int _stride, _capacity, _goods;
    private double _elapsed;
    private int _head;
    public int Count { get; private set; }
    public long WarmFills, WarmVolume;
    public double Seconds => _rules.PriceBucketSeconds;
    public int Window => _rules.CycleWindow;
    public int Goods => _goods;
    public int Required => Window * 3;
    internal bool Due(double dt) => _elapsed + dt >= Seconds;

    public MarketActivity(SimulationRules rules)
    {
        _rules = rules;
        _goods = rules.EconomyGoodCount;
        _capacity = math.max(1, rules.PriceBucketCount);
        _stride = Prices + 2 * _goods;
        _rows = new double[(_capacity + 1) * _stride];
    }

    private ref double Open(Metric m) => ref _rows[_head * _stride + (int)m];
    private double At(int age, int column) => age < 0 || age >= Count ? -1 :
        _rows[(_head + _capacity - age) % (_capacity + 1) * _stride + column];
    public double Read(Metric m, int age = 0) => At(age, (int)m);

    public void Fill(int index, int quantity, long price, bool shadow, bool vault)
    {
        double value = quantity * (double)price;
        if (shadow) { Open(Metric.Shadow) += value; return; }
        if (vault) { Open(Metric.Vault) += value; return; }
        Open(Metric.Turnover) += value;
        if ((uint)index >= _goods) return;
        int offset = _head * _stride + Prices + 2 * index;
        _rows[offset] += value;
        _rows[offset + 1] += quantity;
    }

    public void Record(double output, double eaten, double burned)
    {
        Open(Metric.Output) += output;
        Open(Metric.Food) += eaten;
        Open(Metric.Fuel) += burned;
    }

    public void Step(double dt, int workers, double money, double debt, double food, double fuel)
    {
        _elapsed += dt;
        if (_elapsed < Seconds) return;
        // A gap cannot be partitioned into invented observations.
        if (_elapsed >= 2 * Seconds) { Count = 0; Array.Clear(_rows, 0, _rows.Length); _elapsed %= Seconds; return; }
        _elapsed -= Seconds;
        Open(Metric.Workers) = workers;
        Open(Metric.Productivity) = workers > 0 ? Open(Metric.Output) / workers : -1;
        Open(Metric.Velocity) = money > 0 ? Open(Metric.Turnover) / money : -1;
        Open(Metric.Debt) = money > 0 ? debt / money : -1;
        Open(Metric.Food) = Days(food, Open(Metric.Food));
        Open(Metric.Fuel) = Days(fuel, Open(Metric.Fuel));
        double basket = 0, basis = 0;
        int covered = 0;
        for (int i = 0; i < _goods; i++)
        {
            int offset = _head * _stride + Prices + 2 * i;
            double units = _rows[offset + 1];
            if (units <= 0) continue;
            basket += _rows[offset] /= units;
            basis += _rules.GoodAt(i).basePrice;
            covered++;
        }
        Open(Metric.Coverage) = covered;
        Open(Metric.Index) = covered == _goods && basis > 0 ? 100 * basket / basis : -1;
        _head = (_head + 1) % (_capacity + 1);
        Count = math.min(_capacity, Count + 1);
        Array.Clear(_rows, _head * _stride, _stride);
    }

    private double Days(double stock, double use) => use > 0 ? stock / use * Seconds / _rules.ReserveDaySeconds : -1;

    private double Mean(int column, int window)
    {
        double total = 0;
        for (int i = 0; i < Window; i++)
        {
            double value = At(window * Window + i, column);
            if (value < 0) return -1;
            total += value;
        }
        return total / Window;
    }

    public double Change(Metric metric, int window = 0) => Growth((int)metric, window);
    private double Growth(int column, int window)
    {
        double previous = Mean(column, window + 1), current = Mean(column, window);
        return previous > 0 && current >= 0 ? current / previous - 1 : double.NaN;
    }

    public Phase Diagnose()
    {
        if (Count < Required) return Phase.Unknown;
        double threshold = _rules.CycleChange;
        var phase = Phase.Stable;
        double now = Change(Metric.Output), before = Change(Metric.Output, 1);
        if (now < -threshold && before < -threshold) phase |= Phase.Recession;
        if (now > 0 && before > now + threshold) phase |= Phase.Cooling;
        if (now > threshold && before > threshold && Change(Metric.Productivity) > threshold &&
            Change(Metric.Productivity, 1) > threshold) phase |= Phase.Boom;
        if (Mean((int)Metric.Debt, 0) >= _rules.DebtStressRatio && Mean((int)Metric.Debt, 1) >= _rules.DebtStressRatio)
            phase |= Phase.DebtStress;
        int up = 0, down = 0;
        for (int i = 0; i < _goods; i++)
        {
            int col = Prices + 2 * i;
            if (Growth(col, 0) > threshold && Growth(col, 1) > threshold) up++;
            if (Growth(col, 0) < -threshold && Growth(col, 1) < -threshold) down++;
        }
        if (_goods > 1 && up * 2 > _goods && Change(Metric.Index) > threshold && Change(Metric.Index, 1) > threshold)
            phase |= Phase.Inflation;
        if (_goods > 1 && down * 2 > _goods && Change(Metric.Index) < -threshold && Change(Metric.Index, 1) < -threshold)
            phase |= Phase.Deflation;
        return phase;
    }

    public long[] Capture()
    {
        var data = new long[7 + 2 * _goods + _rows.Length];
        data[0] = Count; data[1] = _head; data[2] = BitConverter.DoubleToInt64Bits(_elapsed);
        data[3] = WarmFills; data[4] = WarmVolume; data[5] = _goods; data[6] = BitConverter.DoubleToInt64Bits(Seconds);
        int j = 7;
        for (int i = 0; i < _goods; i++)
        {
            data[j++] = _rules.GoodAt(i).objectId;
            data[j++] = _rules.GoodAt(i).basePrice;
        }
        Buffer.BlockCopy(_rows, 0, data, j * sizeof(long), _rows.Length * sizeof(double));
        return data;
    }

    public bool Restore(long[] data)
    {
        if (data == null) return true;
        if (data.Length != 7 + 2 * _goods + _rows.Length || data[0] < 0 || data[0] > _capacity ||
            data[1] < 0 || data[1] > _capacity || data[3] < 0 || data[4] < 0 || data[5] != _goods ||
            BitConverter.Int64BitsToDouble(data[6]) != Seconds) return false;
        int j = 7;
        for (int i = 0; i < _goods; i++)
            if (data[j++] != _rules.GoodAt(i).objectId || data[j++] != _rules.GoodAt(i).basePrice) return false;
        double elapsed = BitConverter.Int64BitsToDouble(data[2]);
        if (!(elapsed >= 0 && elapsed < Seconds)) return false;
        for (int i = j; i < data.Length; i++)
        {
            double value = BitConverter.Int64BitsToDouble(data[i]);
            if (!(value >= -1 && value <= float.MaxValue)) return false;
        }
        Count = (int)data[0]; _head = (int)data[1]; _elapsed = elapsed;
        WarmFills = data[3]; WarmVolume = data[4];
        Buffer.BlockCopy(data, j * sizeof(long), _rows, 0, _rows.Length * sizeof(double));
        return true;
    }
}
