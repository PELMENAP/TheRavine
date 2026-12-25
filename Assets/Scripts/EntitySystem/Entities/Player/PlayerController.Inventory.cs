using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Unity.Mathematics;
using Unity.Collections;
using System.Buffers.Binary;
using Unity.Netcode;
using Cysharp.Threading.Tasks;
using R3;

using System;

using TheRavine.Extensions;
using TheRavine.Base;
using TheRavine.Events;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.ViewControl;
using TheRavine.Inventory;
using TMPro;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        public ulong RequestInventoryLayout(SerializableInventorySlot[] slots)
        {
            if (!IsOwner || IsServer || !IsSpawned || slots == null || slots.Length > PlayerProfileStore.MaxSlots) return 0;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] == null || System.Text.Encoding.UTF8.GetByteCount(slots[i].title ?? string.Empty) > PlayerProfileStore.MaxIdBytes) return 0;
            ulong sequence = ++nextLayoutSequence;
            if (sequence == 0) sequence = ++nextLayoutSequence;
            InventoryLayoutBeginServerRpc(sequence, slots.Length);
            for (int i = 0; i < slots.Length; i++)
                InventoryLayoutSlotServerRpc(sequence, i, slots[i].isEmpty, slots[i].amount, slots[i].flaw, slots[i].defect,
                    new FixedString512Bytes(slots[i].title ?? string.Empty));
            InventoryLayoutCommitServerRpc(sequence);
            return sequence;
        }

        public bool IsInventoryLayoutAcknowledged(ulong sequence) => sequence != 0 && acknowledgedLayoutSequence >= sequence;

        [ServerRpc]
        private void InventoryLayoutBeginServerRpc(ulong sequence, int count)
        {
            pendingLayout = null;
            pendingLayoutReceived = null;
            if (!ProfileAuthorityReady || !UsesLedger || sequence == 0 || count < 0 || count > PlayerProfileStore.MaxSlots ||
                !layoutBudget.TryConsume(Time.unscaledTimeAsDouble, layoutRate, layoutBurst) ||
                !ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules) || rules.SlotKinds.Length != count) return;
            pendingLayoutSequence = sequence;
            pendingLayout = new SerializableInventorySlot[count];
            pendingLayoutReceived = new bool[count];
            pendingLayoutRemaining = count;
        }

        [ServerRpc]
        private void InventoryLayoutSlotServerRpc(ulong sequence, int index, bool empty, int amount, byte flaw, byte defect, FixedString512Bytes title)
        {
            if (!ProfileAuthorityReady || pendingLayout == null || sequence != pendingLayoutSequence ||
                (uint)index >= (uint)pendingLayout.Length || pendingLayoutReceived[index] || title.Length > PlayerProfileStore.MaxIdBytes ||
                amount < 0 || !ItemQuality.IsValid(flaw, defect) || (empty ? amount != 0 || flaw != 0 : amount == 0 || title.Length == 0)) return;
            pendingLayoutReceived[index] = true;
            pendingLayout[index] = new SerializableInventorySlot
            {
                isEmpty = empty, title = title.ToString(), amount = amount, flaw = flaw, defect = defect
            };
            pendingLayoutRemaining--;
        }

        [ServerRpc]
        private void InventoryLayoutCommitServerRpc(ulong sequence)
        {
            if (!ProfileAuthorityReady || pendingLayout == null || sequence != pendingLayoutSequence || pendingLayoutRemaining != 0) return;
            if (ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules) &&
                ledger.TryUpdateLayout(pendingLayout, rules.SlotKinds, rules.FindItem, allowedCraftResult, allowedCraftAmount))
            {
                bool resultPresent = false;
                for (int i = 0; i < pendingLayout.Length; i++)
                    if (rules.SlotKinds[i] == SlotKind.CraftResult && !pendingLayout[i].isEmpty) resultPresent = true;
                if (!resultPresent) { allowedCraftResult = null; allowedCraftAmount = 0; }
                InventoryLayoutAcceptedClientRpc(sequence, OwnerTarget());
            }
            pendingLayout = null;
            pendingLayoutReceived = null;
        }

        [ClientRpc]
        private void InventoryLayoutAcceptedClientRpc(ulong sequence, ClientRpcParams rpcParams = default)
        {
            if (IsOwner && !IsServer && sequence > acknowledgedLayoutSequence) acknowledgedLayoutSequence = sequence;
        }

        private bool UsesLedger => IsServer && !IsOwner;

        // What the server reads the qualities of a player's things from: the ledger of a remote one, the inventory of the host itself.
        private IItemStock ServerStock =>
            UsesLedger ? ledger : ServiceLocator.Services.TryGet(out EventDrivenInventoryProxy own) ? own : null;

        // The parts are held back until the answer comes; it says what of them is gone.
        public bool RequestCraft(in CraftMix request, CraftAmbient ambient)
        {
            if (!IsSpawned || !IsOwner) return false;
            ref readonly var r = ref SimulationRules.Frame;
            if (!request.TryNormalise(r.CraftMinUnits, r.CraftMaxUnitsPerPart, out CraftMix mix)) return false;

            Span<int> ids = stackalloc int[CraftMix.MaxParts];
            Span<int> counts = stackalloc int[CraftMix.MaxParts];
            for (int i = 0; i < mix.Count; i++)
            {
                ids[i] = mix.IdAt(i);
                counts[i] = mix.UnitsAt(i);
            }
            if (!ReserveStock(ids[..mix.Count], counts[..mix.Count], true)) return false;
            CraftRequestServerRpc(mix, (byte)ambient);
            return true;
        }

        [ServerRpc]
        private void CraftRequestServerRpc(CraftMix mix, byte ambient)
        {
            CraftMix returned = default;
            CraftOutcome outcome = !ProfileAuthorityReady ? CraftOutcome.Refuse(CraftRefusal.NotReady)
                : !TryConsumeCraft() ? CraftOutcome.Refuse(CraftRefusal.Busy)
                : ServerCraft(in mix, ambient, out returned);
            if (outcome.Refused) refusedEdits++;
            CraftResultClientRpc(mix, returned, outcome, OwnerTarget());
        }

        private CraftOutcome ServerCraft(in CraftMix mix, byte ambient, out CraftMix returned)
        {
            returned = default;
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return CraftOutcome.Refuse(CraftRefusal.Dead);
            IItemStock stock = ServerStock;
            if (stock == null || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return CraftOutcome.Refuse(CraftRefusal.NotReady);
            ServiceLocator.Services.TryGet(out WarmthField warmth);

            Vector3 self = transform.position;
            var at = new float2(self.x, self.z);
            var place = new CraftPlace
            {
                Ambient = (CraftAmbient)ambient,
                Warmth = warmth != null ? warmth.Read(warmth.Index(at)) : 0f,
                Winter = SeasonClock.WinterApproach(SimulationClock.Time),
            };
            CraftOutcome outcome = PlayerCraft.Try(player.Body, stock, UsesLedger ? ledger : null, objects.infoRegistry, CraftCatalog.For(objects.infoRegistry),
                in mix, in place, Time.unscaledTimeAsDouble, craftTimeTolerance, ref craftReadyTime, Roll, in SimulationRules.Frame,
                out returned, out float lostFood);
            if (lostFood > 0f && ServiceLocator.Services.TryGet(out ChunkFoodIndex food))
            {
                ServiceLocator.Services.TryGet(out EnergyLedger energy);
                PlayerCraft.ReturnFood(food, energy, at, lostFood);
            }
            return outcome;
        }

        [ClientRpc]
        private void CraftResultClientRpc(CraftMix mix, CraftMix returned, CraftOutcome outcome, ClientRpcParams rpcParams = default)
        {
            if (IsOwner) entityEventBus?.Invoke(playerEntity, new CraftResultEvent { Mix = mix, Returned = returned, Outcome = outcome });
        }
    }
}
