using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.EntityControl;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

public sealed class AgentSnapshotStream
{
    private const int InitialClients = 8;

    private readonly byte[] _buffer = new byte[AgentSnapshotCodec.MaxMessageSize];
    private readonly int[]  _candidates;
    private readonly int[]  _nextInCell;
    private readonly int[]  _cellHeads;
    private readonly int[]  _cellKeysX;
    private readonly int[]  _cellKeysZ;
    private readonly int[]  _cellEpoch;
    private readonly int    _cellMask;
    private int _epoch;

    private ulong[] _clients = new ulong[InitialClients];
    private int[]   _cursors = new int[InitialClients];
    private int     _clientCount;

    private double _nextTime;
    private uint   _tick;

    public int  MessagesSent { get; private set; }
    public int  EntriesSent  { get; private set; }
    public int  ClientsWithoutPlayer { get; private set; }

    public AgentSnapshotStream(int capacity)
    {
        int cap = math.max(capacity, 1);
        int tableSize = math.ceilpow2(cap * 2);
        _candidates = new int[cap];
        _nextInCell = new int[cap];
        _cellHeads  = new int[tableSize];
        _cellKeysX  = new int[tableSize];
        _cellKeysZ  = new int[tableSize];
        _cellEpoch  = new int[tableSize];
        _cellMask   = tableSize - 1;
    }

    public void Tick(double now, MotionSystem motion, List<EntityModel> entities, float interval, float radius, int budget)
    {
        NetworkManager network = NetworkManager.Singleton;
        if (network == null || !network.IsListening || !network.IsServer) return;
        if (now < _nextTime) return;
        _nextTime = now + math.max(interval, 0.02f);

        int count = math.min(entities.Count, _candidates.Length);
        NativeArray<float3> positions = motion.Positions;
        if (count == 0 || !positions.IsCreated) return;

        radius = math.clamp(radius, 1f, AgentSnapshotCodec.MaxOffset * 0.95f);
        float invRadius = 1f / radius;
        budget = math.clamp(budget, 1, 4096);
        _tick++;

        for (int i = _clientCount - 1; i >= 0; i--)
            if (!network.ConnectedClients.ContainsKey(_clients[i])) Forget(_clients[i]);

        IReadOnlyList<ulong> ids = network.ConnectedClientsIds;
        ClientsWithoutPlayer = 0;
        bool indexed = false;
        for (int c = 0; c < ids.Count; c++)
        {
            ulong clientId = ids[c];
            if (clientId == NetworkManager.ServerClientId) continue;

            if (!TryGetCenter(network, clientId, out float3 center))
            {
                ClientsWithoutPlayer++;
                continue;
            }

            if (!indexed)
            {
                IndexPositions(positions, count, invRadius);
                indexed = true;
            }
            SendTo(network, clientId, center, positions, motion, entities, radius, invRadius, budget, interval);
        }
    }

    public void Forget(ulong clientId)
    {
        int slot = SlotOf(clientId, false);
        if (slot < 0) return;

        _clientCount--;
        _clients[slot] = _clients[_clientCount];
        _cursors[slot] = _cursors[_clientCount];
    }

    private int BucketOf(int cx, int cz) => ((cx * 73856093) ^ (cz * 19349663)) & _cellMask;

    private void IndexPositions(NativeArray<float3> positions, int count, float invRadius)
    {
        if (++_epoch == 0)
        {
            System.Array.Clear(_cellEpoch, 0, _cellEpoch.Length);
            _epoch = 1;
        }
        int epoch = _epoch;
        int mask = _cellMask;
        for (int i = count - 1; i >= 0; i--)
        {
            float3 p = positions[i];
            int cx = (int)math.floor(p.x * invRadius);
            int cz = (int)math.floor(p.z * invRadius);
            int slot = BucketOf(cx, cz);
            while (_cellEpoch[slot] == epoch && (_cellKeysX[slot] != cx || _cellKeysZ[slot] != cz))
                slot = (slot + 1) & mask;

            if (_cellEpoch[slot] != epoch)
            {
                _cellEpoch[slot] = epoch;
                _cellKeysX[slot] = cx;
                _cellKeysZ[slot] = cz;
                _nextInCell[i] = -1;
            }
            else
            {
                _nextInCell[i] = _cellHeads[slot];
            }
            _cellHeads[slot] = i;
        }
    }

