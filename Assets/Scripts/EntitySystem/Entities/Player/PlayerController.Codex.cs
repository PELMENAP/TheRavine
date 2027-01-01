using System;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;
using TheRavine.Base;
using TheRavine.EntitySystem.AI.Codex;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        [SerializeField, Min(0.5f)] private float codexReadSeconds = 1f;
        [SerializeField, Min(1f)] private float codexExpirySeconds = 4f;
        private RateBudget codexReads;
        private CodexReading reading;
        private readonly CodexSession codexSession = new();
        private double nextRead, validUntil;

        internal bool LawsPending => codexSession.Pending;
        internal long LawsMoney => IsOwner && IsSpawned ? netMoney.Value : -1;

        internal void WatchCodex(bool open)
        {
            codexSession.Watch(open);
            reading = null;
            nextRead = validUntil = 0;
        }

        internal CodexReading ReadCodex()
        {
            if (!codexSession.Open || !IsSpawned || !IsOwner) return null;
            if (IsServer) return ProfileAuthorityReady ? ReadForOwner() : null;
            double now = Time.unscaledTimeAsDouble;
            if (now >= nextRead)
            {
                nextRead = now + codexReadSeconds;
                CodexReadServerRpc(codexSession.Opening);
            }
            return now < validUntil ? reading : null;
        }

        private CodexReading ReadForOwner()
        {
            if (!SimulationRules.IsBound || !ServiceLocator.Services.TryGet(out WorldCodexService service)) return null;
            var rules = SimulationRules.Active;
            int colony = CodexAuthor.None;
            if (rules.EconomyEnabled && ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
            {
                var p = transform.position;
                var host = SiteServices.HostAt(colonies, null, new float2(p.x, p.z));
                if (host?.Nest != null) colony = CodexAuthor.ForColony(host.ColonyId);
            }
            return CodexReading.Read(service, rules, colony);
        }

        [ServerRpc]
        private void CodexReadServerRpc(uint session)
        {
            if (!ProfileAuthorityReady || !codexReads.TryConsume(Time.unscaledTimeAsDouble, 1f / codexReadSeconds, 1f)) return;
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return;
            var snapshot = ReadForOwner();
            if (snapshot != null) CodexReadClientRpc(session, snapshot.Encode(), OwnerTarget());
        }

        [ClientRpc]
        private void CodexReadClientRpc(uint session, byte[] packet, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || !codexSession.Accepts(session)) return;
            reading = CodexReading.Decode(packet);
            validUntil = Time.unscaledTimeAsDouble + codexExpirySeconds;
        }

        // Keep the receipt on the owner across window close/reopen. Terminal requests have serial zero.
        internal bool RequestLawPayment(LobbyAction action, int target, float[] delta, float energy, long offer, int colony)
        {
            if (!IsOwner || !IsSpawned || LawsPending || !CodexAuthor.IsColony(colony)) return false;
            uint serial = codexSession.Begin(action);
            if (serial == 0) return false;
            LobbyServerRpc((byte)action, target, delta ?? Array.Empty<float>(), energy, offer, colony, serial);
            return true;
        }

        internal bool TakeLawResult(out LobbyResultEvent result) => codexSession.Take(out result);

        private void ClearCodexSession()
        {
            codexSession.Disconnect();
            reading = null;
            codexReads = default;
        }
    }
}
