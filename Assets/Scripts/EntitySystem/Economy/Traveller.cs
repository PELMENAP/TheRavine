using System;
using System.Collections.Generic;
using Unity.Mathematics;

// A load that goes overland: a caravan or a peddler.
public abstract class Traveller
{
    public const int MaxWay = 96;

    public float2 Position;
    public float Stuck;
    // The shortest way left so far.
    public float Best;
    public sbyte Turn = 1;
    // The turning points ahead and the way left from each; a long way is planned in parts.
    public bool Planned;
    public int WayCount;
    public int WayAt;
    public bool WayGoesOn;
    public readonly float2[] Way = new float2[MaxWay];
    public readonly float[] Rest = new float[MaxWay];

    protected void ClearWay()
    {
        Position = default;
        Stuck = Best = 0f;
        Turn = 1;
        Forget();
    }

    // The target changed: the way is planned again at the next step.
    public void Forget()
    {
        Planned = WayGoesOn = false;
        WayCount = WayAt = 0;
    }

    public void Head(float2 target)
    {
        Forget();
        Stuck = 0f;
        Best = math.distance(Position, target);
    }
}

// Plans the way around water and ravine walls (A* over a coarse grid) and walks it, feeling around what the grid did not see.
public sealed class Wayfinder
{
    private const int MaxCells = 16384;
    private const int MaxBlocked = 256;

    private readonly SimulationRules _rules;
    // Pairs found without a way and when to look again: a search that fails walks the whole grid.
    private readonly Dictionary<(int2, int2), double> _blocked = new();
    private readonly float[] _cost = new float[MaxCells];
    private readonly float[] _speed = new float[MaxCells];
    private readonly int[] _from = new int[MaxCells];
    private readonly int[] _seen = new int[MaxCells];
    private readonly bool[] _closed = new bool[MaxCells];
    private int[] _heap = new int[1024];
    private float[] _keys = new float[1024];
    private readonly float2[] _turns = new float2[MaxCells];
    private readonly float[] _rests = new float[MaxCells];
    private int _heapCount;
    private int _search;
    private int _width;
    private float _cell;
    private float2 _origin;

    public Wayfinder(SimulationRules rules) => _rules = rules;

    public bool CanReach(ICaravanWorld world, float2 from, float2 to)
    {
        if (world == null) return true;
        var pair = ((int2)math.floor(from), (int2)math.floor(to));
        double now = SimulationClock.TimeD;
        if (_blocked.TryGetValue(pair, out double again) && now < again) return false;
        if (Search(world, from, to, out _, out _)) return true;

        if (_blocked.Count >= MaxBlocked) _blocked.Clear();
        _blocked[pair] = now + math.max(_rules.CaravanInterval, 30f);
        return false;
    }

    // Returns the way left. Without a way through it goes straight and feels its way, as far as it gets.
    public float Step(ICaravanWorld world, Traveller t, float2 target, float dt)
    {
        if (!t.Planned) Plan(world, t, target);
        while (t.WayAt < t.WayCount && math.distance(t.Position, t.Way[t.WayAt]) <= _rules.CaravanPathCell * 0.5f) t.WayAt++;
        if (t.WayAt == t.WayCount && t.WayGoesOn) Plan(world, t, target);

        bool turning = t.WayAt < t.WayCount;
        float2 goal = turning ? t.Way[t.WayAt] : target;
        float2 to = goal - t.Position;
        float distance = math.length(to);
        float step = math.min(_rules.CaravanSpeed * dt, distance);
        if (step > 0f)
        {
            float2 direction = to / distance;
            float probe = math.min(math.max(step, _rules.CaravanProbe), distance);
            // Straight ahead first, then ever further aside, the side that worked last first.
            for (int k = 0; k < 8; k++)
            {
                float angle = math.radians(45f * ((k + 1) / 2)) * ((k & 1) == 1 ? t.Turn : -t.Turn);
                math.sincos(angle, out float sin, out float cos);
                float2 heading = new(direction.x * cos - direction.y * sin, direction.x * sin + direction.y * cos);
                float speed = world != null ? world.Speed(t.Position, t.Position + heading * probe) : 1f;
                if (!(speed > 0f)) continue;
                t.Position += heading * (step * math.min(speed, 1f));
                if (k > 0) t.Turn = angle > 0f ? (sbyte)1 : (sbyte)-1;
                break;
            }
        }

        float left = math.distance(t.Position, goal) + (turning ? t.Rest[t.WayAt] : 0f);
        if (left < t.Best - _rules.CaravanProgressStep)
        {
            t.Best = left;
            t.Stuck = 0f;
        }
        else t.Stuck += dt;
        return left;
    }

