using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

// Sends each client the immutable transit contract (once per revision) and the trolleybus carriages
// within transitSnapshotRadius of its server-side body position, paged into MTU-safe packets.
// The server's local view is fed directly without going through transport.
public sealed class TransitSnapshotStream
{
    private readonly byte[] _buffer = new byte[TransitSnapshotCodec.MaxMessageSize];
    private readonly byte[] _networkBuffer = new byte[TransitSnapshotCodec.MaxNetworkSize];
    private readonly Dictionary<ulong, int> _sentRevision = new();
    private double _nextTime;

    public void Tick(double now, TransitService transit, TransitViews local, float interval, float radius)
    {
        if (transit == null) return;
        NetworkManager network = NetworkManager.Singleton;
        bool listening = network != null && network.IsListening;

        if (listening && network.IsServer)
            SendContracts(network, transit);

        interval = math.max(interval, 0.02f);
        if (now < _nextTime) return;
        _nextTime = now + interval;
        if (!transit.HasLoop || transit.CarriageCount == 0) return;

        int ttlMs = (int)math.ceil(math.max(interval * 4f, 1f) * 1000f);
        float r2 = radius * radius;

        if (local != null)
        {
            float3 own = default;
            bool centered = listening && AgentSnapshotStream.TryGetCenter(network, network.LocalClientId, out own);
            int cursor = 0;
            while (cursor < transit.CarriageCount)
            {
                int length = WriteBatch(transit, ref cursor, centered, centered ? own.xz : default, r2, ttlMs, out int count);
                if (count > 0) local.Apply(_buffer, length, now);
            }
        }
        if (!listening || !network.IsServer) return;

        IReadOnlyList<ulong> ids = network.ConnectedClientsIds;
        for (int c = 0; c < ids.Count; c++)
        {
            ulong clientId = ids[c];
            if (clientId == NetworkManager.ServerClientId || !AgentSnapshotStream.TryGetCenter(network, clientId, out float3 center)) continue;

            int cursor = 0;
            while (cursor < transit.CarriageCount)
            {
                int length = WriteBatch(transit, ref cursor, true, center.xz, r2, ttlMs, out int count);
                if (count == 0) continue;
                using var writer = new FastBufferWriter(length, Allocator.Temp);
                writer.WriteBytesSafe(_buffer, length);
                network.CustomMessagingManager.SendNamedMessage(TransitSnapshotCodec.MessageName, clientId, writer,
                    NetworkDelivery.UnreliableSequenced);
            }
        }
    }

    private void SendContracts(NetworkManager network, TransitService transit)
    {
        int revision = transit.ContractRevision;
        IReadOnlyList<ulong> ids = network.ConnectedClientsIds;
        for (int c = 0; c < ids.Count; c++)
        {
            ulong clientId = ids[c];
            if (clientId == NetworkManager.ServerClientId) continue;
            if (_sentRevision.TryGetValue(clientId, out int sent) && sent == revision) continue;

            int length = TransitSnapshotCodec.WriteNetwork(_networkBuffer, transit.Network, revision, transit.Seeded);
            using var writer = new FastBufferWriter(length, Allocator.Temp);
            writer.WriteBytesSafe(_networkBuffer, length);
            network.CustomMessagingManager.SendNamedMessage(TransitSnapshotCodec.NetworkMessageName, clientId, writer,
                NetworkDelivery.ReliableFragmentedSequenced);
            _sentRevision[clientId] = revision;
        }
    }

    private int WriteBatch(TransitService transit, ref int cursor, bool centered, float2 center, float r2, int ttlMs, out int count)
    {
        count = 0;
        TransitNetwork network = transit.Network;
        int total = transit.CarriageCount;
        while (cursor < total && count < TransitSnapshotCodec.MaxEntries)
        {
            TransitService.Carriage c = transit.GetCarriage(cursor++);
            if (centered)
            {
                Vector3 pos = network.EvaluateSpan(c.SpanIndex, c.U);
                if (math.distancesq(new float2(pos.x, pos.z), center) > r2) continue;
            }
            TransitSnapshotCodec.WriteEntry(_buffer, count++, new TransitSnapshotCodec.Entry
            {
                Id = c.Id,
                SpanIndex = c.SpanIndex,
                U = c.U,
                Dwell = c.IsDwelling,
                PassengerCount = (byte)math.clamp(c.PassengerCount, 0, TransitSnapshotCodec.MaxSlotCount),
                CargoCount = (byte)math.clamp(c.CargoCount, 0, TransitSnapshotCodec.MaxSlotCount),
            });
        }
        TransitSnapshotCodec.WriteHeader(_buffer, count, ttlMs);
        return TransitSnapshotCodec.HeaderSize + count * TransitSnapshotCodec.EntrySize;
    }
}
