using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Profiling;

public sealed class SkillGraphSolver
{
    private static readonly ProfilerMarker StepMarker = new("SkillGraphSolver.Step");

    private readonly float[] _meanLevel = new float[SkillAtlas.MaxCount];
    private readonly float[] _meanPeak = new float[SkillAtlas.MaxCount];
    private readonly float[] _meanTalent = new float[SkillAtlas.MaxCount];
    private readonly float[] _need = new float[(int)SkillNeed.Count];
    private readonly int[] _single = new int[1];
    private ulong _openMask;
    private ulong _rootMask;

    public int Step(ColonyState colony, IReadOnlyList<EntityModel> agents, SkillGraphStore store, SkillAtlas atlas, SimulationRules rules)
    {
        using var scope = StepMarker.Auto();
        var topology = colony.SkillTopology;
        if (topology == null || !topology.IsCreated || store.SkillCount != atlas.Count || topology.Count != atlas.Count) return 0;
        ref readonly var f = ref SimulationRules.Frame;
        FillNeeds(colony, in f);
        Span<float> personal = stackalloc float[(int)SkillNeed.Count];
        Span<float> total = stackalloc float[(int)SkillNeed.Count];
        total.Clear();
        var members = colony.Members;
        if (members.IsEmpty) return 0;
        // Validate the roster before charging any member, including during swap-back.
        foreach (int index in members)
            if ((uint)index >= (uint)agents.Count || (uint)index >= (uint)store.Capacity ||
                !EntityManager.IsTickable(agents[index]) || agents[index].ManagerIndex != index) return 0;

        foreach (int index in members)
        {
            var agent = agents[index];
            agent.ReadSkillNeeds(personal);
            for (int n = 0; n < total.Length; n++) total[n] += personal[n];
            if (store.XpPool(index) >= f.SkillXpInvestStep)
                Invest(index, personal, store, topology, atlas, rules, in f);
        }

        // All members see the same colony baseline. Only shared links use the mean personal demand.
        for (int n = 0; n < total.Length; n++) _need[n] = math.lerp(_need[n], total[n] / members.Length, f.SkillPersonalShare);
        return Run(topology, colony.Index, members, colony.Pressure, store, atlas, rules, true);
    }

    private void Invest(int index, ReadOnlySpan<float> personal, SkillGraphStore store, SkillGraphTopology topology,
        SkillAtlas atlas, SimulationRules rules, in SimulationRules.RulesFrame f)
    {
        float best = -1f;
        int target = -1;
        for (int v = 0; v < atlas.Count; v++)
        {
            if (!store.CanInvest(index, v, topology, in f)) continue;
            int domain = (int)atlas.SkillAt(v).Need;
            float need = math.lerp(_need[domain], personal[domain], f.SkillPersonalShare);
            float score = Priority(need, store.Talent(index, v), store.Level(index, v), rules.SkillSolverNormLevel);
            if (score > best) { best = score; target = v; }
        }
        if (target >= 0) store.Invest(index, target, SimulationClock.Time, topology, atlas, in f);
    }

    private static float Priority(float need, float talent, float level, float norm)
        => (1f + need) * (1f + talent) / (1f + level / norm);

    public int StepSingle(SkillGraphTopology topology, int publishIndex, int storeIndex, SkillGraphStore store, SkillAtlas atlas, SimulationRules rules)
    {
        if (topology == null || !topology.IsCreated) return 0;
        using var scope = StepMarker.Auto();
        _single[0] = storeIndex;
        return Run(topology, publishIndex, new ReadOnlySpan<int>(_single), 0f, store, atlas, rules, false);
    }

