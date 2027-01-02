using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Mathematics;
using Unity.Collections;
using System.Buffers.Binary;
using Unity.Netcode;
using Cysharp.Threading.Tasks;

using System;

using TheRavine.Extensions;
using TheRavine.Base;
using TheRavine.Events;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.ViewControl;
using TheRavine.Inventory;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        // What the body knows how to make now, told to its owner alone.
        private readonly NetworkVariable<ulong> netKnownRecipes = new(0UL, NetworkVariableReadPermission.Owner);
        // The hearth and the frost at the body (CraftSurroundings), read by the server.
        private readonly NetworkVariable<ushort> netSurroundings = new(0, NetworkVariableReadPermission.Owner);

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
                SyncServerEquipment(pendingLayout, rules);
                InventoryLayoutAcceptedClientRpc(sequence, OwnerTarget());
            }
            pendingLayout = null;
            pendingLayoutReceived = null;
        }

        private readonly HeldThing[] wornBuffer = new HeldThing[PlayerBody.MaxEquipmentSlots];

        internal void BindHostEquipmentBreak(PlayerBody body) => body?.BindEquipmentBreak(LoseUnit);

        private void SyncServerEquipment(SerializableInventorySlot[] slots, IInventoryLayoutRules rules)
        {
            if (playerEntity is not PlayerEntity player || player.Body == null || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return;
            int count = 0;
            SlotKind[] kinds = rules.SlotKinds;
            for (int i = 0; i < slots.Length && i < kinds.Length && count < wornBuffer.Length; i++)
            {
                SerializableInventorySlot slot = slots[i];
                if (slot == null || slot.isEmpty || !kinds[i].IsEquipment()) continue;
                IInventoryItemInfo item = rules.FindItem(slot.title);
                if (item?.prefab == null || !objects.TryGetIdByPrefab(item.prefab, out int objectId)) continue;
                ObjectInfo info = objects.GetInfo(objectId);
                if (info != null) wornBuffer[count++] = new HeldThing(info, new ItemQuality(slot.flaw, slot.defect));
            }
            player.Body.SetEquipment(new ReadOnlySpan<HeldThing>(wornBuffer, 0, count));
            player.Body.BindEquipmentBreak(LoseUnit);
            Array.Clear(wornBuffer, 0, count);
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

            Vector3 self = transform.position;
            var at = new float2(self.x, self.z);
            CraftPlace place = ReadPlace(at, (CraftAmbient)ambient);
            ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);
            ServiceLocator.Services.TryGet(out EnergyLedger energyLedger);
            CraftOutcome outcome = PlayerCraft.Try(player.Body, stock, UsesLedger ? ledger : null, objects.infoRegistry, CraftCatalog.For(objects.infoRegistry),
                in mix, in place, Time.unscaledTimeAsDouble, craftTimeTolerance, ref craftReadyTime, Roll, in SimulationRules.Frame,
                out returned, out float lostFood, carriedFood, at, foodIndex, energyLedger);
            player.NoteCraft(in outcome);
            ReturnLostFood(at, lostFood);
            return outcome;
        }

        private static CraftPlace ReadPlace(float2 at, CraftAmbient ambient)
        {
            ServiceLocator.Services.TryGet(out WarmthField warmth);
            ServiceLocator.Services.TryGet(out MapGenerator map);
            ServiceLocator.Services.TryGet(out ChunkFoodIndex food);
            return new CraftPlace
            {
                Ambient = ambient,
                Warmth = CreatureCore.ReadWarmth(warmth, map, food, at, in SimulationRules.Frame),
                Winter = SeasonClock.WinterApproach(SimulationClock.Time),
            };
        }

        private static void ReturnLostFood(float2 at, float lostFood)
        {
            if (!(lostFood > 0f) || !ServiceLocator.Services.TryGet(out ChunkFoodIndex food)) return;
            ServiceLocator.Services.TryGet(out EnergyLedger energy);
            PlayerCraft.ReturnFood(food, energy, at, lostFood);
        }

        public bool RequestTakeApart(int objectId, ItemQuality quality)
        {
            if (!IsSpawned || !IsOwner) return false;
            ReadOnlySpan<int> ids = stackalloc int[] { objectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            if (!ReserveStock(ids, one)) return false;
            TakeApartRequestServerRpc(objectId, quality.Flaw, quality.Defect);
            return true;
        }

        [ServerRpc]
        private void TakeApartRequestServerRpc(int objectId, byte flaw, byte defect)
        {
            CraftMix returned = default;
            CraftRefusal refusal = !ProfileAuthorityReady ? CraftRefusal.NotReady
                : !TryConsumeCraft() ? CraftRefusal.Busy
                : (uint)objectId > ushort.MaxValue || !ItemQuality.IsValid(flaw, defect) ? CraftRefusal.NotProduct
                : ServerTakeApart(objectId, new ItemQuality(flaw, defect), out returned);
            if (refusal != CraftRefusal.None) refusedEdits++;
            TakeApartResultClientRpc(objectId, flaw, defect, (byte)refusal, returned, OwnerTarget());
        }

        private CraftRefusal ServerTakeApart(int objectId, ItemQuality quality, out CraftMix returned)
        {
            returned = default;
            if (playerEntity is not PlayerEntity player || player.IsDisposed || !player.IsActive.Value) return CraftRefusal.Dead;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects)) return CraftRefusal.NotReady;
            CraftRefusal refusal = PlayerCraft.TakeApart(player.Body, ServerStock, UsesLedger ? ledger : null, objects.infoRegistry,
                CraftCatalog.For(objects.infoRegistry), objectId, quality, Roll, in SimulationRules.Frame, out returned, out int number, out float lostFood);
            if (refusal != CraftRefusal.None) return refusal;

            player.LearnRecipe(number);
            Vector3 self = transform.position;
            ReturnLostFood(new float2(self.x, self.z), lostFood);
            return refusal;
        }

        [ClientRpc]
        private void TakeApartResultClientRpc(int objectId, byte flaw, byte defect, byte refusal, CraftMix returned, ClientRpcParams rpcParams = default)
        {
            if (IsOwner)
                entityEventBus?.Invoke(playerEntity, new TakeApartResultEvent
                {
                    ObjectId = objectId, Quality = new ItemQuality(flaw, defect), Refusal = (CraftRefusal)refusal, Returned = returned
                });
        }

        public RecipeMemory KnownRecipes => new(netKnownRecipes.Value);

        private void PublishRecipes()
        {
            if (playerEntity is PlayerEntity player && !player.IsDisposed) netKnownRecipes.Value = player.KnownRecipes.Bits;
        }

        public CraftSurroundings Surroundings => new(netSurroundings.Value);

        private void PublishSurroundings()
        {
            double now = Time.unscaledTimeAsDouble;
            if (now < nextSurroundings) return;
            nextSurroundings = now + surroundingsInterval;

            Vector3 self = transform.position;
            CraftPlace place = ReadPlace(new float2(self.x, self.z), CraftAmbient.None);
            netSurroundings.Value = new CraftSurroundings(place.Warmth, place.Winter, in SimulationRules.Frame).Bits;
        }

        [ClientRpc]
        private void CraftResultClientRpc(CraftMix mix, CraftMix returned, CraftOutcome outcome, ClientRpcParams rpcParams = default)
        {
            if (IsOwner) entityEventBus?.Invoke(playerEntity, new CraftResultEvent { Mix = mix, Returned = returned, Outcome = outcome });
        }
    }
}
