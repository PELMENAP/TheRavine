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

        public bool RequestEat(int objectId)
        {
            if (!IsSpawned || !IsOwner) return false;
            ReadOnlySpan<int> ids = stackalloc int[] { objectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            if (!ReserveStock(ids, one)) return false;
            EatRequestServerRpc(objectId);
            return true;
        }

        // Food in the hand first, then what is at hand; both are one act of the body.
        private void QueueEat()
        {
            if (humanMind == null) return;
            if (HoldsFood(out int objectId)) RequestEat(objectId);
            else humanMind.QueueAct(CreatureAct.Eat);
        }

        private static bool HoldsFood(out int objectId)
        {
            objectId = -1;
            if (!ServiceLocator.Services.TryGet(out IPlacementSource placement) || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return false;
            objectId = placement.ActivePlaceableObjectId;
            return objectId >= 0 && PlayerEating.IsEdible(objects.GetInfo(objectId));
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
        private void EatRequestServerRpc(int objectId)
        {
            EatResult result = EatResult.NotReady;
            ItemQuality quality = ItemQuality.Sound;
            if ((uint)objectId <= ushort.MaxValue && ProfileAuthorityReady && TryConsumeEat())
                result = TryEat(objectId, out quality);
            EatResultClientRpc(objectId, (byte)result, quality.Flaw, quality.Defect, OwnerTarget());
        }

        private EatResult TryEat(int objectId, out ItemQuality quality)
        {
            quality = ItemQuality.Sound;
            if (playerEntity is not PlayerEntity player || !ServiceLocator.Services.TryGet(out ObjectSystem objects))
                return EatResult.NotReady;

            ObjectInfo info = objects.GetInfo(objectId);
            ServerStock?.TryWorst(info?.InventoryItemInfo?.id, out quality);
            EatResult result = player.TryEat(info, UsesLedger ? ledger : null, quality, Roll());
            if (result == EatResult.Ok) skillGraph?.Award(EntityAction.Eat, SimulationClock.Time);
            else refusedEdits++;
            return result;
        }

        [ClientRpc]
        private void EatResultClientRpc(int objectId, byte result, byte flaw, byte defect, ClientRpcParams rpcParams = default)
        {
            if (result == (byte)EatResult.Ok) WorldContactAudio.SubmitAct(SoundCue.Eat, transform.position);
            entityEventBus?.Invoke(playerEntity, new EatResultEvent { ObjectId = objectId, Result = result, Flaw = flaw, Defect = defect });
        }
    }
}
