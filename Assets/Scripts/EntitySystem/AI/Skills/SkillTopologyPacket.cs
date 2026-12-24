using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Netcode;

public struct SkillTopologyPacket : INetworkSerializable
{
    public int Version;
    public int Revision;
    public byte Auto;
    public byte Count;
    public byte BridgeCount;
    public byte Spent;
    public float PhiPeak;
    public ulong IslandMask;
    public ulong PrunedMask;
    public float4 Forest;
    public float2 Origin;
    public float4 Plast;
    public ushort[] Bridges;
    public ulong[] Rows;

    public static SkillTopologyPacket Allocate(int count) => new()
    {
        Count = (byte)count,
        Rows = new ulong[count],
        Bridges = new ushort[SkillGraphTopology.MaxPrunedBridges],
    };

    public void Capture(SkillGraphTopology topology, int version, bool auto)
    {
        Version = version;
        Revision = topology.Revision;
        Auto = auto ? (byte)1 : (byte)0;
        Count = (byte)topology.Count;
        Spent = (byte)topology.SpentEdgePoints;
        PhiPeak = topology.PhiPeak;
        IslandMask = topology.IslandMask;
        PrunedMask = topology.PrunedMask;
        Forest = topology.ForestGenes;
        BridgeCount = (byte)topology.PrunedBridgeCount;
        for (int i = 0; i < Bridges.Length; i++) Bridges[i] = i < BridgeCount ? topology.PrunedBridgeAt(i) : (ushort)0;
        for (int v = 0; v < Rows.Length; v++) Rows[v] = topology.ActiveRow(v);
    }

    // Links the atlas no longer has are dropped: a part that hung on one is joined by the shortest link there is, any other is paid back.
    public void FitTo(SkillAtlas atlas)
    {
        var lost = new List<(int u, int v)>();
        for (int i = BridgeCount - 1; i >= 0; i--)
        {
            int near = Bridges[i] >> 8, far = Bridges[i] & 255;
            if (near >= Count || far >= Count || near == far || atlas.HasPotentialEdge(near, far)) continue;
            if (((PrunedMask >> near) & 1ul) == 0ul) PrunedMask &= ~PartOf(far);
            Bridges[i] = Bridges[--BridgeCount];
            lost.Add((near, far));
        }
        int active = lost.Count;
        for (int u = 0; u < Count; u++)
        for (ulong rest = Rows[u] & ~atlas.PotentialRow(u) & ~((2ul << u) - 1ul); rest != 0ul; rest &= rest - 1ul)
        {
            int v = math.tzcnt(rest);
            if (v >= Count || ((Rows[v] >> u) & 1ul) == 0ul) continue;
            Rows[u] &= ~(1ul << v);
            Rows[v] &= ~(1ul << u);
            lost.Add((u, v));
        }

        int joined = JoinAll(atlas, lost, active);
        for (int i = 0; i < lost.Count && BridgeCount > 0; i++)
        {
            if (PartOf(lost[i].u) == PartOf(lost[i].v)) continue;
            // Only a frozen branch lies between the two parts: it comes back and carries the link.
            Thaw();
            joined += JoinAll(atlas, lost, active);
        }
        Spent = (byte)math.max(Spent - (lost.Count - active - joined), 0);
    }

    // Returns how many of the links from index `active` on were replaced. Two parts may touch only through a third one that is joined later in the pass.
    private int JoinAll(SkillAtlas atlas, List<(int u, int v)> lost, int active)
    {
        int joined = 0;
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int i = 0; i < lost.Count; i++)
            {
                if (!TryJoin(atlas, lost[i].u, lost[i].v)) continue;
                if (i >= active) joined++;
                changed = true;
            }
        }
        return joined;
    }

    private void Thaw()
    {
        for (int i = 0; i < BridgeCount; i++)
        {
            int near = Bridges[i] >> 8, far = Bridges[i] & 255;
            if (near >= Count || far >= Count) continue;
            Rows[near] |= 1ul << far;
            Rows[far] |= 1ul << near;
        }
        PrunedMask = 0ul;
        BridgeCount = 0;
    }

    private bool TryJoin(SkillAtlas atlas, int u, int v)
    {
        ulong partU = PartOf(u), partV = PartOf(v);
        if (partU == partV) return false;
        int from = -1, to = -1;
        float shortest = float.PositiveInfinity;
        for (ulong rest = partU; rest != 0ul; rest &= rest - 1ul)
        {
            int a = math.tzcnt(rest);
            for (ulong near = atlas.PotentialRow(a) & partV; near != 0ul; near &= near - 1ul)
            {
                int b = math.tzcnt(near);
                float length = math.distance(atlas.PositionOf(a), atlas.PositionOf(b));
                if (length >= shortest) continue;
                shortest = length;
                from = a;
                to = b;
            }
        }
        if (from < 0) return false;
        Rows[from] |= 1ul << to;
        Rows[to] |= 1ul << from;
        return true;
    }

    private ulong PartOf(int start)
    {
        ulong all = Count == 64 ? ulong.MaxValue : (1ul << Count) - 1ul;
        ulong seen = 1ul << start, frontier = seen;
        while (frontier != 0ul)
        {
            int v = math.tzcnt(frontier);
            frontier &= frontier - 1ul;
            ulong fresh = Rows[v] & all & ~seen;
            seen |= fresh;
            frontier |= fresh;
        }
        return seen;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Version);
        serializer.SerializeValue(ref Revision);
        serializer.SerializeValue(ref Auto);
        serializer.SerializeValue(ref Count);
        serializer.SerializeValue(ref BridgeCount);
        serializer.SerializeValue(ref Spent);
        serializer.SerializeValue(ref PhiPeak);
        serializer.SerializeValue(ref IslandMask);
        serializer.SerializeValue(ref PrunedMask);
        serializer.SerializeValue(ref Forest.x);
        serializer.SerializeValue(ref Forest.y);
        serializer.SerializeValue(ref Forest.z);
        serializer.SerializeValue(ref Forest.w);
        serializer.SerializeValue(ref Origin.x);
        serializer.SerializeValue(ref Origin.y);
        serializer.SerializeValue(ref Plast.x);
        serializer.SerializeValue(ref Plast.y);
        serializer.SerializeValue(ref Plast.z);
        serializer.SerializeValue(ref Plast.w);
        if (serializer.IsReader)
        {
            Rows = new ulong[Count];
            Bridges = new ushort[SkillGraphTopology.MaxPrunedBridges];
        }
        for (int i = 0; i < Bridges.Length; i++) serializer.SerializeValue(ref Bridges[i]);
        for (int v = 0; v < Rows.Length; v++) serializer.SerializeValue(ref Rows[v]);
    }
}
