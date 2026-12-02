using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public sealed class SnapshotSubscriptions : IDisposable
    {
        public const string RequestMessage = "ravine.fire.request";
        private const int RequestLength = sizeof(long) + sizeof(ulong) + sizeof(byte);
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
        private readonly byte[] _packet = new byte[RequestLength];
        private NetworkManager _network;
        private bool _registered;
        private bool _client;
        private bool _disposed;
        private double _nextRequests;
        private ulong _nextSubscription;
        private long _lastClientChunk;
        private bool _hasClientChunk;

        public event Action<ulong> ClientAdded;
        public event Action<ulong> ClientRemoved;
        public event Action<ulong, long, ulong, bool> Subscribed;
        public event Action<ulong, long> Unsubscribed;

        public SnapshotSubscriptions(MapGenerator map)
        {
            _map = map;
            _map.ChunkLoaded += OnChunkLoaded;
            _map.ChunkUnloaded += OnChunkUnloaded;
        }

        public Dictionary<ulong, Dictionary<long, ulong>> Subscribers => _subscribers;
        internal NetworkManager Network => _network;
        internal bool Active => _registered;
        internal bool IsRemoteClient => _registered && _client;
        internal int Session { get; private set; }

        public int Reach => math.max(_map.NalReach, _map.ViewRingCount * MapGenerator.WindowSide + MapGenerator.chunkScale) + 2;

        public bool TryGetToken(long chunk, out ulong token) => _subscriptions.TryGetValue(chunk, out token);

        public void Acknowledge(long chunk) => _waiting.Remove(chunk);

        public void Tick()
        {
            if (_disposed) return;
            NetworkManager current = NetworkManager.Singleton;
            if (current == null || !current.IsListening || current.CustomMessagingManager == null)
            {
                if (_registered) Disconnect();
                return;
            }
            if (!current.IsServer && !current.IsClient) return;
            bool client = current.IsClient && !current.IsServer;
            if (!_registered || !ReferenceEquals(current, _network) || _client != client)
            {
                Disconnect();
                Connect(current, client);
            }
            if (_client) SendRequests();
        }

        public void AddClient(ulong client)
        {
            if (client == NetworkManager.ServerClientId || _subscribers.ContainsKey(client)) return;
            int side = Reach * 2 + 1;
            _subscribers.Add(client, new Dictionary<long, ulong>(side * side));
            ClientAdded?.Invoke(client);
        }

        public bool Register(ulong client, long chunk, ulong token)
        {
            if (!_subscribers.TryGetValue(client, out Dictionary<long, ulong> subscriptions)) return false;
            Subscribe(client, subscriptions, chunk, token);
            return true;
        }

        private void Connect(NetworkManager current, bool client)
        {
            _network = current;
            _client = client;
            if (!client)
            {
                current.OnClientConnectedCallback += OnClientConnected;
                current.OnClientDisconnectCallback += OnClientDisconnected;
                foreach (ulong clientId in current.ConnectedClientsIds) AddClient(clientId);
                current.CustomMessagingManager.RegisterNamedMessageHandler(RequestMessage, OnRequest);
            }
            _registered = true;
            Session++;
            if (client) _map.VisitLoadedChunks(OnChunkLoaded);
        }

        private void Disconnect()
        {
            if (_registered && _network != null && _network.CustomMessagingManager != null && !_client)
                _network.CustomMessagingManager.UnregisterNamedMessageHandler(RequestMessage);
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
            _network = null;
            _registered = false;
            _client = false;
            Session++;
        }

        private void OnClientConnected(ulong client) => AddClient(client);

        private void OnClientDisconnected(ulong client)
        {
            _budgets.Remove(client);
            if (_subscribers.Remove(client)) ClientRemoved?.Invoke(client);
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
            BinaryPrimitives.WriteInt64LittleEndian(_packet.AsSpan(0, 8), chunk);
            BinaryPrimitives.WriteUInt64LittleEndian(_packet.AsSpan(8, 8), token);
            _packet[16] = subscribe ? (byte)1 : (byte)0;
            using var writer = new FastBufferWriter(RequestLength, Allocator.Temp);
            writer.WriteBytesSafe(_packet, RequestLength);
            _network.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }

        private void OnRequest(ulong sender, FastBufferReader reader)
        {
            if (!_network.IsServer || sender == NetworkManager.ServerClientId || reader.Length != RequestLength ||
                !_network.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client?.PlayerObject == null ||
                !_subscribers.TryGetValue(sender, out Dictionary<long, ulong> subscriptions)) return;
            if (!_budgets.TryGetValue(sender, out RateBudget budget)) budget = default;
            if (!budget.TryConsume(Time.unscaledTimeAsDouble, RequestRate, RequestBurst)) return;
            _budgets[sender] = budget;
            byte[] packet = _packet;
            reader.ReadBytesSafe(ref packet, RequestLength);
            long chunk = BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(0, 8));
            ulong token = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(8, 8));
            byte op = packet[16];
            if (token == 0 || op > 1) return;
            if (op == 0)
            {
                if (subscriptions.TryGetValue(chunk, out ulong current) && current == token)
                {
                    subscriptions.Remove(chunk);
                    Unsubscribed?.Invoke(sender, chunk);
                }
                return;
            }
            Vector3 position = client.PlayerObject.transform.position;
            if (!math.all(math.isfinite((float3)position))) return;
            long x = MapGenerator.ChunkCoord(position.x), z = MapGenerator.ChunkCoord(position.z);
            long dx = (long)Position2Int.GetX(chunk) - x, dz = (long)Position2Int.GetY(chunk) - z;
            int reach = Reach;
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
                    Unsubscribed?.Invoke(sender, old);
                }
                if (subscriptions.Count >= side * side) return;
            }
            Subscribe(sender, subscriptions, chunk, token);
        }

        private void Subscribe(ulong client, Dictionary<long, ulong> subscriptions, long chunk, ulong token)
        {
            bool changed = !subscriptions.TryGetValue(chunk, out ulong previous) || previous != token;
            subscriptions[chunk] = token;
            Subscribed?.Invoke(client, chunk, token, changed);
        }

        public void Dispose()
        {
            if (_disposed) return;
            Disconnect();
            _map.ChunkLoaded -= OnChunkLoaded;
            _map.ChunkUnloaded -= OnChunkUnloaded;
            _disposed = true;
        }
    }
}