    private void Plan(ICaravanWorld world, Traveller t, float2 target)
    {
        t.Forget();
        t.Planned = true;
        if (world == null || !Search(world, t.Position, target, out int turns, out float length)) return;

        t.WayCount = math.min(turns, Traveller.MaxWay);
        t.WayGoesOn = turns > t.WayCount;
        // The search leaves the turns from the end to the start.
        for (int i = 0; i < t.WayCount; i++)
        {
            t.Way[i] = _turns[turns - 1 - i];
            t.Rest[i] = _rests[turns - 1 - i];
        }
        t.Best = length;
    }

    private bool Search(ICaravanWorld world, float2 from, float2 to, out int turns, out float length)
    {
        turns = 0;
        length = 0f;
        _cell = math.max(_rules.CaravanPathCell, 0.5f);
        float detour = math.max(_rules.CaravanDetour, _cell);
        float2 min = math.min(from, to) - detour, size = math.abs(to - from) + detour * 2f;
        int height;
        while (true)
        {
            _width = (int)math.ceil(size.x / _cell) + 2;
            height = (int)math.ceil(size.y / _cell) + 2;
            if ((long)_width * height <= MaxCells) break;
            _cell *= 1.25f;
        }
        int2 start = (int2)math.ceil((from - min) / _cell);
        _origin = from - (float2)start * _cell;
        int2 end = (int2)math.round((to - _origin) / _cell);
        int first = start.y * _width + start.x, last = end.y * _width + end.x;

        _search++;
        _heapCount = 0;
        See(first, 1f);
        _cost[first] = 0f;
        _from[first] = -1;
        Push(first, 0f);
        while (_heapCount > 0)
        {
            int cell = Pop();
            if (_closed[cell]) continue;
            _closed[cell] = true;
            if (cell == last)
            {
                Trace(last, to, out turns, out length);
                return true;
            }

            int x = cell % _width, z = cell / _width;
            float2 at = Centre(cell);
            for (int d = 0; d < 9; d++)
            {
                int nx = x + d % 3 - 1, nz = z + d / 3 - 1;
                if (d == 4 || (uint)nx >= (uint)_width || (uint)nz >= (uint)height) continue;
                int next = nz * _width + nx;
                float2 there = next == last ? to : Centre(next);
                if (_seen[next] != _search) See(next, next == last ? 1f : world.Speed(at, there));
                if (_closed[next] || !(_speed[next] > 0f)) continue;

                float cost = _cost[cell] + math.distance(at, there) / math.min(_speed[next], 1f);
                // A wall thinner than a cell lies between the centres.
                if (cost >= _cost[next] || !(world.Speed(at, (at + there) * 0.5f) > 0f)) continue;
                _cost[next] = cost;
                _from[next] = cell;
                Push(next, cost + math.distance(there, to));
            }
        }
        return false;
    }

    private float2 Centre(int cell) => _origin + new float2(cell % _width, cell / _width) * _cell;

    private void See(int cell, float speed)
    {
        _seen[cell] = _search;
        _speed[cell] = speed;
        _cost[cell] = float.MaxValue;
        _closed[cell] = false;
    }

    // Keeps only the cells where the way turns, from the end to the start.
    private void Trace(int last, float2 to, out int turns, out float length)
    {
        turns = 0;
        length = 0f;
        float2 at = to;
        _turns[turns] = to;
        _rests[turns++] = 0f;
        int step = 0;
        for (int cell = last; _from[cell] >= 0; cell = _from[cell])
        {
            int before = _from[cell];
            float2 there = Centre(before);
            // The last step ends at the target itself, not at the centre of its cell.
            int now = cell == last ? 0 : cell - before;
            if (now != step && cell != last)
            {
                _turns[turns] = at;
                _rests[turns++] = length;
            }
            step = now;
            length += math.distance(at, there);
            at = there;
        }
    }

    private void Push(int cell, float key)
    {
        if (_heapCount == _heap.Length)
        {
            Array.Resize(ref _heap, _heapCount * 2);
            Array.Resize(ref _keys, _heapCount * 2);
        }
        int i = _heapCount++;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (_keys[parent] <= key) break;
            _heap[i] = _heap[parent];
            _keys[i] = _keys[parent];
            i = parent;
        }
        _heap[i] = cell;
        _keys[i] = key;
    }

    private int Pop()
    {
        int top = _heap[0], cell = _heap[--_heapCount];
        float key = _keys[_heapCount];
        int i = 0;
        while (true)
        {
            int child = i * 2 + 1;
            if (child >= _heapCount) break;
            if (child + 1 < _heapCount && _keys[child + 1] < _keys[child]) child++;
            if (_keys[child] >= key) break;
            _heap[i] = _heap[child];
            _keys[i] = _keys[child];
            i = child;
        }
        _heap[i] = cell;
        _keys[i] = key;
        return top;
    }
}
