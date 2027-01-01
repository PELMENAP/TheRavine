using UnityEngine;
using Unity.Mathematics;
using Unity.Netcode;

using System;

using TheRavine.Extensions;
using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.Inventory;
using TheRavine.SFX.Audio;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        private const int DropRing = 25;

        private float HeadOffset => characterHalfHeight;

        private void BindWorldAudio() => WorldSoundDirector.Instance?.BindBody(transform, HeadOffset);

        private void UnbindWorldAudio() => WorldSoundDirector.Instance?.UnbindBody(transform);

        private void NotifyAudioRelocated()
        {
            strideCycle.Reset();
            strideHasLast = false;
            WorldSoundDirector.Instance?.NotifyRelocated();
        }

        private float AgeSpeedMul()
            => playerEntity is PlayerEntity player && player.Body != null ? player.Body.SpeedMul(in SimulationRules.Frame) : 1f;

        public void SendMove(Vector2 direction, float speed, bool sprint) => MoveServerRpc(direction, speed, sprint);

        public bool RequestCourt()
        {
            if (!IsSpawned || !IsOwner) return false;
            CourtServerRpc();
            return true;
        }

        public byte LastCourtResult { get; private set; } = CourtGate.NoReply;
        public byte LastCourtOutcome { get; private set; } = BirthOutcome.None;

        [ServerRpc]
        private void CourtServerRpc()
        {
            if (!TryConsumeCourt()) return;
            CourtResult result = ProfileAuthorityReady && playerEntity is PlayerEntity player ? player.TryCourt() : CourtResult.NotAvailable;
            CourtResultClientRpc((byte)result, OwnerTarget());
        }

        internal void NotifyCourtOutcome(byte outcome)
        {
            if (IsServer) CourtOutcomeClientRpc(outcome, OwnerTarget());
        }

        [ClientRpc]
        private void CourtResultClientRpc(byte result, ClientRpcParams rpcParams = default)
        {
            LastCourtResult = result;
            LastCourtOutcome = BirthOutcome.None;
            entityEventBus?.Invoke(playerEntity, new CourtResultEvent { Result = result });
        }

        [ClientRpc]
        private void CourtOutcomeClientRpc(byte outcome, ClientRpcParams rpcParams = default)
        {
            LastCourtOutcome = outcome;
            entityEventBus?.Invoke(playerEntity, new CourtOutcomeEvent { Outcome = outcome });
        }

        internal void ChangeBody(bool heir, Vector3 heirPosition, DeathCause cause)
        {
            if (!IsServer) return;
            Vector3 at = transform.position;
            DropInventory(at);

            Vector3 target = heirPosition;
            if (!heir)
            {
                Vector2 point = Extension.GetRandomPointAround(spawnOrigin, 10);
                target = new Vector3(point.x, SpawnHeightY, point.y);
            }

            lunging = false;
            Relocate(target);
            ClearHeld();

            if (!IsOwner) ProfilePositionClientRpc(target, OwnerTarget());
            BodyChangedClientRpc(heir, (byte)cause, OwnerTarget());
        }

        // Without a height the body stands on the ground; over an unloaded chunk it arrives above the highest possible
        // terrain of the place and waits there for the chunk.
        public bool TeleportTo(float x, float z, float? y = null)
        {
            if (!IsServer || !math.isfinite(x) || !math.isfinite(z) || (y.HasValue && !math.isfinite(y.Value))) return false;

            float floor = float.NegativeInfinity;
            float arrival = SpawnHeightY;
            if (map != null)
            {
                if (map.TrySampleHeightBilinear(x, z, out float ground))
                {
                    floor = ground + characterHalfHeight;
                    arrival = floor;
                }
                else arrival = map.Ravine.Surface(x, z) + map.ReliefHeight + characterHalfHeight;
            }

            Relocate(new Vector3(x, math.max(y ?? arrival, floor), z));
            return true;
        }

        private void Relocate(Vector3 target)
        {
            transform.position = target;
            if (playerRigidbody != null)
            {
                playerRigidbody.position = target;
                playerRigidbody.linearVelocity = Vector3.zero;
            }
            CurrentSpeed = 0f;
            intentDirection = Vector2.zero;
            intentSpeed = 0f;
            intentSprint = false;
            brakeDirection = Vector2.zero;
            if (IsOwner) NotifyAudioRelocated();
        }

        [ClientRpc]
        private void BodyChangedClientRpc(bool heir, byte cause, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner) return;
            CancelInput();
            NotifyAudioRelocated();
            if (!IsServer && ServiceLocator.Services.TryGet(out IInventoryDrain drain)) drain.DrainAll();
            UiFocus.RequestDismiss();
            if (UiFocus.Free && playerEntity is PlayerEntity player && !player.IsDisposed && player.ControlMode != PlayerControlMode.Active)
                player.SetControlMode(PlayerControlMode.Active);
            entityEventBus?.Invoke(playerEntity, new BodyChangedEvent { Heir = heir, Cause = cause });
        }

        private void DropInventory(Vector3 at)
        {
            SerializableInventorySlot[] items;
            if (UsesLedger)
            {
                items = ledger.Capture();
                ledger.Clear();
                allowedCraftResult = null;
                allowedCraftAmount = 0;
                if (profile != null)
                {
                    profile.Inventory = Array.Empty<SerializableInventorySlot>();
                    profile.HasInventoryLayout = false;
                }
            }
            else if (IsOwner && ServiceLocator.Services.TryGet(out IInventoryDrain drain)) items = drain.DrainAll();
            else return;

            if (map == null || !ServiceLocator.Services.TryGet(out ObjectSystem objects) ||
                !ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules)) return;

            ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);
            ServiceLocator.Services.TryGet(out EnergyLedger energyLedger);
            float2 dropAt = new float2(at.x, at.z);

            int cx = Mathf.RoundToInt(at.x), cz = Mathf.RoundToInt(at.z);
            int next = 0;
            for (int i = 0; i < items.Length; i++)
            {
                var slot = items[i];
                if (slot == null || slot.isEmpty || slot.amount <= 0) continue;
                IInventoryItemInfo item = rules.FindItem(slot.title);
                if (item == null || !objects.TryGetIdByPrefab(item.prefab, out int objectId)) continue;
                ObjectInfo info = objects.GetInfo(objectId);
                if (info == null) continue;
                // The world keeps no quality: each flawed unit falls whole or in pieces.
                var quality = new ItemQuality(slot.flaw, slot.defect);
                int whole = 0;
                for (int unit = 0; unit < slot.amount; unit++)
                    if (CraftLaw.Settle(quality, Roll())) whole++;
                if (info.IsFood)
                {
                    for (int unit = 0; unit < slot.amount; unit++)
                    {
                        bool hasCarried = carriedFood.TryPop(item.id, SimulationClock.TimeD, dropAt, foodIndex, energyLedger, in SimulationRules.Frame, out PlayerCarriedFood.Entry carried);
                        if (unit >= whole || (hasCarried && carried.Kind == FoodKind.Meat && !(carried.Thing.Energy > 0f)))
                        {
                            if (hasCarried)
                            {
                                PlayerCarriedFood.ReturnToSoil(foodIndex, energyLedger, dropAt, carried.Thing.Energy, false);
                                ChunkFoodIndex.DiscardThing(foodIndex, ref carried.Thing);
                            }
                            continue;
                        }
                        bool placed = false;
                        while (next < DropRing)
                        {
                            long cell = Position2Int.Pack(cx + next % 5 - 2, cz + next / 5 - 2);
                            next++;
                            if (map.TryPlaceSnapped(cell, info, 1, 0) != PlacementResult.Ok) continue;
                            placed = true;
                            if (hasCarried)
                            {
                                float settledEnergy = carried.Thing.Energy;
                                long foodCell = ChunkFoodIndex.CellOf(Position2Int.GetX(cell), Position2Int.GetY(cell));
                                if (foodIndex != null && foodIndex.SettleThing(foodCell, ref carried.Thing))
                                {
                                    if (energyLedger != null && settledEnergy > 0f) energyLedger.Flows.GutRelease += settledEnergy;
                                }
                                else
                                {
                                    PlayerCarriedFood.ReturnToSoil(foodIndex, energyLedger, dropAt, settledEnergy, false);
                                    ChunkFoodIndex.DiscardThing(foodIndex, ref carried.Thing);
                                }
                            }
                            break;
                        }
                        if (!placed && hasCarried)
                        {
                            PlayerCarriedFood.ReturnToSoil(foodIndex, energyLedger, dropAt, carried.Thing.Energy, false);
                            ChunkFoodIndex.DiscardThing(foodIndex, ref carried.Thing);
                        }
                    }
                    continue;
                }
                if (whole == 0) continue;
                while (next < DropRing)
                {
                    long cell = Position2Int.Pack(cx + next % 5 - 2, cz + next / 5 - 2);
                    next++;
                    if (map.TryPlaceSnapped(cell, info, whole, 0) == PlacementResult.Ok) break;
                }
            }
            carriedFood.DiscardAll(dropAt, foodIndex, energyLedger, false);
        }
    }
}
