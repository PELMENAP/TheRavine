using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;

public enum ColonyChannel : byte
{
    Food     = 0,
    Danger   = 1,
    Trail    = 2,
    KinDeath = 3,
    Explored = 4,
    Sickness = 5,
    Territory = 6,
    Count,
}

public unsafe struct ColonyFieldView
{
    [NativeDisableUnsafePtrRestriction] public float* Data;
    public float2 Origin;
    public float  InvCell;
    public int    Size;
    public int    Cells;

    public readonly bool TryIndex(float2 p, out int index)
    {
        int2 c = (int2)math.floor((p - Origin) * InvCell);
        if (math.any(c < 0) || math.any(c >= Size)) { index = -1; return false; }
        index = c.y * Size + c.x;
        return true;
    }

    // True when the field overlaps the square of the given side whose lower corner is `corner`.
    public readonly bool Covers(float2 corner, float side)
    {
        float extent = Size / InvCell;
        return corner.x < Origin.x + extent && corner.x + side > Origin.x && corner.y < Origin.y + extent && corner.y + side > Origin.y;
    }

    public readonly float At(ColonyChannel channel, int index) => Data[(int)channel * Cells + index];

    public readonly float FieldAt(ColonyChannel channel, float2 p) => TryIndex(p, out int i) ? At(channel, i) : 0f;
}

public static class ColonyFieldStats
{
    public const int PeakIndex    = 0;
    public const int PeakValue    = 1;
    public const int FoodMass     = 2;
    public const int FoodX        = 3;
    public const int FoodY        = 4;
    public const int DangerMass   = 5;
    public const int DangerX      = 6;
    public const int DangerY      = 7;
    public const int TotalMass    = 8;
    public const int Count        = 9;
}

[BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
public struct ColonyFieldDecayJob : IJob
{
    public NativeArray<float> Field;
    [ReadOnly] public NativeArray<float> Keep;
    [WriteOnly] public NativeArray<float> Stats;
    public int Cells;
    public int Size;

    public void Execute()
    {
        int channels = Keep.Length;
        int food     = (int)ColonyChannel.Food;
        int danger   = (int)ColonyChannel.Danger;

        float otherMass = 0f;
        for (int c = 0; c < channels; c++)
        {
            if (c == food || c == danger) continue;
            float k   = Keep[c];
            int   off = c * Cells;
            float sum = 0f;
            for (int i = 0; i < Cells; i++)
            {
                float v = Field[off + i] * k;
                Field[off + i] = v;
                sum += v;
            }
            otherMass += sum;
        }

        float kFood   = Keep[food];
        float kDanger = Keep[danger];
        int   fo = food * Cells;
        int   dO = danger * Cells;

        int   best    = -1;
        float bestVal = 0f;
        float mass = 0f, mx = 0f, my = 0f;
        float dMass = 0f, dx = 0f, dy = 0f;

        for (int y = 0; y < Size; y++)
        {
            int   row = y * Size;
            float rowF = 0f, rowFx = 0f;
            float rowD = 0f, rowDx = 0f;

            for (int x = 0; x < Size; x++)
            {
                int   i  = row + x;
                float fx = x + 0.5f;

                float f = Field[fo + i] * kFood;
                Field[fo + i] = f;
                if (f > bestVal) { bestVal = f; best = i; }
                rowF  += f;
                rowFx += f * fx;

                float d = Field[dO + i] * kDanger;
                Field[dO + i] = d;
                rowD  += d;
                rowDx += d * fx;
            }

            float fy = y + 0.5f;
            mass  += rowF;  mx += rowFx;  my += rowF * fy;
            dMass += rowD;  dx += rowDx;  dy += rowD * fy;
        }

        Stats[ColonyFieldStats.PeakIndex]  = best;
        Stats[ColonyFieldStats.PeakValue]  = bestVal;
        Stats[ColonyFieldStats.FoodMass]   = mass;
        Stats[ColonyFieldStats.FoodX]      = mass > 1e-6f ? mx / mass : 0f;
        Stats[ColonyFieldStats.FoodY]      = mass > 1e-6f ? my / mass : 0f;
        Stats[ColonyFieldStats.DangerMass] = dMass;
        Stats[ColonyFieldStats.DangerX]    = dMass > 1e-6f ? dx / dMass : 0f;
        Stats[ColonyFieldStats.DangerY]    = dMass > 1e-6f ? dy / dMass : 0f;
        Stats[ColonyFieldStats.TotalMass]  = otherMass + mass + dMass;
    }
}

[BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
public struct ColonyFieldShiftJob : IJob
{
    [ReadOnly] public NativeArray<float> Source;
    [WriteOnly] public NativeArray<float> Target;
    public int Cells;
    public int Size;
    public int Channels;
    public int2 Offset;

    public void Execute()
    {
        for (int c = 0; c < Channels; c++)
        {
            int off = c * Cells;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int sx = x + Offset.x;
                int sy = y + Offset.y;
                bool inside = sx >= 0 && sy >= 0 && sx < Size && sy < Size;
                Target[off + y * Size + x] = inside ? Source[off + sy * Size + sx] : 0f;
            }
        }
    }
}

public sealed unsafe class NestState : IDisposable
{
    public const int ChannelCount = (int)ColonyChannel.Count;

    public float2 Position { get; private set; }
    public float  Radius   { get; private set; }

    public float Storage;
    public float Stone;
    public int StonePlaced;
    public float Alarm { get; private set; }
    public float Hunger { get; private set; }
    public bool  AlarmHunt { get; private set; }

    public float2 FoodPeak { get; private set; }
    public bool   HasFoodPeak { get; private set; }
    public float2 Migration { get; private set; }
    public float  MigrationPressure => math.length(Migration);
    public float  DangerAtNest { get; private set; }
    public int    Relocations { get; private set; }
    public int    HungryAtNest;
    public int    NursesAtNest;

    private NativeArray<float> _field;
    private NativeArray<float> _scratch;
    private NativeArray<float> _keep;
    private NativeArray<float> _stats;
    private static readonly ProfilerMarker BeginMarker    = new("NestState.BeginTick");
    private static readonly ProfilerMarker EndMarker      = new("NestState.EndTick");
    private static readonly ProfilerMarker CompleteMarker = new("NestState.DecayComplete");

    private JobHandle _decay;
    private bool _decayScheduled;
    private bool _tickOpen;
    private bool _live;
    private ColonyFieldView _view;
    private readonly int   _size;
    private readonly int   _cells;
    private readonly float _cell;
    private float2 _origin;

    public NestState(float2 position)
    {
        var r = SimulationRules.Active;
        Position = position;
        Radius   = r.NestRadius;
        _size    = math.max(4, r.NestMapSize);
        _cells   = _size * _size;
        _cell    = math.max(0.5f, r.NestMapCellSize);
        _origin  = position - 0.5f * _size * _cell;

        _field   = new NativeArray<float>(_cells * ChannelCount, Allocator.Persistent);
        _scratch = new NativeArray<float>(_cells * ChannelCount, Allocator.Persistent);
        _keep    = new NativeArray<float>(ChannelCount, Allocator.Persistent);
        _stats   = new NativeArray<float>(ColonyFieldStats.Count, Allocator.Persistent);
        _stats[ColonyFieldStats.PeakIndex] = -1f;

        RefreshView();
    }

    private void RefreshView()
    {
        _view = new ColonyFieldView
        {
            Data    = (float*)NativeArrayUnsafeUtility.GetUnsafePtr(_field),
            Origin  = _origin,
            InvCell = 1f / _cell,
            Size    = _size,
            Cells   = _cells,
        };
    }

    public ColonyFieldView View => _view;

    public bool Contains(float2 p) => math.distancesq(p, Position) <= Radius * Radius;

    public bool Contains(float2 p, float radius) => math.distancesq(p, Position) <= radius * radius;

    public void Mark(ColonyChannel channel, float2 p, float amount)
    {
        if (!_view.TryIndex(p, out int i)) return;
        float* cell = _view.Data + (int)channel * _cells + i;
        *cell = math.min(*cell + amount, SimulationRules.Frame.NestMapMaxValue);
        if (amount > 0f) _live = true;
    }

    public void MarkPair(float2 p, ColonyChannel a, float amountA, ColonyChannel b, float amountB)
    {
        if (!_view.TryIndex(p, out int i)) return;
        float max = SimulationRules.Frame.NestMapMaxValue;
        float* ca = _view.Data + (int)a * _cells + i;
        float* cb = _view.Data + (int)b * _cells + i;
        *ca = math.min(*ca + amountA, max);
        *cb = math.min(*cb + amountB, max);
        if (amountA > 0f || amountB > 0f) _live = true;
    }

    public float FieldAt(ColonyChannel channel, float2 p) => _view.FieldAt(channel, p);

    public float ExploredShare(float threshold)
    {
        if (_decayScheduled || !_field.IsCreated || _cells <= 0) return -1f;
        float* data = _view.Data + (int)ColonyChannel.Explored * _cells;
        int hit = 0;
        for (int i = 0; i < _cells; i++)
            if (data[i] >= threshold) hit++;
        return (float)hit / _cells;
    }

    public float SampleDirection(float2 origin, float radius, int samples, float phase,
        float foodWeight, float dangerWeight, out float2 bestDir)
    {
        samples = math.max(samples, 1);
        float best = float.MinValue, worst = float.MaxValue;
        bestDir = float2.zero;
        float step = 2f * math.PI / samples;

        for (int k = 0; k < samples; k++)
        {
            math.sincos(phase + k * step, out float sa, out float ca);
            float2 d = new float2(ca, sa);
            float2 p = origin + d * radius;

            float v = 0f;
            if (_view.TryIndex(p, out int i))
                v = foodWeight * _view.At(ColonyChannel.Food, i) - dangerWeight * _view.At(ColonyChannel.Danger, i);

            if (v > best) { best = v; bestDir = d; }
            if (v < worst) worst = v;
        }
        return best - worst;
    }

    public float SampleExtreme(float2 origin, float radius, int samples, float phase, ColonyChannel channel,
        bool seekMin, out float2 bestDir)
    {
        samples = math.max(samples, 1);
        float best = float.MaxValue, worst = float.MinValue;
        bestDir = float2.zero;
        float step = 2f * math.PI / samples;
        float sign = seekMin ? 1f : -1f;

        for (int k = 0; k < samples; k++)
        {
            math.sincos(phase + k * step, out float sa, out float ca);
            float2 d = new float2(ca, sa);
            float  v = sign * _view.FieldAt(channel, origin + d * radius);
            if (v < best) { best = v; bestDir = d; }
            if (v > worst) worst = v;
        }
        return worst - best;
    }

    public bool TryGetDangerCentroid(float minMass, out float2 position)
    {
        position = default;
        if (_decayScheduled || !_stats.IsCreated || _stats[ColonyFieldStats.DangerMass] <= minMass) return false;

        position = _origin + new float2(_stats[ColonyFieldStats.DangerX], _stats[ColonyFieldStats.DangerY]) * _cell;
        return true;
    }

    public void RelieveHunger(float amount) => Hunger = math.max(0f, Hunger - math.max(0f, amount));

    public void RaiseAlarm(float amount) => Alarm = math.min(1f, Alarm + math.max(0f, amount));

    public void RaiseHunger(float amount) => Hunger = math.min(1f, Hunger + math.max(0f, amount));

    public void BeginTick(float dt)
    {
        using var scope = BeginMarker.Auto();
        _decayScheduled = false;
        _tickOpen = false;
        if (dt <= 0f) return;
        _tickOpen = true;
        if (!_live) return;
        var r = SimulationRules.Active;

        for (int c = 0; c < ChannelCount; c++)
            _keep[c] = math.exp(-dt / math.max(r.ColonyChannelTau(c), 1e-3f));

        _decay = new ColonyFieldDecayJob
        {
            Field = _field,
            Keep  = _keep,
            Stats = _stats,
            Cells = _cells,
            Size  = _size,
        }.Schedule();
        _decayScheduled = true;
    }

    public void EndTick(float dt, int membersNearNest, float scarcity = 0f, float pressure = 0f)
    {
        using var scope = EndMarker.Auto();
        if (!_tickOpen) return;
        _tickOpen = false;
        var r = SimulationRules.Active;
        if (_decayScheduled)
        {
            _decayScheduled = false;
            using (CompleteMarker.Auto()) _decay.Complete();
            if (_stats[ColonyFieldStats.TotalMass] < r.NestIdleMass) Settle();
        }

        int peak = (int)_stats[ColonyFieldStats.PeakIndex];
        HasFoodPeak = peak >= 0 && _stats[ColonyFieldStats.PeakValue] >= r.NestFoodPeakMin;
        if (HasFoodPeak)
            FoodPeak = _origin + (new float2(peak % _size, peak / _size) + 0.5f) * _cell;

        Alarm     = Alarm * math.exp(-dt / math.max(r.AlarmTau, 1e-3f));
        Hunger    = Hunger * math.exp(-dt / math.max(r.ColonyHungerTau, 1e-3f));
        AlarmHunt = membersNearNest >= r.AlarmHuntMinMembers;
        DangerAtNest = FieldAt(ColonyChannel.Danger, Position);

        UpdateMigration(dt, r, scarcity, pressure);
    }

    private void Settle()
    {
        UnsafeUtility.MemClear(_field.GetUnsafePtr(), (long)_field.Length * sizeof(float));
        for (int i = 0; i < ColonyFieldStats.Count; i++) _stats[i] = 0f;
        _stats[ColonyFieldStats.PeakIndex] = -1f;
        _live = false;
    }

    private void UpdateMigration(float dt, SimulationRules r, float scarcity, float pressure)
    {
        float2 toFood = float2.zero;
        if (_stats[ColonyFieldStats.FoodMass] > 1e-3f)
            toFood = math.normalizesafe(_origin + new float2(_stats[ColonyFieldStats.FoodX], _stats[ColonyFieldStats.FoodY]) * _cell - Position);

        float2 fromDanger = float2.zero;
        if (_stats[ColonyFieldStats.DangerMass] > 1e-3f)
            fromDanger = math.normalizesafe(Position - (_origin + new float2(_stats[ColonyFieldStats.DangerX], _stats[ColonyFieldStats.DangerY]) * _cell));

        float hunger = r.MigrationHungerWeight * math.max(Hunger, scarcity);
        float danger = r.MigrationDangerWeight * math.saturate(DangerAtNest + pressure);
        float2 target = hunger * toFood + danger * fromDanger;

        float k = 1f - math.exp(-dt / math.max(r.MigrationTau, 1e-3f));
        Migration = math.lerp(Migration, target, k);
    }

    public void Relocate(float2 position)
    {
        float2 newOrigin = position - 0.5f * _size * _cell;
        int2   offset    = (int2)math.round((newOrigin - _origin) / _cell);
        if (math.all(offset == 0)) return;

        new ColonyFieldShiftJob
        {
            Source   = _field,
            Target   = _scratch,
            Cells    = _cells,
            Size     = _size,
            Channels = ChannelCount,
            Offset   = offset,
        }.Run();

        (_field, _scratch) = (_scratch, _field);
        _origin  = _origin + (float2)offset * _cell;
        Position = _origin + 0.5f * _size * _cell;
        Migration = float2.zero;
        Relocations++;
        RefreshView();
    }

    public void Dispose()
    {
        if (_decayScheduled)
        {
            _decay.Complete();
            _decayScheduled = false;
        }
        if (_field.IsCreated)   _field.Dispose();
        if (_scratch.IsCreated) _scratch.Dispose();
        if (_keep.IsCreated)    _keep.Dispose();
        if (_stats.IsCreated)   _stats.Dispose();
    }
}
