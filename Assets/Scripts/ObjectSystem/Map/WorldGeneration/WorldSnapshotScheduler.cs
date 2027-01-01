using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace TheRavine.Generator
{
    public sealed class WorldSnapshotScheduler
    {
        public const int HeaderSize = 36;
        public const int PacketSize = 8192;

        private struct Sent
        {
            public int Version;
            public int HeightVersion;
        }

        private sealed class Client
        {
            public readonly Queue<long> Pending = new();
            public readonly HashSet<long> Queued = new();
            public readonly Dictionary<long, Sent> Sent = new();
            public readonly MemoryStream Payload = new();
            public readonly BinaryWriter Writer;
            public int Length;
            public long Chunk;
            public ulong Token;
            public ulong Revision;
            public int Offset;

            public Client() => Writer = new BinaryWriter(Payload);
        }

        private readonly Func<long, ChunkData> _lookup;
        private readonly Func<long, ChunkData> _load;
        private readonly Func<ulong, long, ulong> _token;
        private readonly Dictionary<ulong, Client> _clients = new();
        private readonly List<ulong> _order = new();
        private ulong _revision;
        private int _cursor;

        public WorldSnapshotScheduler(Func<long, ChunkData> lookup, Func<long, ChunkData> load, Func<ulong, long, ulong> token)
        {
            _lookup = lookup;
            _load = load;
            _token = token;
        }

        public int ClientCount => _order.Count;

        public int PendingCount(ulong client) =>
            _clients.TryGetValue(client, out Client state) ? state.Queued.Count + (state.Length != 0 ? 1 : 0) : 0;

        public bool WasSent(ulong client, long chunk) => _clients.TryGetValue(client, out Client state) && state.Sent.ContainsKey(chunk);

        public void AddClient(ulong client)
        {
            if (_clients.ContainsKey(client)) return;
            _clients.Add(client, new Client());
            _order.Add(client);
        }

        public void RemoveClient(ulong client)
        {
            if (!_clients.TryGetValue(client, out var state)) return;
            _clients.Remove(client);
            state.Writer.Dispose();
            _order.Remove(client);
            if (_cursor >= _order.Count) _cursor = 0;
        }

        public void Clear()
        {
            foreach (var client in _clients.Values) client.Writer.Dispose();
            _clients.Clear();
            _order.Clear();
            _revision = 0;
            _cursor = 0;
        }

        public void Request(ulong client, long chunk)
        {
            if (!_clients.TryGetValue(client, out Client state)) return;
            state.Sent.Remove(chunk);
            Enqueue(state, chunk);
        }

        public void Cancel(ulong client, long chunk)
        {
            if (!_clients.TryGetValue(client, out Client state)) return;
            state.Sent.Remove(chunk);
            if (!state.Queued.Remove(chunk) || state.Pending.Count <= 2 * state.Queued.Count) return;

            // Bound cancelled entries even when the sender is stalled. Keep the first
            // position of each live key, as Begin would after a cancel and resubscribe.
            for (int i = state.Pending.Count; i > 0; i--)
            {
                long key = state.Pending.Dequeue();
                if (state.Queued.Remove(key)) state.Pending.Enqueue(key);
            }
            foreach (long key in state.Pending) state.Queued.Add(key);
        }

        public void ChunkUnloaded(long chunk)
        {
            for (int i = 0; i < _order.Count; i++) _clients[_order[i]].Sent.Remove(chunk);
        }

        public int Scan(ulong client, Dictionary<long, ulong> subscriptions)
        {
            if (!_clients.TryGetValue(client, out Client state)) return 0;
            int queued = 0;
            foreach (var item in subscriptions)
            {
                // Begin loads the latest version when the queued request is served.
                if (state.Queued.Count != 0 && state.Queued.Contains(item.Key)) continue;
                ChunkData chunk = _lookup(item.Key);
                if (chunk == null) continue;
                if (state.Sent.TryGetValue(item.Key, out Sent sent) && sent.Version == chunk.Version) continue;
                if (Enqueue(state, item.Key)) queued++;
            }
            return queued;
        }

        public int Pump(int budgetBytes, byte[] packet, Action<ulong, byte[], int> send)
        {
            int count = _order.Count;
            if (count == 0) return 0;
            int spent = 0;
            bool progress = true;
            while (progress && spent + PacketSize <= budgetBytes)
            {
                progress = false;
                for (int k = 0; k < count && spent + PacketSize <= budgetBytes; k++)
                {
                    ulong client = _order[(_cursor + k) % count];
                    int length = BuildPacket(client, packet);
                    if (length == 0) continue;
                    send(client, packet, length);
                    spent += length;
                    progress = true;
                }
            }
            _cursor = (_cursor + 1) % count;
            return spent;
        }

        public int BuildPacket(ulong client, byte[] packet)
        {
            if (!_clients.TryGetValue(client, out Client state)) return 0;
            while (true)
            {
                Begin(client, state);
                if (state.Length == 0) return 0;
                if (_token(client, state.Chunk) == state.Token) break;
                state.Length = 0;
            }

            int count = Math.Min(PacketSize - HeaderSize, state.Length - state.Offset);
            BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(0, 8), state.Chunk);
            BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(8, 8), state.Revision);
            BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(16, 8), state.Token);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(24, 4), state.Length);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(28, 4), state.Offset);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(32, 4), count);
            Buffer.BlockCopy(state.Payload.GetBuffer(), state.Offset, packet, HeaderSize, count);
            state.Offset += count;
            if (state.Offset == state.Length) state.Length = 0;
            return HeaderSize + count;
        }

        private static bool Enqueue(Client state, long chunk)
        {
            if (!state.Queued.Add(chunk)) return false;
            state.Pending.Enqueue(chunk);
            return true;
        }

        private void Begin(ulong client, Client state)
        {
            while (state.Length == 0 && state.Pending.Count > 0)
            {
                long key = state.Pending.Dequeue();
                if (!state.Queued.Remove(key)) continue;
                ulong token = _token(client, key);
                if (token == 0) continue;
                ChunkData chunk = _load(key);
                if (chunk == null) continue;
                bool heights = !state.Sent.TryGetValue(key, out Sent previous) || previous.HeightVersion != chunk.HeightVersion;
                state.Payload.SetLength(0);
                ChunkSnapshotCodec.Write(state.Writer, chunk, heights);
                state.Length = (int)state.Payload.Length;
                state.Sent[key] = new Sent { Version = chunk.Version, HeightVersion = chunk.HeightVersion };
                state.Chunk = key;
                state.Token = token;
                state.Revision = ++_revision;
                state.Offset = 0;
            }
        }
    }
}