    private int Run(SkillGraphTopology topology, int publishIndex, ReadOnlySpan<int> members, float pressure,
        SkillGraphStore store, SkillAtlas atlas, SimulationRules rules, bool colonyLinks)
    {
        if (topology.Count != atlas.Count || store.SkillCount != atlas.Count || members.Length == 0) return 0;

        ref readonly var f = ref SimulationRules.Frame;
        Accumulate(store, topology, members);
        topology.UpdatePhi(PhiOfMeans(atlas.Count, in f));

        float4 preferences = colonyLinks ? default : math.max(store.PlasticityOf(members[0]), 0f);
        int changes = 0;
        while (topology.Available(in f) > 0)
        {
            int u, v;
            bool found = colonyLinks
                ? TryPickColonyLink(topology, atlas, rules, out u, out v)
                : TryPickBuild(topology, atlas, rules, preferences, in f, out u, out v);
            if (!found) break;
            MaterializeMembers(store, topology, members, in f);
            if (!topology.TryBuild(u, v)) break;
            Commit(publishIndex, store, topology, members);
            changes++;
            Accumulate(store, topology, members);
        }

        if (pressure >= rules.PressureMigrateMin && TryPickPrune(topology, atlas.Count, rules, out int pu, out int pv))
        {
            MaterializeMembers(store, topology, members, in f);
            if (topology.TryPrune(pu, pv, -1))
            {
                Commit(publishIndex, store, topology, members);
                changes++;
            }
        }
        return changes;
    }

    private void Accumulate(SkillGraphStore store, SkillGraphTopology topology, ReadOnlySpan<int> members)
    {
        int n = topology.Count;
        Array.Clear(_meanLevel, 0, n);
        Array.Clear(_meanPeak, 0, n);
        Array.Clear(_meanTalent, 0, n);
        var levels = store.Levels;
        var peaks = store.Peaks;
        var talents = store.Talents;
        var roots = store.Roots;
        _rootMask = 0ul;
        for (int i = 0; i < members.Length; i++)
        {
            int index = members[i];
            int baseIndex = index * n;
            for (int v = 0; v < n; v++)
            {
                _meanLevel[v] += levels[baseIndex + v];
                _meanPeak[v] += peaks[baseIndex + v];
                _meanTalent[v] += talents[baseIndex + v];
            }
            _rootMask |= 1ul << roots[index];
        }

        float inv = 1f / members.Length;
        _openMask = _rootMask;
        for (int v = 0; v < n; v++)
        {
            _meanLevel[v] *= inv;
            _meanPeak[v] *= inv;
            _meanTalent[v] *= inv;
            if (_meanPeak[v] >= 1f) _openMask |= 1ul << v;
        }
    }

    private float PhiOfMeans(int n, in SimulationRules.RulesFrame f)
    {
        float phi = 0f;
        for (int v = 0; v < n; v++) phi += SkillGraphMath.PhiTerm(_meanPeak[v], in f);
        return phi;
    }

    private void FillNeeds(ColonyState colony, in SimulationRules.RulesFrame f)
    {
        var stats = colony.Stats;
        float hunger = math.saturate(math.max(stats.HungryShare, math.max(colony.HungerEma, colony.UnmetFood)));
        float shortage = colony.EmaPrimed ? math.saturate(1f - colony.StorageEma) : math.saturate(colony.Scarcity);
        float young = math.saturate(colony.JuvenileCount / (float)math.max(1, colony.MemberCount));
        float pressure = math.saturate(colony.Pressure);
        _need[(int)SkillNeed.None] = 0f;
        _need[(int)SkillNeed.Hunger] = hunger;
        _need[(int)SkillNeed.Danger] = pressure;
        _need[(int)SkillNeed.Aggression] = pressure;
        _need[(int)SkillNeed.Mobility] = math.max(shortage, hunger);
        _need[(int)SkillNeed.Storage] = shortage;
        _need[(int)SkillNeed.Care] = young;
        _need[(int)SkillNeed.Breeding] = math.saturate(1f - colony.MemberCount / math.max(f.ColonyPopulationNorm, 1f)) * (1f - hunger);
        _need[(int)SkillNeed.Craft] = math.saturate((stats.CraftsScrap + stats.CraftsFlawed) / (float)math.max(1, stats.CraftAttempts));
        _need[(int)SkillNeed.Industry] = colony.Sites != null && colony.Sites.Active > 0 ? 1f : shortage;
        _need[(int)SkillNeed.Thermal] = math.saturate(colony.Cold + colony.UnmetFuel);
        _need[(int)SkillNeed.Mind] = math.max(hunger, pressure);
        _need[(int)SkillNeed.Social] = math.max(young, pressure);
    }

