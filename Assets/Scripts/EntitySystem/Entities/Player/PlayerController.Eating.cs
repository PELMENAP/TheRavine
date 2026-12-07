using System;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        private RateBudget eatBudget;
        [SerializeField] private float eatRate = 1f, eatBurst = 2f;

        private bool TryConsumeEat()
        {
            if (eatBudget.TryConsume(Time.unscaledTimeAsDouble, eatRate, eatBurst)) return true;

            refusedEdits++;
            return false;
        }

        public bool RequestEat(int objectId)
        {
            if (!IsSpawned || !IsOwner) return false;
            ReadOnlySpan<int> ids = stackalloc int[] { objectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            if (!ReserveStock(ids, one)) return false;
            EatRequestServerRpc(objectId);
            return true;
        }

        [ServerRpc]
        private void EatRequestServerRpc(int objectId)
        {
            EatResult result = EatResult.NotReady;
            if ((uint)objectId <= ushort.MaxValue && ProfileAuthorityReady && TryConsumeEat())
                result = TryEat(objectId);
            EatResultClientRpc(objectId, (byte)result, OwnerTarget());
        }

        private EatResult TryEat(int objectId)
        {
            if (playerEntity is not PlayerEntity player || !ServiceLocator.Services.TryGet(out ObjectSystem objects))
                return EatResult.NotReady;

            EatResult result = player.TryEat(objects.GetInfo(objectId), UsesLedger ? ledger : null);
            if (result == EatResult.Ok) skillGraph?.Award(EntityAction.Eat, SimulationClock.Time);
            else refusedEdits++;
            return result;
        }

        [ClientRpc]
        private void EatResultClientRpc(int objectId, byte result, ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new EatResultEvent { ObjectId = objectId, Result = result });
        }
    }
}
