using System;
using UnityEngine;
using Unity.Mathematics;
using Unity.Netcode;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // The player's deals. The client sends intent and reads lists; money moves only on the server.
    public partial class PlayerController
    {
        private readonly DealPacket dealPacket = new();
        private int watchedTab = -1;
        private byte[] sentDeals;
        private double nextDealTime;

        public bool RequestDeal(in DealRequest request)
        {
            if (!IsSpawned || !IsOwner) return false;
            DealServerRpc((byte)request.Verb, request.Target, request.Subject, request.Value, request.X, request.Z, request.Seconds, request.Amount);
            return true;
        }

        // Asks for the list of one tab; keep sends it again whenever it changes. Below zero stops.
        public bool RequestDealView(int tab, bool keep)
        {
            if (!IsSpawned || !IsOwner) return false;
            DealViewServerRpc(tab, keep);
            return true;
        }

        [ServerRpc]
        private void DealServerRpc(byte verb, int target, int subject, float value, float x, float z, float seconds, long amount)
        {
            DealResult result = DealResult.NotReady;
            int id = 0;
            long sum = 0;
            if (ProfileAuthorityReady)
            {
                var request = new DealRequest
                {
                    Verb = (DealVerb)verb, Target = target, Subject = subject, Value = value, X = x, Z = z, Seconds = seconds, Amount = amount,
                };
                result = TryConsumeMarket() ? TryDeal(in request, out id, out sum) : DealResult.Busy;
            }
            DealResultClientRpc(verb, (byte)result, id, sum, OwnerTarget());
        }

        private DealResult TryDeal(in DealRequest request, out int id, out long amount)
        {
            id = 0;
            amount = 0;
            if (request.Verb >= DealVerb.Count) return DealResult.BadRequest;
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return DealResult.Dead;
            PlayerBody body = player.Body;
            if (body == null || !body.HasVitals) return DealResult.NotReady;
            if (body.IsDead) return DealResult.Dead;
            if ((!moneyJoined && !TryJoinEconomy()) || !ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
                return DealResult.NotReady;

            if (request.Verb == DealVerb.RaidCaravan)
            {
                id = request.Target;
                // A bite of a caravan is a meal: it spends the eating budget and trains what eating trains.
                if (!TryConsumeEat()) return DealResult.Busy;
                DealResult raid = player.RaidCaravan(economy.Caravans, MoneyAccount, request.Target);
                if (raid == DealResult.Ok) skillGraph?.Award(EntityAction.Eat, SimulationClock.Time);
                return raid;
            }

            return DealDesk.Submit(economy, colonies, Actor(body), in request, SimulationClock.TimeD, out id, out amount);
        }

        private DealActor Actor(PlayerBody body)
        {
            Vector3 self = transform.position;
            int colony = body != null && body.Colony != null && !body.Colony.IsWild ? body.Colony.ColonyId : 0;
            return new DealActor(MoneyAccount, new float2(self.x, self.z), colony);
        }

        [ClientRpc]
        private void DealResultClientRpc(byte verb, byte result, int id, long amount, ClientRpcParams rpcParams = default)
        {
            if (IsOwner) entityEventBus?.Invoke(playerEntity, new DealResultEvent { Verb = verb, Result = result, Id = id, Amount = amount });
        }

        [ServerRpc]
        private void DealViewServerRpc(int tab, bool keep)
        {
            if (tab < 0 || tab >= (int)DealTab.Count)
            {
                watchedTab = -1;
                return;
            }
            if (!ProfileAuthorityReady || !TryConsumeMarket()) return;
            if (!moneyJoined && !TryJoinEconomy()) return;

            sentDeals = null;
            SendDeals((DealTab)tab);
            watchedTab = keep ? tab : -1;
        }

        // The open tab is sent again only when its list changed.
        private void TickDealView()
        {
            if (watchedTab < 0 || Time.unscaledTimeAsDouble < nextDealTime) return;
            SendDeals((DealTab)watchedTab);
        }

        private void SendDeals(DealTab tab)
        {
            nextDealTime = Time.unscaledTimeAsDouble + marketViewSeconds;
            if (playerEntity is not PlayerEntity player || player.IsDisposed ||
                !ServiceLocator.Services.TryGet(out ColonyRegistry colonies)) return;

            DealDesk.Build(dealPacket, tab, economy, colonies, Actor(player.Body), SimulationClock.TimeD);
            byte[] data = dealPacket.Encode();
            if (sentDeals != null && data.AsSpan().SequenceEqual(sentDeals)) return;
            sentDeals = data;
            DealViewClientRpc(data, OwnerTarget());
        }

        [ClientRpc]
        private void DealViewClientRpc(byte[] data, ClientRpcParams rpcParams = default)
        {
            if (IsOwner && DealPacket.TryDecode(data, out DealPacket packet))
                entityEventBus?.Invoke(playerEntity, new DealViewEvent { Packet = packet });
        }
    }
}
