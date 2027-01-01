using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    // The colony needs view of the owner: the server reads the board for the body as an agent would and sends the owner the rounded reading.
    public partial class PlayerController
    {
        private ColonyNeedsReading needsReading;
        private ColonyNeedsReading needsSent;
        private bool needsSentAny;
        private double nextNeeds;

        public bool TryReadNeeds(out ColonyNeedsReading reading)
        {
            reading = needsReading;
            return IsSpawned && IsOwner && !reading.IsEmpty;
        }

        private void PublishNeeds()
        {
            double now = SimulationClock.TimeD;
            if (now < nextNeeds) return;
            nextNeeds = now + SimulationRules.Active.NeedsReplicateInterval;

            ColonyNeedsReading fresh = default;
            if (playerEntity is PlayerEntity player && !player.IsDisposed && player.IsActive.Value) fresh = ReadNeeds(player, now);
            if (IsOwner)
            {
                needsReading = fresh;
                return;
            }

            ColonyNeedsReading quantized = ColonyNeedsCodec.Quantize(in fresh);
            if (quantized.IsEmpty ? !needsSentAny : needsSentAny && ColonyNeedsCodec.Same(in quantized, in needsSent)) return;
            if (!ColonyNeedsCodec.TryEncode(in quantized, out ColonyNeedsPacket packet)) return;

            needsSent = quantized;
            needsSentAny = !quantized.IsEmpty;
            ColonyNeedsClientRpc(packet, OwnerTarget());
        }

        private ColonyNeedsReading ReadNeeds(PlayerEntity player, double now)
        {
            PlayerBody body = player.Body;
            if (body == null || !body.IsAvailable || body.Colony == null || body.Colony.IsWild) return default;

            Vector3 self = transform.position;
            bool material = false;
            if (ServiceLocator.Services.TryGet(out ObjectSystem objects))
                material = UsesLedger
                    ? BuildingWorks.AnyMaterial(new LedgerStock(ledger, objects.infoRegistry))
                    : BuildingWorks.AnyMaterial(new UnlimitedStock());
            ColonyNeedsReading.Fill(body.Colony, new float2(self.x, self.z), material, now, in SimulationRules.Frame, true, out ColonyNeedsReading reading);
            return reading;
        }

        [ClientRpc]
        private void ColonyNeedsClientRpc(ColonyNeedsPacket packet, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            if (ColonyNeedsCodec.TryDecode(in packet, out ColonyNeedsReading decoded)) needsReading = decoded;
        }
    }
}
