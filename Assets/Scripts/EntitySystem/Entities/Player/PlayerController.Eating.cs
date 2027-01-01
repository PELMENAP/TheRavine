using System;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;
using TheRavine.ObjectControl;
using TheRavine.SFX.Audio;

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

        public bool RequestEat(int objectId, int sourceSlot, ItemQuality quality)
        {
            if (!IsSpawned || !IsOwner) return false;
            ReadOnlySpan<int> ids = stackalloc int[] { objectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            if (!ReserveStock(ids, one)) return false;
            EatRequestServerRpc(objectId, sourceSlot, quality.Flaw, quality.Defect);
            return true;
        }

        // Food in the hand first, then what is at hand; both are one act of the body.
        private void QueueEat()
        {
            if (humanMind == null) return;
            if (ServiceLocator.Services.TryGet(out IPlacementSource hand))
            {
                int food = hand.ActiveFoodObjectId;
                if (food >= 0)
                {
                    RequestEat(food, hand.ActiveSlotIndex, hand.ActiveHeldQuality);
                    return;
                }
            }
            humanMind.QueueAct(CreatureAct.Eat);
        }

        public bool RequestForage()
        {
            if (!IsSpawned || !IsOwner) return false;
            ForageRequestServerRpc();
            return true;
        }

        [ServerRpc]
        private void ForageRequestServerRpc()
        {
            if (!ProfileAuthorityReady || !TryConsumeEat()) return;
            ForageResult result = playerEntity is PlayerEntity player ? player.TryForage() : ForageResult.NotReady;
            if (PlayerForaging.Fed(result)) skillGraph?.Award(EntityAction.Eat, SimulationClock.Time);
            ForageResultClientRpc((byte)result, OwnerTarget());
        }

        [ClientRpc]
        private void ForageResultClientRpc(byte result, ClientRpcParams rpcParams = default)
        {
            if (result == (byte)ForageResult.Hunted) WorldContactAudio.SubmitAct(SoundCue.Attack, transform.position, 0.5f);
            if (PlayerForaging.Fed((ForageResult)result)) WorldContactAudio.SubmitAct(SoundCue.Eat, transform.position);
            entityEventBus?.Invoke(playerEntity, new ForageResultEvent { Result = result });
        }

        [ServerRpc]
        private void EatRequestServerRpc(int objectId, int sourceSlot, byte flaw, byte defect)
        {
            EatResult result = EatResult.NotReady;
            if (ProfileAuthorityReady && TryConsumeEat() && (uint)objectId <= ushort.MaxValue &&
                sourceSlot >= 0 && ItemQuality.IsValid(flaw, defect))
                result = TryEat(objectId, new ItemQuality(flaw, defect));
            EatResultClientRpc(objectId, sourceSlot, (byte)result, flaw, defect, OwnerTarget());
        }

        private EatResult TryEat(int objectId, ItemQuality quality)
        {
            if (playerEntity is not PlayerEntity player || !ServiceLocator.Services.TryGet(out ObjectSystem objects))
                return EatResult.NotReady;

            ObjectInfo info = objects.GetInfo(objectId);
            if (!PlayerEating.IsEdible(info)) return EatResult.NotFood;
            if (ServerStock == null || ServerStock.CountOf(info.InventoryItemInfo.id, quality) < 1)
                return EatResult.NoStock;
            Vector3 self = transform.position;
            ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);
            ServiceLocator.Services.TryGet(out EnergyLedger energyLedger);
            ServiceLocator.Services.TryGet(out Virology.InfectionService infection);
            EatResult result = player.TryEatCarried(info, UsesLedger ? ledger : null, carriedFood, new Unity.Mathematics.float2(self.x, self.z),
                foodIndex, energyLedger, infection, quality, Roll());
            if (result == EatResult.Ok) skillGraph?.Award(EntityAction.Eat, SimulationClock.Time);
            else refusedEdits++;
            return result;
        }

        [ClientRpc]
        private void EatResultClientRpc(int objectId, int sourceSlot, byte result, byte flaw, byte defect, ClientRpcParams rpcParams = default)
        {
            if (result == (byte)EatResult.Ok) WorldContactAudio.SubmitAct(SoundCue.Eat, transform.position);
            entityEventBus?.Invoke(playerEntity, new EatResultEvent { ObjectId = objectId, SourceSlot = sourceSlot, Result = result, Flaw = flaw, Defect = defect });
        }
    }
}
