using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;

// The persistent agent rows: the entity list and everything indexed by EntityModel.ManagerIndex move together here.
// Invariant: for every live agent, entities[model.ManagerIndex] == model. Only Append and Remove assign ManagerIndex
// or change the list, so a row is found in constant time and a stale index is reported, never searched for. A
// removal that finds a stale index touches nothing; it never removes another agent's row in its place.
//
// Order of a removal, which matters: colony membership leaves first (it reads the list before the swap), the motion
// ownership map moves before the list changes, the list swaps, the registered tables follow in registration order,
// then the grid snapshot is marked stale. Batch-local scratch (SurveySystem) holds no persistent rows and is not here.
public sealed class AgentRows
{
    private readonly List<EntityModel> _entities;
    private readonly MotionSystem _motion;
    private readonly EntitySpatialGrid _grid;
    private readonly AgentSoaRegistry _tables;
    private readonly int _capacity;

    // The production table set, in removal order. A null table is skipped: an optional one whose feature is off, or a
    // system a test population does not build. Tests build the registry through this method, so a table missing here
    // is missing there too.
    public static AgentSoaRegistry BuildRegistry(InstinctSystem instincts, BoidSystem boids, UtilityPriorSystem utility,
        CasteThresholdSystem thresholds, SkillGraphStore skills, SpeechBus speech, AgentExperimentLogs experimentLogs = null,
        NoveltyProgressSystem novelty = null, HelpLog helpLog = null, KnowledgeSystem knowledge = null)
    {
        var tables = new AgentSoaRegistry();
        tables.RegisterIfPresent("instincts", instincts);
        tables.RegisterIfPresent("boids", boids);
        tables.RegisterIfPresent("utility", utility);
        tables.RegisterIfPresent("thresholds", thresholds);
        tables.RegisterIfPresent("skills", skills);
        tables.RegisterIfPresent("speech", speech);
        tables.RegisterIfPresent("experimentLogs", experimentLogs);
        tables.RegisterIfPresent("novelty", novelty);
        tables.RegisterIfPresent("helpLog", helpLog);
        tables.RegisterIfPresent("knowledge", knowledge);
        return tables;
    }

    public int Count => _entities.Count;
    public int Capacity => _capacity;
    public AgentSoaRegistry Tables => _tables;

    // Removals that were refused because the model's ManagerIndex did not point at the model. Zero in a sound run.
    public int Violations { get; private set; }

    public AgentRows(List<EntityModel> entities, MotionSystem motion, EntitySpatialGrid grid, AgentSoaRegistry tables, int capacity)
    {
        _entities = entities;
        _motion   = motion;
        _grid     = grid;
        _tables   = tables;
        _capacity = capacity;
        tables.Seal();
    }

    // The row of the model, or -1 when the model holds no row. Constant time; no fallback search.
    public int RowOf(EntityModel model)
    {
        int idx = model.ManagerIndex;
        return (uint)idx < (uint)_entities.Count && ReferenceEquals(_entities[idx], model) ? idx : -1;
    }

    public AgentIdx AgentOf(EntityModel model) => new AgentIdx(RowOf(model));

    // Gives the model the next row. Colony membership and the per-table spawn reset follow in the caller.
    public int Append(EntityModel model, float3 position)
    {
        int row = _entities.Count;
        if (row >= _capacity)
            throw new System.InvalidOperationException("agent rows are full: " + row + " of " + _capacity);

        model.ManagerIndex = row;
        _motion.SetPosition(row, position);
        _entities.Add(model);
        return row;
    }

    // Takes the model's row away: the last agent moves into it. `colony` is the colony the model belongs to.
    public bool Remove(EntityModel model, ColonyState colony)
    {
        int idx = model.ManagerIndex;
        if (idx < 0) return false;
        if (RowOf(model) < 0)
        {
            Violations++;
            ReportStaleIndex(model, idx);
            return false;
        }

        model.ReleaseNavigation();
        colony?.RemoveMember(model, _entities);
        model.Motor?.BindSlot(-1);

        int last = _entities.Count - 1;
        _motion.RemoveSwapBack(idx, last);
        if (idx != last)
        {
            var moved = _entities[last];
            _entities[idx] = moved;
            moved.ManagerIndex = idx;
            moved.Colony?.RemapMember(moved.ColonySlot, idx);
        }

        _tables.RemoveSwapBack(idx, last);
        _grid.MarkStale();
        _entities.RemoveAt(last);
        model.ManagerIndex = -1;
        model.GridSlot = -1;
        return true;
    }

    // First row whose model does not point back at it (or is null), or -1 when the invariant holds. Linear; for
    // tests and development checks, not for the tick.
    public int FirstBrokenRow()
    {
        for (int i = 0; i < _entities.Count; i++)
        {
            var e = _entities[i];
            if (e == null || e.ManagerIndex != i) return i;
        }
        return -1;
    }

    [Conditional("UNITY_EDITOR"), Conditional("DEBUG")]
    private static void ReportStaleIndex(EntityModel model, int idx)
        => RavineLog.Error("[AgentRows] removal refused: ManagerIndex " + idx + " of agent " + model.EntityId + " does not point at it");
}
