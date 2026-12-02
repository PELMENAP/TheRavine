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
    private readonly int[] _nextInCell;
    private readonly Dictionary<int2, int> _cellHeads;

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
        _candidates = new int[math.max(capacity, 1)];
        _nextInCell = new int[_candidates.Length];
        _cellHeads = new Dictionary<int2, int>(_candidates.Length);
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
                IndexPositions(positions, count, radius);
                indexed = true;
            }
            SendTo(network, clientId, center, positions, motion, entities, radius, budget, interval);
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

    private void IndexPositions(NativeArray<float3> positions, int count, float radius)
    {
        _cellHeads.Clear();
        for (int i = count - 1; i >= 0; i--)
        {
            int2 cell = (int2)math.floor(positions[i].xz / radius);
            _nextInCell[i] = _cellHeads.TryGetValue(cell, out int head) ? head : -1;
            _cellHeads[cell] = i;
        }
    }

    private void SendTo(NetworkManager network, ulong clientId, float3 center, NativeArray<float3> positions,
        MotionSystem motion, List<EntityModel> entities, float radius, int budget, float interval)
    {
        float r2 = radius * radius;
        int found = 0;
        int2 origin = (int2)math.floor(center.xz / radius);
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (!_cellHeads.TryGetValue(origin + new int2(dx, dz), out int head)) continue;
            for (int i = head; i >= 0; i = _nextInCell[i])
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
        for (int k = 0; k < toSend; k++)
        {
            int idx = _candidates[(start + k) % found];
            EntityModel e = entities[idx];
            if (e == null || e.IsDisposed || e.IsDeathPending) continue;

            float2 v = motion.VelocityBySlot(idx);
            AgentSnapshotCodec.WriteEntry(_buffer, filled, e.EntityId, center, positions[idx],
                AgentSnapshotCodec.QuantizeYaw(v), (byte)math.min(e.ColonyId, 255));
            if (++filled == AgentSnapshotCodec.MaxEntries)
            {
                Flush(network, clientId, filled, ttlMs, center);
                filled = 0;
            }
        }

        if (filled > 0) Flush(network, clientId, filled, ttlMs, center);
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

    private static bool TryGetCenter(NetworkManager network, ulong clientId, out float3 center)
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


public sealed class FireSnapshotStream : IDisposable
{
    private const string RequestMessage = "ravine.fire.request";
    private const string SnapshotMessage = "ravine.fire.snapshot";
    private const string WorldSnapshotMessage = "ravine.world.snapshot";
    private const int HeaderSize = 36;
    private const int EntrySize = 20;
    private const int PacketSize = 8192;
    private const int EntriesPerPacket = (PacketSize - HeaderSize) / EntrySize;
    private const int RequestsPerBatch = 4;
    private const double RequestInterval = 0.1;
    private const float RequestRate = 80f;
    private const float RequestBurst = 80f;

    private readonly MapGenerator _map;
    private readonly Queue<long> _requests = new();
    private readonly HashSet<long> _waiting = new();
    private readonly HashSet<long> _queued = new();
    private readonly Dictionary<long, ulong> _subscriptions = new();
    private readonly Dictionary<ulong, Dictionary<long, ulong>> _subscribers = new();
    private readonly List<long> _expiredChunks = new();
    private readonly Dictionary<ulong, RateBudget> _budgets = new();
    private readonly Dictionary<long, int> _heads = new();
    private readonly byte[] _packet = new byte[PacketSize];
    private readonly Queue<(ulong Client, long Chunk)> _worldQueue = new();
    private readonly HashSet<(ulong Client, long Chunk)> _worldQueued = new();
    private readonly Dictionary<long, ulong> _worldRevisions = new();
    private byte[] _worldOutgoing;
    private byte[] _worldIncoming;
    private ulong _worldRevision;
    private ulong _worldOutgoingRevision, _worldOutgoingToken, _worldOutgoingClient;
    private long _worldOutgoingChunk;
    private int _worldOutgoingOffset;
    private long _worldIncomingChunk;
    private ulong _worldIncomingRevision, _worldIncomingToken;
    private int _worldIncomingTotal, _worldIncomingCount;
    private FireSnapshotCell[] _entries;
    private FireSnapshotCell[] _incoming;
    private int[] _next;
    private long[] _changed;
    private NetworkManager _network;
    private FireEvent _fire;
    private bool _registered;
    private bool _client;
    private bool _disposed;
    private double _nextRequests;
    private ulong _indexedRevision = ulong.MaxValue;
    private long _incomingChunk;
    private ulong _incomingRevision;
    private int _incomingTotal;
    private int _incomingCount;
    private ulong _incomingToken;
    private ulong _nextSubscription;
    private long _lastClientChunk;
    private bool _hasClientChunk;

    public FireSnapshotStream(MapGenerator map)
    {
        _map = map;
        _map.ChunkLoaded += OnChunkLoaded;
        _map.ChunkUnloaded += OnChunkUnloaded;
        _map.WorldEditApplied += OnWorldEditApplied;
    }

    public void Tick()
    {
        if (_disposed) return;
        NetworkManager current = NetworkManager.Singleton;
        if (current == null || !current.IsListening || current.CustomMessagingManager == null || _map.Events?.Fire == null)
        {
            if (_registered) Disconnect();
            return;
        }
        if (!current.IsServer && !current.IsClient) return;
        if (!_registered || !ReferenceEquals(current, _network) || !ReferenceEquals(_fire, _map.Events.Fire) ||
            _client != (current.IsClient && !current.IsServer))
        {
            Disconnect();
            _network = current;
            _fire = _map.Events.Fire;
            _client = current.IsClient && !current.IsServer;
            int capacity = math.min(math.max(_fire.Rules.maxBurning, 1), ChunkData.TotalCells);
            _entries = new FireSnapshotCell[math.max(_fire.Rules.maxBurning, 1)];
            _incoming = new FireSnapshotCell[capacity];
            _next = new int[_entries.Length];
            _changed = new long[math.max(_entries.Length * 2, 1)];
            if (current.IsServer)
            {
                _fire.TrackSnapshotChanges = true;
                current.OnClientConnectedCallback += OnClientConnected;
                current.OnClientDisconnectCallback += OnClientDisconnected;
                foreach (ulong clientId in current.ConnectedClientsIds)
                    if (clientId != NetworkManager.ServerClientId) OnClientConnected(clientId);
                current.CustomMessagingManager.RegisterNamedMessageHandler(RequestMessage, OnRequest);
            }
            else if (_client)
            {
                current.CustomMessagingManager.RegisterNamedMessageHandler(SnapshotMessage, OnSnapshot);
                current.CustomMessagingManager.RegisterNamedMessageHandler(WorldSnapshotMessage, OnWorldSnapshot);
                _fire.ResetSnapshots();
                _map.VisitLoadedChunks(OnChunkLoaded);
            }
            _registered = true;
        }

        if (_network.IsServer) { SendChanges(); SendWorldPacket(); }
        else if (_client) SendRequests();
    }

    private void OnChunkLoaded(long chunk)
    {
        if (!_client) return;
        _nextSubscription++;
        if (_nextSubscription == 0) _nextSubscription++;
        _subscriptions[chunk] = _nextSubscription;
        QueueRefresh(chunk);
    }

    private void OnChunkUnloaded(long chunk)
    {
        _worldRevisions.Remove(chunk);
        _waiting.Remove(chunk);
        if (_client && _subscriptions.TryGetValue(chunk, out ulong token))
        {
            if (_network != null && _network.IsConnectedClient) SendRequest(chunk, token, false);
            _subscriptions.Remove(chunk);
        }
        if (_requests.Count > _waiting.Count * 2 + 64)
        {
            _requests.Clear();
            _queued.Clear();
            foreach (long pending in _waiting)
            {
                _queued.Add(pending);
                _requests.Enqueue(pending);
            }
        }
        if (_client) _fire?.UnloadSnapshot(chunk);
    }

    private void QueueRefresh(long chunk)
    {
        if (!_subscriptions.ContainsKey(chunk) || !_waiting.Add(chunk)) return;
        if (_queued.Add(chunk)) _requests.Enqueue(chunk);
    }

    private void SendRequests()
    {
        if (!_network.IsConnectedClient || _network.LocalClient?.PlayerObject == null) return;
        Vector3 position = _network.LocalClient.PlayerObject.transform.position;
        long current = Position2Int.Pack(MapGenerator.ChunkCoord(position.x), MapGenerator.ChunkCoord(position.z));
        if (!_hasClientChunk || current != _lastClientChunk)
        {
            _hasClientChunk = true;
            _lastClientChunk = current;
            _map.VisitLoadedChunks(QueueRefresh);
        }
        if (Time.unscaledTimeAsDouble < _nextRequests) return;
        _nextRequests = Time.unscaledTimeAsDouble + RequestInterval;
        int count = math.min(RequestsPerBatch, _requests.Count);
        for (int i = 0; i < count; i++)
        {
            long chunk = _requests.Dequeue();
            _queued.Remove(chunk);
            if (!_waiting.Contains(chunk) || !_map.HasChunk(chunk) || !_subscriptions.TryGetValue(chunk, out ulong token)) continue;
            SendRequest(chunk, token, true);
            if (_queued.Add(chunk)) _requests.Enqueue(chunk);
        }
    }

    private void SendRequest(long chunk, ulong token, bool subscribe)
    {
        const int length = sizeof(long) + sizeof(ulong) + sizeof(byte);
        BinaryPrimitives.WriteInt64LittleEndian(_packet.AsSpan(0, 8), chunk);
        BinaryPrimitives.WriteUInt64LittleEndian(_packet.AsSpan(8, 8), token);
        _packet[16] = subscribe ? (byte)1 : (byte)0;
        using var writer = new FastBufferWriter(length, Allocator.Temp);
        writer.WriteBytesSafe(_packet, length);
        _network.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
    }

    private void OnClientConnected(ulong client)
    {
        if (client == NetworkManager.ServerClientId || _subscribers.ContainsKey(client)) return;
        int reach = SubscriptionReach();
        int side = reach * 2 + 1;
        _subscribers.Add(client, new Dictionary<long, ulong>(side * side));
    }

    private int SubscriptionReach() =>
        math.max(_map.NalReach, _map.ViewRingCount * MapGenerator.WindowSide + MapGenerator.chunkScale) + 2;

    private void OnRequest(ulong sender, FastBufferReader reader)
    {
        const int length = sizeof(long) + sizeof(ulong) + sizeof(byte);
        if (!_network.IsServer || sender == NetworkManager.ServerClientId || reader.Length != length ||
            !_network.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client?.PlayerObject == null ||
            !_subscribers.TryGetValue(sender, out Dictionary<long, ulong> subscriptions)) return;
        if (!_budgets.TryGetValue(sender, out RateBudget budget)) budget = default;
        if (!budget.TryConsume(Time.unscaledTimeAsDouble, RequestRate, RequestBurst)) return;
        _budgets[sender] = budget;
        byte[] packet = _packet;
        reader.ReadBytesSafe(ref packet, length);
        long chunk = BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(0, 8));
        ulong token = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(8, 8));
        byte op = packet[16];
        if (token == 0 || op > 1) return;
        if (op == 0)
        {
            if (subscriptions.TryGetValue(chunk, out ulong current) && current == token)
            {
                subscriptions.Remove(chunk);
                _worldQueued.Remove((sender, chunk));
                CompactWorldQueue();
            }
            return;
        }
        Vector3 position = client.PlayerObject.transform.position;
        if (!math.all(math.isfinite((float3)position))) return;
        long x = MapGenerator.ChunkCoord(position.x), z = MapGenerator.ChunkCoord(position.z);
        long dx = (long)Position2Int.GetX(chunk) - x, dz = (long)Position2Int.GetY(chunk) - z;
        int reach = SubscriptionReach();
        if (Math.Abs(dx) > reach || Math.Abs(dz) > reach) return;
        int side = reach * 2 + 1;
        if (!subscriptions.ContainsKey(chunk) && subscriptions.Count >= side * side)
        {
            _expiredChunks.Clear();
            foreach (var item in subscriptions)
                if (Math.Abs((long)Position2Int.GetX(item.Key) - x) > reach || Math.Abs((long)Position2Int.GetY(item.Key) - z) > reach)
                    _expiredChunks.Add(item.Key);
            foreach (long old in _expiredChunks)
            {
                subscriptions.Remove(old);
                _worldQueued.Remove((sender, old));
            }
            CompactWorldQueue();
            if (subscriptions.Count >= side * side) return;
        }
        UpdateWorldSubscription(sender, chunk, token, subscriptions);
        BuildIndex();
        SendSnapshot(sender, chunk, token);
    }

    private void UpdateWorldSubscription(ulong client, long chunk, ulong token, Dictionary<long, ulong> subscriptions)
    {
        bool changed = !subscriptions.TryGetValue(chunk, out ulong previous) || previous != token;
        subscriptions[chunk] = token;
        if (changed) QueueWorldSnapshot(client, chunk);
    }

    private void OnWorldEditApplied(long chunk)
    {
        if (!_registered || _network == null || !_network.IsServer) return;
        QueueWorldSnapshotsForEdit(chunk);
    }

    private void QueueWorldSnapshotsForEdit(long chunk)
    {
        _worldRevision++;
        foreach (var client in _subscribers)
            if (client.Value.ContainsKey(chunk)) QueueWorldSnapshot(client.Key, chunk);
    }

    private void QueueWorldSnapshot(ulong client, long chunk)
    {
        var key = (client, chunk);
        if (_worldQueued.Add(key)) _worldQueue.Enqueue(key);
    }

    private void CompactWorldQueue()
    {
        if (_worldQueue.Count <= _worldQueued.Count * 2 + 64) return;
        _worldQueue.Clear();
        foreach (var key in _worldQueued) _worldQueue.Enqueue(key);
    }

    private void SendWorldPacket()
    {
        if (!BuildWorldPacket(out ulong client, out int length)) return;
        using var writer = new FastBufferWriter(length, Allocator.Temp);
        writer.WriteBytesSafe(_packet, length);
        _network.CustomMessagingManager.SendNamedMessage(WorldSnapshotMessage, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
    }

    private bool BuildWorldPacket(out ulong client, out int length)
    {
        client = 0;
        length = 0;
        BeginWorldSnapshot();
        if (_worldOutgoing == null) return false;
        if (!_subscribers.TryGetValue(_worldOutgoingClient, out var current) ||
            !current.TryGetValue(_worldOutgoingChunk, out ulong currentToken) || currentToken != _worldOutgoingToken)
        {
            _worldOutgoing = null;
            return false;
        }
        int count = math.min(PacketSize - HeaderSize, _worldOutgoing.Length - _worldOutgoingOffset);
        BinaryPrimitives.WriteInt64LittleEndian(_packet.AsSpan(0, 8), _worldOutgoingChunk);
        BinaryPrimitives.WriteUInt64LittleEndian(_packet.AsSpan(8, 8), _worldOutgoingRevision);
        BinaryPrimitives.WriteUInt64LittleEndian(_packet.AsSpan(16, 8), _worldOutgoingToken);
        BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(24, 4), _worldOutgoing.Length);
        BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(28, 4), _worldOutgoingOffset);
        BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(32, 4), count);
        Buffer.BlockCopy(_worldOutgoing, _worldOutgoingOffset, _packet, HeaderSize, count);
        length = HeaderSize + count;
        client = _worldOutgoingClient;
        _worldOutgoingOffset += count;
        if (_worldOutgoingOffset == _worldOutgoing.Length) _worldOutgoing = null;
        return true;
    }

    private void BeginWorldSnapshot()
    {
        while (_worldOutgoing == null && _worldQueue.Count > 0)
        {
            var key = _worldQueue.Dequeue();
            if (!_worldQueued.Remove(key)) continue;
            if (!_subscribers.TryGetValue(key.Client, out var subscriptions) ||
                !subscriptions.TryGetValue(key.Chunk, out ulong token)) continue;
            ChunkData chunk = _map.EnsureChunk(key.Chunk, 0);
            _worldOutgoing = ChunkSnapshotCodec.Capture(chunk);
            _worldOutgoingClient = key.Client;
            _worldOutgoingChunk = key.Chunk;
            _worldOutgoingToken = token;
            _worldOutgoingRevision = _worldRevision;
            _worldOutgoingOffset = 0;
        }
    }

    private void OnWorldSnapshot(ulong sender, FastBufferReader reader)
    {
        if (!_client || sender != NetworkManager.ServerClientId || reader.Length < HeaderSize || reader.Length > PacketSize) return;
        int length = reader.Length;
        byte[] packet = _packet;
        reader.ReadBytesSafe(ref packet, length);
        long chunk = BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(0, 8));
        ulong revision = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(8, 8));
        ulong token = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(16, 8));
        int total = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(24, 4));
        int offset = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(28, 4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(32, 4));
        if (!_map.HasChunk(chunk) || !_subscriptions.TryGetValue(chunk, out ulong expected) ||
            !AcceptWorldSnapshot(token, expected, revision, _worldRevisions.TryGetValue(chunk, out ulong applied), applied) ||
            total <= 0 || total > ChunkSnapshotCodec.MaxBytes || offset < 0 || count <= 0 ||
            offset > total || count > total - offset || length != HeaderSize + count) return;
        if (offset == 0)
        {
            _worldIncoming = new byte[total];
            _worldIncomingChunk = chunk;
            _worldIncomingToken = token;
            _worldIncomingRevision = revision;
            _worldIncomingTotal = total;
            _worldIncomingCount = 0;
        }
        if (_worldIncoming == null || _worldIncomingChunk != chunk || _worldIncomingToken != token ||
            _worldIncomingRevision != revision || _worldIncomingTotal != total || _worldIncomingCount != offset) return;
        Buffer.BlockCopy(packet, HeaderSize, _worldIncoming, offset, count);
        _worldIncomingCount += count;
        if (_worldIncomingCount != total) return;
        bool hasRevision = _worldRevisions.TryGetValue(chunk, out ulong lastRevision);
        if (ApplyReceivedWorldSnapshot(_map, chunk, token, expected, revision, hasRevision, lastRevision, _worldIncoming))
        {
            _worldRevisions[chunk] = revision;
        }
        _worldIncoming = null;
    }

    public static bool AcceptWorldSnapshot(ulong token, ulong expected, ulong revision, bool hasRevision, ulong applied) =>
        token != 0 && token == expected && (!hasRevision || revision >= applied);

    public static bool ApplyReceivedWorldSnapshot(MapGenerator map, long chunk, ulong token, ulong expected, ulong revision,
        bool hasRevision, ulong applied, byte[] payload) => map != null &&
        AcceptWorldSnapshot(token, expected, revision, hasRevision, applied) && map.ApplyChunkSnapshot(chunk, payload);

    private void BuildIndex()
    {
        if (_indexedRevision == _fire.SnapshotRevision) return;
        if (_entries.Length < _fire.BurningCount)
        {
            Array.Resize(ref _entries, _fire.BurningCount);
            Array.Resize(ref _next, _entries.Length);
        }
        _heads.Clear();
        int count = _fire.CopyAllSnapshots(_entries);
        if (count < 0) return;
        for (int i = 0; i < count; i++)
        {
            long cell = _entries[i].Cell;
            long chunk = MapGenerator.CellToChunk(Position2Int.GetX(cell), Position2Int.GetY(cell));
            _next[i] = _heads.TryGetValue(chunk, out int head) ? head : -1;
            _heads[chunk] = i;
        }
        _indexedRevision = _fire.SnapshotRevision;
    }

    private void SendChanges()
    {
        int count = _fire.CopyChangedChunks(_changed);
        if (count < 0)
        {
            Array.Resize(ref _changed, _changed.Length * 2);
            return;
        }
        if (count == 0) return;
        BuildIndex();
        var clients = _network.ConnectedClientsIds;
        for (int i = 0; i < count; i++)
            for (int c = 0; c < clients.Count; c++)
                if (_subscribers.TryGetValue(clients[c], out Dictionary<long, ulong> subscriptions) &&
                    subscriptions.TryGetValue(_changed[i], out ulong token)) SendSnapshot(clients[c], _changed[i], token);
        _fire.ClearChangedChunks();
    }

    private void SendSnapshot(ulong client, long chunk, ulong token)
    {
        int head = _heads.TryGetValue(chunk, out int first) ? first : -1;
        int total = 0;
        for (int i = head; i >= 0; i = _next[i]) total++;
        int offset = 0;
        int cursor = head;
        do
        {
            int count = math.min(EntriesPerPacket, total - offset);
            BinaryPrimitives.WriteInt64LittleEndian(_packet.AsSpan(0, 8), chunk);
            BinaryPrimitives.WriteUInt64LittleEndian(_packet.AsSpan(8, 8), _fire.SnapshotRevision);
            BinaryPrimitives.WriteUInt64LittleEndian(_packet.AsSpan(16, 8), token);
            BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(24, 4), total);
            BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(28, 4), offset);
            BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(32, 4), count);
            for (int j = 0; j < count; j++)
            {
                FireSnapshotCell cell = _entries[cursor];
                int p = HeaderSize + j * EntrySize;
                BinaryPrimitives.WriteInt64LittleEndian(_packet.AsSpan(p, 8), cell.Cell);
                BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(p + 8, 4), BitConverter.SingleToInt32Bits(cell.Left));
                BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(p + 12, 4), BitConverter.SingleToInt32Bits(cell.Total));
                BinaryPrimitives.WriteInt32LittleEndian(_packet.AsSpan(p + 16, 4), BitConverter.SingleToInt32Bits(cell.Size));
                cursor = _next[cursor];
            }
            int length = HeaderSize + count * EntrySize;
            using var writer = new FastBufferWriter(length, Allocator.Temp);
            writer.WriteBytesSafe(_packet, length);
            _network.CustomMessagingManager.SendNamedMessage(SnapshotMessage, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
            offset += count;
        } while (offset < total);
    }

    private void OnSnapshot(ulong sender, FastBufferReader reader)
    {
        if (!_client || sender != NetworkManager.ServerClientId || reader.Length < HeaderSize || reader.Length > PacketSize) return;
        int length = reader.Length;
        byte[] packet = _packet;
        reader.ReadBytesSafe(ref packet, length);
        long chunk = BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(0, 8));
        ulong revision = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(8, 8));
        ulong token = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(16, 8));
        int total = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(24, 4));
        int offset = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(28, 4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(32, 4));
        if (!_map.HasChunk(chunk) || !_subscriptions.TryGetValue(chunk, out ulong expected) || token != expected || total < 0 || total > ChunkData.TotalCells || offset < 0 || count < 0 ||
            count > EntriesPerPacket || offset > total || count > total - offset || length != HeaderSize + count * EntrySize ||
            (total > 0 && count == 0)) return;
        if (_incoming.Length < total) Array.Resize(ref _incoming, total);
        if (offset == 0)
        {
            _incomingChunk = chunk;
            _incomingRevision = revision;
            _incomingToken = token;
            _incomingTotal = total;
            _incomingCount = 0;
        }
        if (_incomingChunk != chunk || _incomingRevision != revision || _incomingToken != token || _incomingTotal != total || _incomingCount != offset) return;
        for (int i = 0; i < count; i++)
        {
            int p = HeaderSize + i * EntrySize;
            _incoming[offset + i] = new FireSnapshotCell
            {
                Cell = BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(p, 8)),
                Left = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(p + 8, 4))),
                Total = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(p + 12, 4))),
                Size = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(p + 16, 4)))
            };
        }
        _incomingCount += count;
        if (_incomingCount != total) return;
        if (ApplyReceivedSnapshot(_fire, chunk, token, expected, revision, _incoming, total) || _fire.HasSnapshotRevision(chunk, revision))
            _waiting.Remove(chunk);
    }

    public static bool ApplyReceivedSnapshot(FireEvent fire, long chunk, ulong token, ulong expected, ulong revision,
        FireSnapshotCell[] cells, int count) => token != 0 && token == expected && fire.ApplyChunkSnapshot(chunk, revision, cells, count);

    private void OnClientDisconnected(ulong client)
    {
        _budgets.Remove(client);
        if (_subscribers.TryGetValue(client, out var subscriptions))
            foreach (var item in subscriptions) _worldQueued.Remove((client, item.Key));
        _subscribers.Remove(client);
        CompactWorldQueue();
    }

    private void Disconnect()
    {
        if (_registered && _network != null && _network.CustomMessagingManager != null)
        {
            if (_client)
            {
                _network.CustomMessagingManager.UnregisterNamedMessageHandler(SnapshotMessage);
                _network.CustomMessagingManager.UnregisterNamedMessageHandler(WorldSnapshotMessage);
            }
            else _network.CustomMessagingManager.UnregisterNamedMessageHandler(RequestMessage);
        }
        if (_client) _fire?.ResetSnapshots();
        else if (_fire != null && !_fire.IsDisposed)
        {
            _fire.TrackSnapshotChanges = false;
            _fire.ClearChangedChunks();
        }
        if (_network != null && !_client)
        {
            _network.OnClientConnectedCallback -= OnClientConnected;
            _network.OnClientDisconnectCallback -= OnClientDisconnected;
        }
        _waiting.Clear();
        _queued.Clear();
        _subscriptions.Clear();
        _subscribers.Clear();
        _expiredChunks.Clear();
        _hasClientChunk = false;
        _requests.Clear();
        _budgets.Clear();
        _heads.Clear();
        _worldQueue.Clear();
        _worldQueued.Clear();
        _worldRevisions.Clear();
        _worldIncoming = null;
        _worldOutgoing = null;
        _worldRevision = 0;
        _indexedRevision = ulong.MaxValue;
        _network = null;
        _fire = null;
        _registered = false;
        _client = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Disconnect();
        _map.ChunkLoaded -= OnChunkLoaded;
        _map.ChunkUnloaded -= OnChunkUnloaded;
        _map.WorldEditApplied -= OnWorldEditApplied;
        _disposed = true;
    }
}
