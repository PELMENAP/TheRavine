using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;

// Sends every client the caravans near its body; the server's own screen is fed directly.
public sealed class CaravanSnapshotStream
{
    // Caravans and peddlers count their ids apart.
    private const int PeddlerIds = 1 << 30;
    private readonly byte[] _buffer = new byte[CaravanSnapshotCodec.MaxMessageSize];
    private double _nextTime;

    public void Tick(double now, CaravanTrade trade, PeddlerTrade peddlers, CaravanViews local, float interval, float radius, ColonyRegistry colonies)
    {
        interval = math.max(interval, 0.02f);
        if (now < _nextTime) return;
        _nextTime = now + interval;
        if (trade.Count + peddlers.Count == 0) return;

        // A few missed messages do not blink the view.
        int ttlMs = (int)math.ceil(math.max(interval * 4f, 1f) * 1000f);
        float r2 = radius * radius;
        NetworkManager network = NetworkManager.Singleton;
        bool listening = network != null && network.IsListening;

        if (local != null)
        {
            float3 own = default;
            bool centered = listening && AgentSnapshotStream.TryGetCenter(network, network.LocalClientId, out own);
            int length = Write(trade, peddlers, colonies, centered, centered ? own.xz : default, r2, ttlMs);
            local.Apply(_buffer, length, now);
        }
        if (!listening || !network.IsServer) return;

        IReadOnlyList<ulong> ids = network.ConnectedClientsIds;
        for (int c = 0; c < ids.Count; c++)
        {
            ulong clientId = ids[c];
            if (clientId == NetworkManager.ServerClientId || !AgentSnapshotStream.TryGetCenter(network, clientId, out float3 center)) continue;

            int length = Write(trade, peddlers, colonies, true, center.xz, r2, ttlMs);
            if (_buffer[1] == 0) continue;
            using var writer = new FastBufferWriter(length, Allocator.Temp);
            writer.WriteBytesSafe(_buffer, length);
            network.CustomMessagingManager.SendNamedMessage(CaravanSnapshotCodec.MessageName, clientId, writer,
                NetworkDelivery.UnreliableSequenced);
        }
    }

    private int Write(CaravanTrade trade, PeddlerTrade peddlers, ColonyRegistry colonies, bool centered, float2 center, float r2, int ttlMs)
    {
        int count = 0;
        for (int i = 0; i < trade.Count && count < CaravanSnapshotCodec.MaxEntries; i++)
        {
            var c = trade.At(i);
            if (centered && math.distancesq(c.Position, center) > r2) continue;
            CaravanSnapshotCodec.WriteEntry(_buffer, count++, new CaravanSnapshotCodec.Entry
            {
                Pattern = !c.SellerGone && colonies != null && colonies.TryGetById(c.Seller, out var seller) ? seller.PatternCode : (byte)0,
                Id = c.Id, Position = c.Position, Cargo = c.Cargo, Kind = c.Kind, Guards = (byte)c.GuardCount,
            });
        }
        for (int i = 0; i < peddlers.Count && count < CaravanSnapshotCodec.MaxEntries; i++)
        {
            var p = peddlers.At(i);
            if (centered && math.distancesq(p.Position, center) > r2) continue;
            CaravanSnapshotCodec.WriteEntry(_buffer, count++, new CaravanSnapshotCodec.Entry
            {
                Id = PeddlerIds + p.Id, Position = p.Position, Cargo = p.Loaded, Kind = CargoKind.Goods,
            });
        }
        CaravanSnapshotCodec.WriteHeader(_buffer, count, ttlMs);
        return CaravanSnapshotCodec.HeaderSize + count * CaravanSnapshotCodec.EntrySize;
    }
}
