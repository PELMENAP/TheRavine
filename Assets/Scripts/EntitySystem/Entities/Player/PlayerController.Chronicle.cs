using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // The chronicle of the player's line: the server keeps it, tells the owner of every new deed and, while the window is open, who would
    // carry the line on if the body died now.
    public partial class PlayerController
    {
        [SerializeField] private float chronicleViewSeconds = 1f, chronicleDistanceStep = 5f;
        private bool chronicleWatched;
        private bool chronicleSent;
        private ChronicleEvent sentChronicle;
        private double nextChronicleView;

        private LineChronicle Chronicle => (playerEntity as PlayerEntity)?.Chronicle;

        public bool RequestChronicleWatch(bool open)
        {
            if (!IsSpawned || !IsOwner) return false;
            ChronicleWatchServerRpc(open);
            return true;
        }

        [ServerRpc]
        private void ChronicleWatchServerRpc(bool open)
        {
            if (open && (!ProfileAuthorityReady || !TryConsumeMarket())) return;
            chronicleWatched = open;
            chronicleSent = false;
            nextChronicleView = 0d;
        }

        private void PublishChronicle()
        {
            LineChronicle chronicle = Chronicle;
            if (chronicle == null) return;
            while (chronicle.TryTakeFresh(out Deed deed)) DeedClientRpc((byte)deed, OwnerTarget());

            double now = Time.unscaledTimeAsDouble;
            if (!chronicleWatched || now < nextChronicleView) return;
            nextChronicleView = now + chronicleViewSeconds;

            HeirPreview heir = playerEntity is PlayerEntity player ? player.PreviewHeir() : default;
            float step = math.max(chronicleDistanceStep, 0.1f);
            var fresh = new ChronicleEvent
            {
                Deeds = chronicle.Deeds,
                Generation = chronicle.Generation,
                Descendants = heir.Descendants,
                HeirDistance = math.round(heir.Distance / step) * step,
            };
            if (chronicleSent && fresh.Same(in sentChronicle)) return;
            sentChronicle = fresh;
            chronicleSent = true;
            ChronicleClientRpc(fresh.Deeds, fresh.Generation, fresh.Descendants, fresh.HeirDistance, OwnerTarget());
        }

        [ClientRpc]
        private void DeedClientRpc(byte deed, ClientRpcParams rpcParams = default)
        {
            if (IsOwner && deed < (byte)Deed.Count) entityEventBus?.Invoke(playerEntity, new DeedEvent { Deed = deed });
        }

        [ClientRpc]
        private void ChronicleClientRpc(uint deeds, int generation, int descendants, float heirDistance, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || generation < 1 || descendants < 0 || !math.isfinite(heirDistance)) return;
            entityEventBus?.Invoke(playerEntity, new ChronicleEvent
            {
                Deeds = deeds & LineChronicle.AllDeeds, Generation = generation, Descendants = descendants, HeirDistance = heirDistance,
            });
        }
    }
}
