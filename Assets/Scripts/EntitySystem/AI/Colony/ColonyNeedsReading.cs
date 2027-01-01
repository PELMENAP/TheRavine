using Unity.Mathematics;

using TheRavine.Extensions;

// What a member of a civil colony perceives of its colony's needs: the nearest live task and the nearest building site that needs work.
// One fill function serves the agent's decision (EntityModel.ComputeTask, the BuildNeed slot) and the player body's view, so both read the same board.
public struct ColonyNeedsReading
{
    public const byte TaskFlag = 1;
    public const byte SiteFlag = 2;
    public const byte MaterialFlag = 4;
    public const byte StartFlag = 8;
    public const byte TargetFlag = 16;
    public const byte WireMask = TaskFlag | SiteFlag | MaterialFlag | TargetFlag;

    public byte Flags;
    public TaskKind TaskKind;
    public float2 Origin;
    public float2 TaskPosition;
    public float TaskDistance;
    public float TaskBudget;
    public float TaskSecondsLeft;
    public float2 SitePosition;
    public float2 SiteTarget;
    public float SiteDistance;
    public int SiteMissing;
    public float SiteEnclosure;

    public readonly bool HasTask => (Flags & TaskFlag) != 0;
    public readonly bool HasSite => (Flags & SiteFlag) != 0;
    public readonly bool MaterialHeld => (Flags & MaterialFlag) != 0;
    public readonly bool CanStartSite => (Flags & StartFlag) != 0;
    public readonly bool HasTarget => (Flags & TargetFlag) != 0;
    public readonly bool IsEmpty => (Flags & (TaskFlag | SiteFlag)) == 0;

    // A site needs a cell or a repair, or a free slot lets one be started: the BuildNeed slot of the brain.
    public readonly bool WantsBuild => (Flags & (SiteFlag | StartFlag)) != 0;

    // `withTarget` also finds the next cell of the site; the agent's decision does not need it and skips that scan.
    public static void Fill(ColonyState colony, float2 position, bool materialHeld, double now, in SimulationRules.RulesFrame r, bool withTarget,
        out ColonyNeedsReading reading)
    {
        reading = default;
        if (colony == null || colony.IsWild) return;
        reading.Origin = position;

        var tasks = colony.Tasks;
        if (tasks != null && tasks.TryPickNearest(position, now, out int index))
        {
            ref readonly var task = ref tasks.At(index);
            reading.Flags |= TaskFlag;
            reading.TaskKind = task.Kind;
            reading.TaskPosition = task.Position;
            reading.TaskDistance = math.length(task.Position - position);
            reading.TaskBudget = math.saturate(task.Budget / math.max(r.TaskBudget, 1e-3f));
            reading.TaskSecondsLeft = (float)math.max(task.Expires - now, 0d);
        }

        var board = colony.Sites;
        if (!r.BuildingsEnabled || board == null) return;
        if (materialHeld) reading.Flags |= MaterialFlag;

        float stale = BuildingWorks.StaleAfter(in r);
        if (!board.TryNearestNeeding(position, now, stale, out BuildSite site))
        {
            if (board.Active < r.BuildSitesPerColony) reading.Flags |= StartFlag;
            return;
        }

        reading.Flags |= SiteFlag;
        reading.SitePosition = site.Position;
        reading.SiteDistance = math.length(site.Position - position);
        reading.SiteMissing = site.Missing;
        reading.SiteEnclosure = site.Enclosure;
        if (!withTarget || !site.TryTarget(now, stale, out int cell)) return;

        long pos = site.CellPos(cell);
        reading.Flags |= TargetFlag;
        reading.SiteTarget = new float2(Position2Int.GetX(pos), Position2Int.GetY(pos));
    }
}
