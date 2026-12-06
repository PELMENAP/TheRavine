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

        private void BindWorldAudio() => WorldSoundDirector.Instance?.BindBody(transform);

        private void UnbindWorldAudio() => WorldSoundDirector.Instance?.UnbindBody(transform);

        private static void NotifyAudioRelocated() => WorldSoundDirector.Instance?.NotifyRelocated();

        private float AgeSpeedMul()
            => playerEntity is PlayerEntity player && player.Body != null ? player.Body.SpeedMul(in SimulationRules.Frame) : 1f;

        public void SendMove(Vector2 direction, float speed, bool sprint) => MoveServerRpc(direction, speed, sprint);

        public bool RequestCourt()
        {
            if (!IsSpawned || !IsOwner) return false;
            CourtServerRpc();
            return true;
        }

        [ServerRpc]
        private void CourtServerRpc()
        {
            if (!ProfileAuthorityReady || !TryConsumeCourt()) return;
            (playerEntity as PlayerEntity)?.TryCourt();
        }

        internal void ChangeBody(bool heir, Vector3 heirPosition)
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

            if (IsOwner) return;
            ProfilePositionClientRpc(target, OwnerTarget());
            BodyChangedClientRpc(OwnerTarget());
        }

        [ClientRpc]
        private void BodyChangedClientRpc(ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            NotifyAudioRelocated();
            if (ServiceLocator.Services.TryGet(out IInventoryDrain drain)) drain.DrainAll();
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
                while (next < DropRing)
                {
                    long cell = Position2Int.Pack(cx + next % 5 - 2, cz + next / 5 - 2);
                    next++;
                    if (map.TryPlaceSnapped(cell, info, slot.amount, 0) == PlacementResult.Ok) break;
                }
            }
        }
    }
}