    private bool TryPickColonyLink(SkillGraphTopology topology, SkillAtlas atlas, SimulationRules rules, out int from, out int to)
    {
        from = to = -1;
        float best = -1f;
        bool expands = false;
        ulong open = _openMask & ~topology.PrunedMask;
        for (int v = 0; v < atlas.Count; v++)
        {
            ulong active = topology.ActiveRow(v);
            ulong candidates = open & atlas.PotentialRow(v) & ~active;
            if (candidates == 0 || (topology.PrunedMask & (1ul << v)) != 0) continue;
            // Prefer a new learning opportunity over a second route to an accessible skill.
            bool unlocks = (open & ((1ul << v) | active)) == 0;
            if (expands && !unlocks) continue;
            float need = _need[(int)atlas.SkillAt(v).Need];
            float score = Priority(need, _meanTalent[v], _meanLevel[v], rules.SkillSolverNormLevel);
            if (expands == unlocks && score <= best) continue;
            int u = math.tzcnt(candidates);
            if (!topology.CanBuild(u, v)) continue;
            expands = unlocks;
            best = score;
            from = u;
            to = v;
        }
        return from >= 0;
    }

    private bool TryPickBuild(SkillGraphTopology topology, SkillAtlas atlas, SimulationRules rules, float4 preferences, in SimulationRules.RulesFrame f,
        out int bestU, out int bestV)
    {
        bestU = -1;
        bestV = -1;
        float best = 0f;
        float norm = math.log(1f + rules.SkillSolverNormLevel);
        norm *= norm;
        for (ulong openRest = _openMask; openRest != 0ul; openRest &= openRest - 1ul)
        {
            int u = math.tzcnt(openRest);
            float lu = math.log(1f + _meanLevel[u]);
            float oldFactor = topology.CycleFactor(u);
            float oldBoost = SkillGraphMath.CliqueBoost(topology.CliqueSize(u), in f);
            for (ulong near = atlas.PotentialRow(u) & ~topology.ActiveRow(u); near != 0ul; near &= near - 1ul)
            {
                int v = math.tzcnt(near);
                if (!topology.CanBuild(u, v)) continue;
                topology.PreviewBuild(u, v, out float newFactor, out int newClique);

                float h = lu * math.log(1f + _meanLevel[v]) / norm;
                float s = (SkillGraphMath.CliqueBoost(newClique, in f) - oldBoost) + (oldFactor - newFactor);
                bool island = ((topology.IslandMask >> v) & 1ul) != 0ul;
                float e = _meanLevel[v] < 1f ? _meanTalent[v] * (1f + rules.SkillSolverIslandBonus * (island ? 1f : 0f)) : 0f;
                float utility = preferences.x * h + preferences.y * s + preferences.z * e;
                if (utility <= best) continue;
                best = utility;
                bestU = u;
                bestV = v;
            }
        }
        return bestU >= 0;
    }

    private bool TryPickPrune(SkillGraphTopology topology, int n, SimulationRules rules, out int bestU, out int bestV)
    {
        bestU = -1;
        bestV = -1;
        float best = rules.SkillPruneUnusedLevel;
        for (int u = 0; u < n; u++)
        for (ulong rest = topology.ActiveRow(u) & ~((2ul << u) - 1ul); rest != 0ul; rest &= rest - 1ul)
        {
            int v = math.tzcnt(rest);
            if (!topology.IsBridge(u, v) || !topology.CanPrune(u, v, -1, out ulong far)) continue;
            if (math.countbits(far) < rules.SkillPruneMinSize || (far & _rootMask) != 0ul) continue;
            float sum = 0f;
            for (ulong side = far; side != 0ul; side &= side - 1ul) sum += _meanLevel[math.tzcnt(side)];
            if (sum >= best) continue;
            best = sum;
            bestU = u;
            bestV = v;
        }
        return bestU >= 0;
    }

    private static void MaterializeMembers(SkillGraphStore store, SkillGraphTopology topology,
        ReadOnlySpan<int> members, in SimulationRules.RulesFrame f)
    {
        float now = SimulationClock.Time;
        for (int i = 0; i < members.Length; i++) store.Materialize(members[i], now, topology, in f);
    }

    private static void Commit(int publishIndex, SkillGraphStore store, SkillGraphTopology topology, ReadOnlySpan<int> members)
    {
        store.PublishColony(publishIndex, topology);
        for (int i = 0; i < members.Length; i++) store.MarkDirty(members[i]);
    }
}
