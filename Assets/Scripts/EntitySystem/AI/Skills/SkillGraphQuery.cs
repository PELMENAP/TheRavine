using Unity.Mathematics;
using UnityEngine;

public static class SkillGraphQuery
{
    public static int Checksum(ISkillGraphSource source)
    {
        var store = source.Store;
        int index = source.StoreIndex;
        int n = source.Atlas.Count;
        unchecked
        {
            int hash = source.Topology.Revision * 397 ^ source.StateVersion;
            for (int v = 0; v < n; v++) hash = hash * 31 + (int)math.floor(store.Level(index, v) * 10f);
            return (hash * 31 + store.XpPool(index).GetHashCode()) * 31 + source.Topology.PhiPeak.GetHashCode();
        }
    }

    public static void Fill(ISkillGraphSource source, SkillGraphSnapshot snapshot)
    {
        var atlas = source.Atlas;
        var topology = source.Topology;
        var store = source.Store;
        int index = source.StoreIndex;
        int n = atlas.Count;
        ref readonly var f = ref SimulationRules.Frame;

        snapshot.Clear();
        var peaks = store.Peaks;
        var levels = store.Levels;
        var active = topology.ActiveRows;
        var potential = atlas.NativePotential;
        var positions = atlas.NativePositions;
        int baseIndex = index * n;
        int root = store.Root(index);

        snapshot.RootSkill = root;
        snapshot.XpPool = store.XpPool(index);
        snapshot.InvestStepXp = f.SkillXpInvestStep;
        ulong pruned = topology.PrunedMask;
        ulong rootComponent = topology.ComponentOf(root);
        ulong open = SkillGraphMath.OpenMask(in peaks, baseIndex, n, root) & rootComponent & ~pruned;
        ulong available = SkillGraphMath.AvailableMask(open, rootComponent, pruned, in active) & ~open;
        ulong silhouette = SkillGraphMath.SilhouetteMask(open, in active, in potential);
        ulong everOpen = SkillGraphMath.OpenMask(in peaks, baseIndex, n, root);

        ulong visible = 0ul;
        snapshot.FocusBoost = SkillGraphMath.FocusBoost(math.countbits(pruned), n, in f);
        for (int v = 0; v < n; v++)
        {
            ulong bit = 1ul << v;
            SkillVertexState state;
            if ((open & bit) != 0ul) state = SkillVertexState.Open;
            else if ((pruned & bit) != 0ul) state = ((silhouette | everOpen) & bit) != 0ul ? SkillVertexState.Pruned : SkillVertexState.Hidden;
            else if ((available & bit) != 0ul) state = SkillVertexState.Available;
            else if ((silhouette & bit) != 0ul) state = (topology.IslandMask & ~rootComponent & bit) != 0ul ? SkillVertexState.Island : SkillVertexState.Silhouette;
            else state = SkillVertexState.Hidden;
            if (state == SkillVertexState.Hidden) continue;

            visible |= bit;
            int slot = snapshot.AddVertex(v);
            float level = levels[baseIndex + v];
            float peak = peaks[baseIndex + v];
            float floor = math.floor(level);
            snapshot.Position[slot] = new Vector2(positions[v].x, positions[v].y);
            snapshot.Level[slot] = (int)floor;
            snapshot.Fraction[slot] = level - floor;
            snapshot.Peak[slot] = peak;
            snapshot.Floor[slot] = f.SkillSavingsFloor * peak;
            snapshot.Talent[slot] = store.Talent(index, v);
            snapshot.State[slot] = state;
            snapshot.Clique[slot] = (byte)topology.CliqueSize(v);
            snapshot.Decay[slot] = topology.CycleFactor(v);
            snapshot.CliqueBoost[slot] = SkillGraphMath.CliqueBoost(topology.CliqueSize(v), in f);
            float pull = SkillGraphMath.EnvironmentDelta(level, peak, v, active[v], in levels, baseIndex, in positions, atlas.MeanEdgeLength);
            snapshot.LogicBoost[slot] = SkillGraphMath.LogicBoost(pull, level, in f);
            ref readonly var info = ref atlas.SkillAt(v);
            bool usable = state == SkillVertexState.Open || state == SkillVertexState.Available;
            snapshot.Investable[slot] = usable && store.CanInvest(index, v, topology, in f);
            snapshot.InvestLevels[slot] = 0f;
            snapshot.InvestDelta[slot] = 0f;
            if (usable && info.Channel != SkillChannel.None)
            {
                var curve = new float3(info.Curve.P, info.Curve.L0, info.Curve.C);
                float after = store.Preview(index, v, f.SkillXpInvestStep, SimulationClock.Time, topology, atlas, in f, out float before);
                snapshot.InvestLevels[slot] = after - before;
                snapshot.InvestDelta[slot] = SkillGraphMath.Effect(after, curve, info.IsDivider) - SkillGraphMath.Effect(before, curve, info.IsDivider);
                snapshot.Effect[slot] = SkillGraphMath.Effect(level, curve, info.IsDivider);
                snapshot.NextEffect[slot] = SkillGraphMath.Effect(floor + 1f, curve, info.IsDivider);
            }
            else
            {
                snapshot.Effect[slot] = 1f;
                snapshot.NextEffect[slot] = 1f;
            }
        }

        for (ulong rest = visible; rest != 0ul; rest &= rest - 1ul)
        {
            int u = math.tzcnt(rest);
            for (ulong near = potential[u] & visible & ~((2ul << u) - 1ul); near != 0ul; near &= near - 1ul)
            {
                int w = math.tzcnt(near);
                bool closed = ((open >> u) & 1ul) == 0ul && ((open >> w) & 1ul) == 0ul;
                ulong pair = (1ul << u) | (1ul << w);
                SkillEdgeKind kind;
                if ((pruned & pair) != 0)
                    kind = topology.IsPrunedBridge(u, w) ? SkillEdgeKind.PrunedBridge : SkillEdgeKind.Frame;
                else if ((pair & topology.IslandMask & ~rootComponent) != 0) kind = SkillEdgeKind.IslandLink;
                else if (closed) kind = SkillEdgeKind.Frame;
                else if (!topology.IsActive(u, w)) kind = SkillEdgeKind.Potential;
                else if ((available & pair) != 0) kind = SkillEdgeKind.ActiveFrontier;
                else kind = topology.IsBridge(u, w) ? SkillEdgeKind.Bridge : SkillEdgeKind.Active;
                snapshot.AddEdge(u, w, kind);
            }
        }

        snapshot.Revision = topology.Revision;
        snapshot.StateVersion = source.StateVersion;
        snapshot.AutoMode = source.AutoMode;
        snapshot.PhiPeak = topology.PhiPeak;
        snapshot.Earned = topology.Earned(in f);
        snapshot.Spent = topology.SpentEdgePoints;
        snapshot.Available = math.max(snapshot.Earned - snapshot.Spent, 0);
        snapshot.NextPointPhi = f.SkillEdgeCostScale * math.pow(snapshot.Earned + 1, f.SkillEdgeCostExp);
        snapshot.PrunedCount = math.countbits(pruned);
        snapshot.LevelChecksum = Checksum(source);
    }
}