    private int FindCellHead(int cx, int cz)
    {
        int epoch = _epoch;
        int mask = _cellMask;
        int slot = BucketOf(cx, cz);
        while (_cellEpoch[slot] == epoch)
        {
            if (_cellKeysX[slot] == cx && _cellKeysZ[slot] == cz) return _cellHeads[slot];
            slot = (slot + 1) & mask;
        }
        return -1;
    }

    private void SendTo(NetworkManager network, ulong clientId, float3 center, NativeArray<float3> positions,
        MotionSystem motion, List<EntityModel> entities, float radius, float invRadius, int budget, float interval)
    {
        float r2 = radius * radius;
        int found = 0;
        int ox = (int)math.floor(center.x * invRadius);
        int oz = (int)math.floor(center.z * invRadius);
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int i = FindCellHead(ox + dx, oz + dz); i >= 0; i = _nextInCell[i])
                if (math.distancesq(positions[i].xz, center.xz) <= r2) _candidates[found++] = i;
        }
        if (found == 0) return;

        int slot   = SlotOf(clientId, true);
        int start  = _cursors[slot] % found;
        int toSend = math.min(found, budget);
        _cursors[slot] = (start + toSend) % found;

        int cycles = (found + budget - 1) / budget;
        int ttlMs  = (int)System.Math.Min(int.MaxValue, System.Math.Ceiling(math.max(interval, 0.02f) * 1000d * (cycles + 2d)));

        int filled = 0;
        int firstEnd = math.min(found, start + toSend);
        for (int k = start; k < firstEnd; k++)
            WriteCandidate(_candidates[k], network, clientId, center, positions, motion, entities, ttlMs, ref filled);

        int wrapCount = toSend - (firstEnd - start);
        for (int k = 0; k < wrapCount; k++)
            WriteCandidate(_candidates[k], network, clientId, center, positions, motion, entities, ttlMs, ref filled);

        if (filled > 0) Flush(network, clientId, filled, ttlMs, center);
    }

    private void WriteCandidate(int idx, NetworkManager network, ulong clientId, float3 center, NativeArray<float3> positions,
        MotionSystem motion, List<EntityModel> entities, int ttlMs, ref int filled)
    {
        EntityModel e = entities[idx];
        if (e == null || e.IsDisposed || e.IsDeathPending) return;

        float2 v = motion.VelocityBySlot(idx);
        AgentSnapshotCodec.WriteEntry(_buffer, filled, e.EntityId, center, positions[idx],
            AgentSnapshotCodec.QuantizeYaw(v), (byte)math.min(e.ColonyId, 255), e.Colony?.PatternCode ?? 0);
        if (++filled == AgentSnapshotCodec.MaxEntries)
        {
            Flush(network, clientId, filled, ttlMs, center);
            filled = 0;
        }
    }

    private void Flush(NetworkManager network, ulong clientId, int filled, int ttlMs, float3 center)
    {
        AgentSnapshotCodec.WriteHeader(_buffer, filled, ttlMs, _tick, center);
        int length = AgentSnapshotCodec.HeaderSize + filled * AgentSnapshotCodec.EntrySize;

        using var writer = new FastBufferWriter(length, Allocator.Temp);
        writer.WriteBytesSafe(_buffer, length);
        network.CustomMessagingManager.SendNamedMessage(AgentSnapshotCodec.MessageName, clientId, writer, NetworkDelivery.UnreliableSequenced);

        MessagesSent++;
        EntriesSent += filled;
    }

    internal static bool TryGetCenter(NetworkManager network, ulong clientId, out float3 center)
    {
        center = default;
        if (!network.ConnectedClients.TryGetValue(clientId, out NetworkClient client) || client == null) return false;

        NetworkObject player = client.PlayerObject;
        if (player == null) return false;

        Vector3 p = player.transform.position;
        center = new float3(p.x, p.y, p.z);
        return math.all(math.isfinite(center));
    }

    private int SlotOf(ulong clientId, bool create)
    {
        for (int i = 0; i < _clientCount; i++)
            if (_clients[i] == clientId) return i;
        if (!create) return -1;

        if (_clientCount == _clients.Length)
        {
            System.Array.Resize(ref _clients, _clientCount << 1);
            System.Array.Resize(ref _cursors, _clientCount << 1);
        }
        _clients[_clientCount] = clientId;
        _cursors[_clientCount] = 0;
        return _clientCount++;
    }
}
