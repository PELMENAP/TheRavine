using Unity.Mathematics;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;

// One building of a colony: the plan developed from the genes of the member that started it, where it stands and which cells stand.
// A cell stands from the moment it is placed or repaired; time of the last repair decides when it wears out.
public sealed class BuildSite
{
    public readonly BuildPlan Plan = new();
    private readonly double[] _repaired = new double[BlueprintInfo.CellCap];
    private double _oldest = double.PositiveInfinity;
    private bool _oldestDirty;
    private int _firstMissing;

    public long Anchor { get; private set; }
    public bool Active { get; private set; }
    public double Started { get; private set; }
    public bool EverStood { get; private set; }
    public int Standing { get; private set; }
    public int GroundStanding { get; private set; }

    public int Missing => Plan.CellCount - Standing;
    public float2 Position => new(Position2Int.GetX(Anchor), Position2Int.GetY(Anchor));

    // Standing level-0 cells over the tiles of the ring: openings and thin walls leave it below 1.
    public float Enclosure => Active && Plan.Ring > 0 ? math.saturate((float)GroundStanding / Plan.Ring) : 0f;

    public void Begin(long anchor, double now)
    {
        Anchor = anchor;
        Active = true;
        Started = now;
        EverStood = false;
        Standing = 0;
        GroundStanding = 0;
        ClearStanding();
    }

    public void Release()
    {
        Active = false;
        Standing = 0;
        GroundStanding = 0;
        EverStood = false;
        Plan.Clear();
    }

    public bool IsStanding(int index) => (uint)index < (uint)Plan.CellCount && _repaired[index] > double.NegativeInfinity;

    public double RepairedAt(int index) => _repaired[index];

    public long CellPos(int index) => WorldEdits.BlueprintCellPos(Anchor, Plan.CellAt(index).Offset);

    public bool TryNextMissing(out int index)
    {
        while (_firstMissing < Plan.CellCount && IsStanding(_firstMissing)) _firstMissing++;
        if (_firstMissing < Plan.CellCount)
        {
            index = _firstMissing;
            return true;
        }
        index = -1;
        return false;
    }

    // The standing cell that went longest without repair, if it has been that way for at least `age` seconds.
    public bool TryStalest(double now, double age, out int index)
    {
        index = -1;
        double best = double.PositiveInfinity;
        for (int i = 0; i < Plan.CellCount; i++)
        {
            double at = _repaired[i];
            if (at == double.NegativeInfinity || now - at < age || at >= best) continue;
            best = at;
            index = i;
        }
        return index >= 0;
    }

    // The earliest repair among the standing cells; positive infinity when none stands.
    public double OldestRepair
    {
        get
        {
            if (!_oldestDirty) return _oldest;
            double oldest = double.PositiveInfinity;
            for (int i = 0; i < Plan.CellCount; i++)
                if (_repaired[i] > double.NegativeInfinity && _repaired[i] < oldest) oldest = _repaired[i];
            _oldest = oldest;
            _oldestDirty = false;
            return oldest;
        }
    }

    // The next missing cell, or failing that the standing cell that has gone longest without repair.
    public bool TryTarget(double now, float staleAfter, out int index)
    {
        index = -1;
        return Active && (TryNextMissing(out index)
            || (now - OldestRepair >= staleAfter && TryStalest(now, staleAfter, out index)));
    }

    public bool NeedsWork(double now, double staleAfter) => Active && (Missing > 0 || now - OldestRepair >= staleAfter);

    public void MarkStanding(int index, double now)
    {
        if ((uint)index >= (uint)Plan.CellCount) return;
        if (_repaired[index] == double.NegativeInfinity)
        {
            Standing++;
            if (Plan.CellAt(index).Level == 0) GroundStanding++;
        }
        _repaired[index] = now;
        _oldestDirty = true;
        EverStood = true;
    }

    public void MarkGone(int index)
    {
        if (!IsStanding(index)) return;
        _firstMissing = math.min(_firstMissing, index);
        _repaired[index] = double.NegativeInfinity;
        _oldestDirty = true;
        Standing--;
        if (Plan.CellAt(index).Level == 0) GroundStanding--;
    }

    // The cell can never be placed (the ground is taken): it leaves the plan so the rest can be built.
    public void Drop(int index)
    {
        if ((uint)index >= (uint)Plan.CellCount) return;
        MarkGone(index);
        for (int i = index + 1; i < Plan.CellCount; i++) _repaired[i - 1] = _repaired[i];
        _firstMissing = math.min(_firstMissing, index);
        Plan.RemoveAt(index);
        _oldestDirty = true;
    }

    public bool TryFindCell(long pos, int level, out int index)
    {
        for (int i = 0; i < Plan.CellCount; i++)
        {
            ref readonly BlueprintCell cell = ref Plan.CellAt(i);
            if (cell.Level != level || CellPos(i) != pos) continue;
            index = i;
            return true;
        }
        index = -1;
        return false;
    }

    // Inside the footprint, in world units.
    public bool Covers(float2 p)
    {
        float2 c = Position;
        return math.abs(p.x - c.x) <= (Plan.HalfX + 0.5f) * MapGenerator.BuildScale
            && math.abs(p.y - c.y) <= (Plan.HalfY + 0.5f) * MapGenerator.BuildScale;
    }

    public void Capture(double now, out PopulationSnapshot.Site saved)
    {
        saved = new PopulationSnapshot.Site
        {
            Anchor = Anchor, Next = (ushort)(TryNextMissing(out int next) ? next : Plan.CellCount),
            HalfX = (byte)Plan.HalfX, HalfY = (byte)Plan.HalfY, Height = (byte)Plan.Height, Ring = (byte)Plan.Ring,
            Walls = (byte)Plan.Walls, Footprint = (ushort)Plan.FootprintTiles, StorageShare = Plan.StorageShare,
            Cells = new PopulationSnapshot.SiteCell[Plan.CellCount],
        };
        for (int i = 0; i < Plan.CellCount; i++)
        {
            ref readonly BlueprintCell cell = ref Plan.CellAt(i);
            saved.Cells[i] = new PopulationSnapshot.SiteCell
            {
                X = (sbyte)cell.Offset.x, Y = (sbyte)cell.Offset.y, Level = cell.Level, ObjectId = cell.ObjectId,
                RepairAge = _repaired[i] > double.NegativeInfinity ? (float)math.max(0d, now - _repaired[i]) : -1f,
            };
        }
    }

    public void Restore(in PopulationSnapshot.Site saved, in BuildingLimits limits, double now)
    {
        Plan.Clear();
        Plan.MaxCells = limits.MaxCells;
        Plan.MaxRadius = limits.MaxRadius;
        Plan.SupportSpan = limits.SupportSpan;
        Plan.HalfX = saved.HalfX;
        Plan.HalfY = saved.HalfY;
        Plan.Height = saved.Height;
        Plan.Ring = saved.Ring;
        Plan.Walls = saved.Walls;
        Plan.FootprintTiles = saved.Footprint;
        Plan.StorageShare = saved.StorageShare;
        Begin(saved.Anchor, now);
        for (int i = 0; i < saved.Cells.Length; i++)
        {
            var cell = saved.Cells[i];
            if (!Plan.TryAdd(cell.X, cell.Y, cell.Level, cell.ObjectId)) break;
            if (cell.RepairAge >= 0f) MarkStanding(i, now - cell.RepairAge);
        }
    }

    private void ClearStanding()
    {
        _firstMissing = 0;
        for (int i = 0; i < _repaired.Length; i++) _repaired[i] = double.NegativeInfinity;
        _oldestDirty = true;
    }
}
