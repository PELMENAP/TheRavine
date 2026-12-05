using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

namespace TheRavine.Generator
{
    public sealed class WorldSnapshotStream : IDisposable
    {
        public const string SnapshotMessage = "ravine.world.snapshot";
        private const int HeaderSize = WorldSnapshotScheduler.HeaderSize;
        private const int PacketSize = WorldSnapshotScheduler.PacketSize;

        private readonly MapGenerator _map;
        private readonly SnapshotSubscriptions _subscriptions;
        private readonly WorldSnapshotScheduler _world;
        private readonly byte[] _packet = new byte[PacketSize];
        private readonly double _minInterval;
        private readonly int _budget;
        private readonly Action<ulong, byte[], int> _send;
        private readonly Dictionary<long, ulong> _revisions = new();
        private byte[] _incoming;
        private long _incomingChunk;
        private ulong _incomingRevision, _incomingToken;
        private int _incomingTotal, _incomingCount;
        private NetworkManager _network;
        private bool _bound;
        private bool _client;
        private bool _disposed;
        private int _session;
        private double _nextScan;

        public WorldSnapshotStream(MapGenerator map, SnapshotSubscriptions subscriptions, float snapshotMinInterval = 0.25f, int snapshotBytesPerFrame = 16384)
        {
            _map = map;
            _subscriptions = subscriptions;
            _minInterval = math.max(snapshotMinInterval, 0.02f);
            _budget = math.max(snapshotBytesPerFrame, PacketSize);
            _send = Send;
            _world = new WorldSnapshotScheduler(LookupChunk, LoadChunk, TokenOf);
            _map.ChunkUnloaded += OnChunkUnloaded;
            _subscriptions.ClientAdded += OnClientAdded;
            _subscriptions.ClientRemoved += OnClientRemoved;
            _subscriptions.Subscribed += OnSubscribed;
            _subscriptions.Unsubscribed += OnUnsubscribed;
        }

        public void Tick()
        {
            if (_disposed) return;
            if (!_subscriptions.Active)
            {
                if (_bound) Unbind();
                return;
            }
            if (!_bound || _session != _subscriptions.Session)
            {
                Unbind();
                Bind();
            }
            if (!_client) Serve();
        }

        private ChunkData LookupChunk(long chunk) => _map.TryGetChunk(chunk, out ChunkData data) ? data : null;

        private ChunkData LoadChunk(long chunk) => _map.EnsureChunk(chunk, 0);

        private ulong TokenOf(ulong client, long chunk) =>
            _subscriptions.Subscribers.TryGetValue(client, out var subscriptions) && subscriptions.TryGetValue(chunk, out ulong token) ? token : 0UL;

        private void Bind()
        {
            _network = _subscriptions.Network;
            _client = _subscriptions.IsRemoteClient;
            _session = _subscriptions.Session;
            if (_client) _network.CustomMessagingManager.RegisterNamedMessageHandler(SnapshotMessage, OnWorldSnapshot);
            else foreach (ulong client in _subscriptions.Subscribers.Keys) _world.AddClient(client);
            _bound = true;
        }

        private void Unbind()
        {
            if (_bound && _client && _network != null && _network.CustomMessagingManager != null)
                _network.CustomMessagingManager.UnregisterNamedMessageHandler(SnapshotMessage);
            _world.Clear();
            _revisions.Clear();
            _incoming = null;
            _nextScan = 0d;
            _network = null;
            _bound = false;
            _client = false;
        }

        private void OnClientAdded(ulong client) => _world.AddClient(client);

        private void OnClientRemoved(ulong client) => _world.RemoveClient(client);

        private void OnSubscribed(ulong client, long chunk, ulong token, bool changed)
        {
            if (changed) _world.Request(client, chunk);
        }

        private void OnUnsubscribed(ulong client, long chunk) => _world.Cancel(client, chunk);

        private void OnChunkUnloaded(long chunk)
        {
            _revisions.Remove(chunk);
            _world.ChunkUnloaded(chunk);
        }

        private void Serve()
        {
            double now = Time.unscaledTimeAsDouble;
            if (now >= _nextScan)
            {
                _nextScan = now + _minInterval;
                foreach (var item in _subscriptions.Subscribers) _world.Scan(item.Key, item.Value);
            }
            _world.Pump(_budget, _packet, _send);
        }

        private void Send(ulong client, byte[] packet, int length)
        {
            using var writer = new FastBufferWriter(length, Allocator.Temp);
            writer.WriteBytesSafe(packet, length);
            _network.CustomMessagingManager.SendNamedMessage(SnapshotMessage, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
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
            if (!_map.HasChunk(chunk) || !_subscriptions.TryGetToken(chunk, out ulong expected) ||
                !AcceptWorldSnapshot(token, expected, revision, _revisions.TryGetValue(chunk, out ulong applied), applied) ||
                total <= 0 || total > ChunkSnapshotCodec.MaxBytes || offset < 0 || count <= 0 ||
                offset > total || count > total - offset || length != HeaderSize + count) return;
            if (offset == 0)
            {
                _incoming = new byte[total];
                _incomingChunk = chunk;
                _incomingToken = token;
                _incomingRevision = revision;
                _incomingTotal = total;
                _incomingCount = 0;
            }
            if (_incoming == null || _incomingChunk != chunk || _incomingToken != token ||
                _incomingRevision != revision || _incomingTotal != total || _incomingCount != offset) return;
            Buffer.BlockCopy(packet, HeaderSize, _incoming, offset, count);
            _incomingCount += count;
            if (_incomingCount != total) return;
            bool hasRevision = _revisions.TryGetValue(chunk, out ulong lastRevision);
            if (ApplyReceivedWorldSnapshot(_map, chunk, token, expected, revision, hasRevision, lastRevision, _incoming))
            {
                _revisions[chunk] = revision;
            }
            _incoming = null;
        }

        public static bool AcceptWorldSnapshot(ulong token, ulong expected, ulong revision, bool hasRevision, ulong applied) =>
            token != 0 && token == expected && (!hasRevision || revision >= applied);

        public static bool ApplyReceivedWorldSnapshot(MapGenerator map, long chunk, ulong token, ulong expected, ulong revision,
            bool hasRevision, ulong applied, byte[] payload) => map != null &&
            AcceptWorldSnapshot(token, expected, revision, hasRevision, applied) && map.ApplyChunkSnapshot(chunk, payload);

        public void Dispose()
        {
            if (_disposed) return;
            Unbind();
            _map.ChunkUnloaded -= OnChunkUnloaded;
            _subscriptions.ClientAdded -= OnClientAdded;
            _subscriptions.ClientRemoved -= OnClientRemoved;
            _subscriptions.Subscribed -= OnSubscribed;
            _subscriptions.Unsubscribed -= OnUnsubscribed;
            _disposed = true;
        }
    }
}
