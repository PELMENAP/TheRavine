using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;

using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public sealed class FireSnapshotStream : IDisposable
    {
        public const string SnapshotMessage = "ravine.fire.snapshot";
        private const int HeaderSize = 36;
        private const int EntrySize = 20;
        private const int PacketSize = 8192;
        private const int EntriesPerPacket = (PacketSize - HeaderSize) / EntrySize;

        private readonly MapGenerator _map;
        private readonly SnapshotSubscriptions _subscriptions;
        private readonly Dictionary<long, int> _heads = new();
        private readonly byte[] _packet = new byte[PacketSize];
        private FireSnapshotCell[] _entries;
        private FireSnapshotCell[] _incoming;
        private int[] _next;
        private long[] _changed;
        private NetworkManager _network;
        private FireEvent _fire;
        private bool _bound;
        private bool _client;
        private bool _disposed;
        private int _session;
        private ulong _indexedRevision = ulong.MaxValue;
        private long _incomingChunk;
        private ulong _incomingRevision;
        private int _incomingTotal;
        private int _incomingCount;
        private ulong _incomingToken;

        public FireSnapshotStream(MapGenerator map, SnapshotSubscriptions subscriptions)
        {
            _map = map;
            _subscriptions = subscriptions;
            _map.ChunkUnloaded += OnChunkUnloaded;
            _subscriptions.Subscribed += OnSubscribed;
        }

        public void Tick()
        {
            if (_disposed) return;
            FireEvent fire = _map.Events?.Fire;
            if (!_subscriptions.Active || fire == null)
            {
                if (_bound) Unbind();
                return;
            }
            if (!_bound || _session != _subscriptions.Session || !ReferenceEquals(fire, _fire))
            {
                Unbind();
                Bind(fire);
            }
            if (!_client) SendChanges();
        }

        private void Bind(FireEvent fire)
        {
            _network = _subscriptions.Network;
            _fire = fire;
            _client = _subscriptions.IsRemoteClient;
            _session = _subscriptions.Session;
            int capacity = math.min(math.max(_fire.Rules.maxBurning, 1), ChunkData.TerrainCells);
            _entries = new FireSnapshotCell[math.max(_fire.Rules.maxBurning, 1)];
            _incoming = new FireSnapshotCell[capacity];
            _next = new int[_entries.Length];
            _changed = new long[math.max(_entries.Length * 2, 1)];
            if (_client)
            {
                _network.CustomMessagingManager.RegisterNamedMessageHandler(SnapshotMessage, OnSnapshot);
                _fire.ResetSnapshots();
            }
            else _fire.TrackSnapshotChanges = true;
            _bound = true;
        }

        private void Unbind()
        {
            if (_bound && _client && _network != null && _network.CustomMessagingManager != null)
                _network.CustomMessagingManager.UnregisterNamedMessageHandler(SnapshotMessage);
            if (_client) _fire?.ResetSnapshots();
            else if (_fire != null && !_fire.IsDisposed)
            {
                _fire.TrackSnapshotChanges = false;
                _fire.ClearChangedChunks();
            }
            _heads.Clear();
            _indexedRevision = ulong.MaxValue;
            _network = null;
            _fire = null;
            _bound = false;
            _client = false;
        }

        private void OnChunkUnloaded(long chunk)
        {
            if (_client) _fire?.UnloadSnapshot(chunk);
        }

        private void OnSubscribed(ulong client, long chunk, ulong token, bool changed)
        {
            if (!_bound || _client) return;
            BuildIndex();
            SendSnapshot(client, chunk, token);
        }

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
                long chunk = MapGenerator.CellToChunkTerrain(Position2Int.GetX(cell), Position2Int.GetY(cell));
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
                    if (_subscriptions.Subscribers.TryGetValue(clients[c], out Dictionary<long, ulong> subscriptions) &&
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
            if (!_map.HasChunk(chunk) || !_subscriptions.TryGetToken(chunk, out ulong expected) || token != expected || total < 0 || total > ChunkData.TerrainCells || offset < 0 || count < 0 ||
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
                _subscriptions.Acknowledge(chunk);
        }

        public static bool ApplyReceivedSnapshot(FireEvent fire, long chunk, ulong token, ulong expected, ulong revision,
            FireSnapshotCell[] cells, int count) => token != 0 && token == expected && fire.ApplyChunkSnapshot(chunk, revision, cells, count);

        public void Dispose()
        {
            if (_disposed) return;
            Unbind();
            _map.ChunkUnloaded -= OnChunkUnloaded;
            _subscriptions.Subscribed -= OnSubscribed;
            _disposed = true;
        }
    }
}
