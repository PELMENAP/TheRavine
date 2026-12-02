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
                InventoryLayoutSlotServerRpc(sequence, i, slots[i].isEmpty, slots[i].amount, new FixedString512Bytes(slots[i].title ?? string.Empty));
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
        private void InventoryLayoutSlotServerRpc(ulong sequence, int index, bool empty, int amount, FixedString512Bytes title)
        {
            if (!ProfileAuthorityReady || pendingLayout == null || sequence != pendingLayoutSequence ||
                (uint)index >= (uint)pendingLayout.Length || pendingLayoutReceived[index] || title.Length > PlayerProfileStore.MaxIdBytes ||
                amount < 0 || (empty ? amount != 0 : amount == 0 || title.Length == 0)) return;
            pendingLayoutReceived[index] = true;
            pendingLayout[index] = new SerializableInventorySlot { isEmpty = empty, title = title.ToString(), amount = amount };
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

        public bool RequestCraft(int recipeIndex)
        {
            if (!IsSpawned || !IsOwner || IsServer || recipeIndex < 0) return false;
            CraftRequestServerRpc(recipeIndex);
            return true;
        }

        private bool UsesLedger => IsServer && !IsOwner;

        [ServerRpc]
        private void CraftRequestServerRpc(int recipeIndex)
        {
            if (!ProfileAuthorityReady || !UsesLedger || !TryConsumeCraft()) return;
            if (!CraftModel.Shared.TryGet(recipeIndex, out CraftRecipe recipe)) return;

            double now = Time.unscaledTimeAsDouble;
            if (now < craftReadyTime) return;
            if (!ledger.TryCraft(recipe)) return;
            allowedCraftResult = recipe.Result.id;
            allowedCraftAmount = recipe.ResultCount;

            craftReadyTime = now + math.max(0f, recipe.TimeToComplete) * craftTimeTolerance;
        }

    }
}
