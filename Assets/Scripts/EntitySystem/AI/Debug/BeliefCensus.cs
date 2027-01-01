using System;
using System.Collections.Generic;

public struct BeliefCount
{
    public int  Members;
    public int  Held;
    public int  Distinct;
    public int  Taught;
    public long DepthSum;
    public int  Judged;
    public int  Wrong;
}

// Who believes what at a sample of the simulation log. Nothing in the world reads it.
public sealed class BeliefCensus
{
    private readonly BeliefCount[] _colonies = new BeliefCount[ColonyRegistry.MaxColonies];
    private readonly HashSet<ulong> _seen = new();
    private readonly HashSet<(int Colony, ulong Structure)> _seenInColony = new();
    private BeliefCount _world;

    public ref readonly BeliefCount World => ref _world;
    public ref readonly BeliefCount Of(int colony) => ref _colonies[colony];

    public void Sample(List<EntityModel> entities, KnowledgeSystem knowledge)
    {
        Array.Clear(_colonies, 0, _colonies.Length);
        _world = default;
        _seen.Clear();
        _seenInColony.Clear();
        if (entities == null || knowledge == null) return;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e == null || e.IsDisposed || e.Colony == null || (uint)e.Colony.Index >= (uint)_colonies.Length) continue;
            Add(e.Colony.Index, e.ManagerIndex, knowledge);
        }
    }

    public void Add(int colony, int row, KnowledgeSystem knowledge)
    {
        ref var c = ref _colonies[colony];
        c.Members++;
        _world.Members++;
        if (knowledge.BestNodes(row) == 0) return;

        c.Held++;
        _world.Held++;
        ulong structure = knowledge.Structure(row);
        if (_seen.Add(structure)) _world.Distinct++;
        if (_seenInColony.Add((colony, structure))) c.Distinct++;

        int depth = knowledge.Depth(row);
        c.DepthSum += depth;
        _world.DepthSum += depth;
        if (depth > 0) { c.Taught++; _world.Taught++; }

        if (!knowledge.TryJudge(row, out bool wrong)) return;
        c.Judged++;
        _world.Judged++;
        if (wrong) { c.Wrong++; _world.Wrong++; }
    }
}
