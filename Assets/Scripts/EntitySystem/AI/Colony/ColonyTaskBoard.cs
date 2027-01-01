using Unity.Mathematics;

public enum TaskKind : byte
{
    None,
    BringFuel,
    BringFood,
    Count,
}

public struct ColonyTask
{
    public float2   Position;
    public TaskKind Kind;
    public float    Budget;
    public double   Expires;
    // Posted for an open bounty: shown only while the need it pays for exists.
    public bool     Funded;
}

public sealed class ColonyTaskBoard
{
    private readonly ColonyTask[] _tasks;
    private int _count;

    public int Count => _count;
    public ref readonly ColonyTask At(int i) => ref _tasks[i];

    public ColonyTaskBoard(int capacity) => _tasks = new ColonyTask[math.max(capacity, 1)];

    public static bool IsKind(byte kind) => kind > (byte)TaskKind.None && kind < (byte)TaskKind.Count;

    public static float Need(TaskKind kind, float warmthHere, float storageFraction, in SimulationRules.RulesFrame r)
    {
        switch (kind)
        {
            case TaskKind.BringFuel:
                return r.ObjectFuelHeatPerUnit > 0f ? math.saturate(1f - warmthHere / math.max(r.TaskWarmthLow, 1e-3f)) : 0f;
            case TaskKind.BringFood:
                return math.saturate(1f - storageFraction / math.max(r.TaskStorageLow, 1e-3f));
            default:
                return 0f;
        }
    }

    public static TaskKind NeedKind(float warmthHere, float storageFraction, in SimulationRules.RulesFrame r)
    {
        float fuel = Need(TaskKind.BringFuel, warmthHere, storageFraction, in r);
        float food = Need(TaskKind.BringFood, warmthHere, storageFraction, in r);
        if (fuel <= 0f && food <= 0f) return TaskKind.None;
        return fuel >= food ? TaskKind.BringFuel : TaskKind.BringFood;
    }

    public static void ReadNeed(ColonyState colony, WarmthField field, float2 position, in SimulationRules.RulesFrame r,
        out float warmthHere, out float storageFraction)
    {
        int cell = field != null ? field.Find(position) : -1;
        warmthHere = cell >= 0 ? field.Read(cell) : 0f;
        if (cell >= 0 && r.FuelBurnPerSecond > 0f)
        {
            float horizon = r.FuelDeliverySeconds;
            float duration = math.min(horizon, field.Fuel(cell) / r.FuelBurnPerSecond);
            float k = r.WarmthDecayPerSecond;
            float heat = k > 0f ? r.FuelBurnPerSecond * (1f - math.exp(-k * duration)) / k : duration * r.FuelBurnPerSecond;
            warmthHere = warmthHere * math.exp(-k * horizon) + heat * math.exp(-k * (horizon - duration));
        }
        storageFraction = colony.Nest.Storage / math.max(r.NestStorageNorm, 1e-3f);
    }

    public static TaskKind NeedKindAt(ColonyState colony, WarmthField field, float2 position, in SimulationRules.RulesFrame r)
    {
        if (colony == null || colony.IsWild) return TaskKind.None;
        ReadNeed(colony, field, position, in r, out float warmth, out float storage);
        return NeedKind(warmth, storage, in r);
    }

    public static bool TryPost(ColonyState colony, TaskKind kind, float2 position, WarmthField field, ref double nextPost, double now, in SimulationRules.RulesFrame r)
    {
        if (colony == null || colony.IsWild || colony.Tasks == null || !IsKind((byte)kind) || now < nextPost) return false;
        if (!colony.Nest.Contains(position)) return false;
        ReadNeed(colony, field, position, in r, out float warmth, out float storage);
        if (!(Need(kind, warmth, storage, in r) > 0f)) return false;
        nextPost = now + r.TaskPostCooldown;
        colony.Tasks.Post(kind, position, now, in r);
        return true;
    }

    public void Post(TaskKind kind, float2 position, double now, in SimulationRules.RulesFrame r)
    {
        Sweep(now);
        float merge2 = r.TaskMergeRadius * r.TaskMergeRadius;
        for (int i = 0; i < _count; i++)
        {
            ref var t = ref _tasks[i];
            if (t.Kind != kind || math.distancesq(t.Position, position) > merge2) continue;
            t.Budget  = math.min(t.Budget, r.TaskBudget);
            t.Expires = now + r.TaskExpirySeconds;
            t.Funded  = false;
            return;
        }

        Add(new ColonyTask { Position = position, Kind = kind, Budget = r.TaskBudget, Expires = now + r.TaskExpirySeconds });
    }

    // The task of an open bounty; a mark of the same kind that already stands there serves as it.
    public void PostFunded(TaskKind kind, float2 position, double now, in SimulationRules.RulesFrame r)
    {
        Sweep(now);
        float merge2 = r.TaskMergeRadius * r.TaskMergeRadius;
        for (int i = 0; i < _count; i++)
        {
            ref var t = ref _tasks[i];
            if (t.Kind != kind || math.distancesq(t.Position, position) > merge2) continue;
            if (t.Funded) t.Expires = now + r.TaskExpirySeconds;
            return;
        }

        Add(new ColonyTask { Position = position, Kind = kind, Budget = r.TaskBudget, Expires = now + r.TaskExpirySeconds, Funded = true });
    }

    public void DropFunded(TaskKind kind)
    {
        for (int i = _count - 1; i >= 0; i--)
            if (_tasks[i].Funded && _tasks[i].Kind == kind) RemoveAt(i);
    }

    // A full board drops the task that expires first.
    private void Add(in ColonyTask task)
    {
        if (_count < _tasks.Length)
        {
            _tasks[_count++] = task;
            return;
        }

        int oldest = 0;
        for (int i = 1; i < _count; i++)
            if (_tasks[i].Expires < _tasks[oldest].Expires) oldest = i;
        _tasks[oldest] = task;
    }

    public bool TryPickNearest(float2 self, double now, out int index)
    {
        index = -1;
        float best = float.MaxValue;
        for (int i = 0; i < _count; i++)
        {
            ref readonly var t = ref _tasks[i];
            if (t.Expires <= now || !(t.Budget > 0f)) continue;
            float d2 = math.distancesq(t.Position, self);
            if (d2 >= best) continue;
            best  = d2;
            index = i;
        }
        return index >= 0;
    }

    public float Complete(TaskKind kind, float2 position, double now, in SimulationRules.RulesFrame r)
    {
        float radius2 = r.TaskRadius * r.TaskRadius;
        int pick = -1;
        float best = float.MaxValue;
        for (int i = 0; i < _count; i++)
        {
            ref readonly var t = ref _tasks[i];
            if (t.Kind != kind || t.Expires <= now || !(t.Budget > 0f)) continue;
            float d2 = math.distancesq(t.Position, position);
            if (d2 > radius2 || d2 >= best) continue;
            best = d2;
            pick = i;
        }
        if (pick < 0) return 0f;

        _tasks[pick].Budget -= 1f;
        if (!(_tasks[pick].Budget > 0f)) RemoveAt(pick);
        return r.TaskReward;
    }

    public void Sweep(double now)
    {
        for (int i = _count - 1; i >= 0; i--)
            if (_tasks[i].Expires <= now || !(_tasks[i].Budget > 0f)) RemoveAt(i);
    }

    public void Clear() => _count = 0;

    private void RemoveAt(int i)
    {
        _tasks[i] = _tasks[--_count];
        _tasks[_count] = default;
    }
}
