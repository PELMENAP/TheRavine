using UnityEngine;
using Unity.Mathematics;
using Unity.Netcode;

using TheRavine.Base;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        private RateBudget depositBudget;
        [SerializeField] private float depositRate = 2f, depositBurst = 4f;

        private bool TryConsumeDeposit()
        {
            if (depositBudget.TryConsume(Time.unscaledTimeAsDouble, depositRate, depositBurst)) return true;

            refusedEdits++;
            return false;
        }

        public bool RequestDeposit(int objectId)
        {
            if (!IsSpawned || !IsOwner) return false;
            DepositFuelRequestServerRpc(objectId);
            return true;
        }

        private void QueueDeposit()
        {
            if (humanMind == null || !ServiceLocator.Services.TryGet(out IPlacementSource placement) || placement.ActivePlaceable == null) return;
            humanMind.QueueAct(CreatureAct.Deposit, 0L, placement.ActivePlaceableObjectId);
        }

        [ServerRpc]
        private void DepositFuelRequestServerRpc(int objectId)
        {
            FuelDepositResult result = FuelDepositResult.NotReady;
            if ((uint)objectId <= ushort.MaxValue && ProfileAuthorityReady && TryConsumeDeposit())
                result = TryDepositFuel(objectId);
            DepositFuelResultClientRpc(objectId, (byte)result, OwnerTarget());
        }

        private FuelDepositResult TryDepositFuel(int objectId)
        {
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return FuelDepositResult.Dead;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects) || !ServiceLocator.Services.TryGet(out WarmthField warmth))
                return FuelDepositResult.NotReady;
            ServiceLocator.Services.TryGet(out EnergyLedger energy);

            Vector3 self = transform.position;
            FuelDepositResult result = PlayerFuelDeposit.Try(player.Body, new float2(self.x, self.z), objects.GetInfo(objectId),
                UsesLedger ? ledger : null, warmth, energy, in SimulationRules.Frame, out _);
            if (result == FuelDepositResult.Ok) skillGraph?.Award(EntityAction.Put, SimulationClock.Time);
            else refusedEdits++;
            return result;
        }

        [ClientRpc]
        private void DepositFuelResultClientRpc(int objectId, byte result, ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new DepositResultEvent { ObjectId = objectId, Result = result });
        }
    }
}
