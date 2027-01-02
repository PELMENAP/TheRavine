using System;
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
        private RateBudget markBudget;
        [SerializeField] private float markRate = 1f, markBurst = 2f;

        private bool TryConsumeDeposit()
        {
            if (depositBudget.TryConsume(Time.unscaledTimeAsDouble, depositRate, depositBurst)) return true;

            refusedEdits++;
            return false;
        }

        internal static bool AdmitMark(ref RateBudget budget, bool authenticated, byte kind, double now, float rate, float burst)
            => authenticated && budget.TryConsume(now, rate, burst) && ColonyMarks.IsRequest(kind);

        public bool RequestMark(byte kind)
        {
            if (!IsSpawned || !IsOwner) return false;
            MarkRequestServerRpc(kind);
            return true;
        }

        public bool RequestDeposit(int objectId)
        {
            if (!IsSpawned || !IsOwner) return false;
            ReadOnlySpan<int> ids = stackalloc int[] { objectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            if (!ReserveStock(ids, one)) return false;
            DepositFuelRequestServerRpc(objectId);
            return true;
        }

        private static bool ReserveStock(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts, bool sound = false) =>
            !ServiceLocator.Services.TryGet(out IPlacementSource placement) || placement.TryReserveObjects(objectIds, counts, sound);

        private void QueueDeposit()
        {
            if (humanMind == null || !ServiceLocator.Services.TryGet(out IPlacementSource placement)) return;
            if (placement.ActivePlaceable == null)
            {
                entityEventBus?.Invoke(playerEntity, new NothingHeldEvent());
                return;
            }
            humanMind.QueueAct(CreatureAct.Deposit, 0L, placement.ActivePlaceableObjectId);
        }

        [ServerRpc]
        private void DepositFuelRequestServerRpc(int objectId)
        {
            FuelDepositResult result = FuelDepositResult.NotReady;
            ItemQuality quality = ItemQuality.Sound;
            if ((uint)objectId <= ushort.MaxValue && ProfileAuthorityReady && TryConsumeDeposit())
                result = TryDepositFuel(objectId, out quality);
            DepositFuelResultClientRpc(objectId, (byte)result, quality.Flaw, quality.Defect, OwnerTarget());
        }

        private FuelDepositResult TryDepositFuel(int objectId, out ItemQuality quality)
        {
            quality = ItemQuality.Sound;
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return FuelDepositResult.Dead;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects) || !ServiceLocator.Services.TryGet(out WarmthField warmth))
                return FuelDepositResult.NotReady;
            ServiceLocator.Services.TryGet(out EnergyLedger energy);
            ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);

            Vector3 self = transform.position;
            float2 at = new float2(self.x, self.z);
            ObjectInfo info = objects.GetInfo(objectId);
            PlayerItemLedger stock = UsesLedger ? ledger : null;
            WorldEconomy pays = moneyJoined ? economy : null;
            bool food = PlayerFuelDeposit.IsStorable(info, in SimulationRules.Frame);
            bool stone = ObjectSensor.IsStone(info);
            // The fire takes any fuel; a store takes sound units only.
            if (ServerStock is { } held && info?.InventoryItemInfo is IInventoryItemInfo item && held.TryWorst(item.id, out ItemQuality worst))
            {
                if (!stone && !food) quality = worst;
                else if (held.CountOf(item.id, ItemQuality.Sound) < 1) return FuelDepositResult.Flawed;
            }
            bool starving = food && PlayerFuelDeposit.IsStarving(player.Body, in SimulationRules.Frame);
            FuelDepositResult result = stone
                ? PlayerFuelDeposit.TryStone(player.Body, at, info, stock, SimulationRules.Active, in SimulationRules.Frame, out _)
                : food
                ? PlayerFuelDeposit.TryCarriedFood(player.Body, at, info, stock, carriedFood, foodIndex, energy, in SimulationRules.Frame, out _, pays, MoneyAccount)
                : PlayerFuelDeposit.Try(player.Body, at, info, stock, warmth, energy, in SimulationRules.Frame, out _, pays, MoneyAccount, quality);
            if (result == FuelDepositResult.Ok)
            {
                AwardPut(objectId, at);
                player.Chronicle.Note(Deed.SharedWork);
                if (starving) player.Chronicle.Note(Deed.FedTheStarving);
            }
            else refusedEdits++;
            return result;
        }

        // The rule of every creature: a thing teaches when it is put, and only when it came far enough from where it was picked up.
        private void AwardPut(int objectId, float2 at)
        {
            ref readonly var r = ref SimulationRules.Frame;
            bool moved = false;
            if (r.HandleEnabled && !handling.TryPut(objectId, at, r.HandleXpMinDistance, out moved)) return;
            if (moved)
            {
                skillGraph?.Train(SkillEvent.Handle);
                skillGraph?.Award(EntityAction.Take, SimulationClock.Time);
            }
            skillGraph?.Award(EntityAction.Put, SimulationClock.Time);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void MarkRequestServerRpc(byte kind)
        {
            bool admitted = AdmitMark(ref markBudget, ProfileAuthorityReady, kind, Time.unscaledTimeAsDouble, markRate, markBurst);
            if (!admitted) refusedEdits++;
            bool ok = admitted && TryMark(kind);
            MarkResultClientRpc(kind, ok, OwnerTarget());
        }

        private bool TryMark(byte kind)
        {
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return false;
            WarmthField warmth = null;
            if (kind != ColonyMarks.Danger) ServiceLocator.Services.TryGet(out warmth);
            Vector3 self = transform.position;
            bool ok = player.Body != null && player.Body.TryMark(kind, new float2(self.x, self.z), warmth, SimulationClock.TimeD, in SimulationRules.Frame);
            if (!ok) refusedEdits++;
            return ok;
        }

        [ClientRpc]
        private void MarkResultClientRpc(byte kind, bool ok, ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new MarkResultEvent { Kind = kind, Ok = ok });
        }

        [ClientRpc]
        private void DepositFuelResultClientRpc(int objectId, byte result, byte flaw, byte defect, ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new DepositResultEvent { ObjectId = objectId, Result = result, Flaw = flaw, Defect = defect });
        }
    }
}
