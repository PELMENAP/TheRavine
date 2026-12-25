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
        private bool AuthenticateLocalProfile(WorldRegistry registry)
        {
            byte[] token = null;
            try
            {
                LocalProfileStatus status = LocalPlayerProfile.LoadForWorld(profileWorldId, registry.GetCurrentState().legacyProfileWorldId, out Guid id, out token);
                if (status == LocalProfileStatus.Invalid)
                {
                    RavineLog.Warning("[PlayerController] The local player profile is invalid and requires a backup");
                    return false;
                }
                if (status == LocalProfileStatus.Missing)
                {
                    if (profileSessions.HasProfiles)
                    {
                        RavineLog.Warning("[PlayerController] The local player profile is missing and requires a backup");
                        return false;
                    }
                    if (!profileSessions.TryIssue(OwnerClientId, out profile, out token)) return false;
                    WorldState state = registry.GetCurrentState();
                    profile.Inventory = state.inventory ?? Array.Empty<SerializableInventorySlot>();
                    profile.Skills = state.playerSkills?.Clone();
                    profile.Recipes = state.lineRecipes;
                    if (!state.playerPosition.IsNull())
                    {
                        profile.Position = state.playerPosition;
                        profile.Health = math.max(0f, stats.Hp);
                        profile.Energy = math.max(0f, stats.En);
                        profile.HasBody = true;
                    }
                    if (!profileSessions.Save(OwnerClientId)) return false;
                    LocalPlayerProfile.Save(profileWorldId, profile.Id, token);
                }
                else if (!profileSessions.TryAttach(OwnerClientId, id, token, out profile)) return false;

                LocalPlayerProfile.CompleteMigration(profileWorldId, registry.GetCurrentState().legacyProfileWorldId);
                if (playerEntity is PlayerEntity player)
                {
                    if (!player.RestoreProfileBody(profile.Body)) return false;
                    if (!player.RestoreProfileSkills(profile.Skills)) return false;
                    player.Chronicle.Restore(profile.Deeds, profile.Generation);
                    player.RestoreLineRecipes(profile.Recipes);
                    if (profile.HasBody) player.RestoreProfileVitals(profile.Health, profile.Energy);
                }
                ProfileInventory = profile.Inventory;
                ProfileInventoryReady = true;
                profileAuthenticated = true;
                return true;
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                RavineLog.Warning($"[PlayerController] Player profile could not be opened: {e.Message}");
                return false;
            }
            finally
            {
                if (token != null) Array.Clear(token, 0, token.Length);
            }
        }

        [ClientRpc]
        private void ProfileHelloClientRpc(FixedString512Bytes world, FixedString512Bytes legacyWorld, ulong c0, ulong c1, ulong c2, ulong c3, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            string worldId = world.ToString();
            if (!Guid.TryParseExact(worldId, "N", out Guid worldIdentity) || worldIdentity == Guid.Empty)
            {
                NetworkManager.Shutdown();
                return;
            }
            profileClientWorldId = worldId;
            string legacyWorldId = legacyWorld.Length == 0 ? null : legacyWorld.ToString();
            profileClientLegacyWorldId = legacyWorldId;
            LocalProfileStatus status;
            Guid id;
            byte[] token;
            try { status = LocalPlayerProfile.LoadForWorld(worldId, legacyWorldId, out id, out token); }
            catch (Exception) { NetworkManager.Shutdown(); return; }
            if (status == LocalProfileStatus.Invalid)
            {
                NetworkManager.Shutdown();
                return;
            }
            byte[] challenge = new byte[PlayerProfileStore.TokenBytes];
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(0, 8), c0);
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(8, 8), c1);
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(16, 8), c2);
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(24, 8), c3);
            byte[] proof = null;
            try
            {
                proof = status == LocalProfileStatus.Valid
                    ? PlayerProfileStore.CreateProof(token, challenge)
                    : new byte[PlayerProfileStore.TokenBytes];
                byte[] idBytes = id.ToByteArray();
                ProfileAuthServerRpc(BinaryPrimitives.ReadUInt64LittleEndian(idBytes.AsSpan(0, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(idBytes.AsSpan(8, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(0, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(8, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(16, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(24, 8)));
            }
            finally
            {
                if (token != null) Array.Clear(token, 0, token.Length);
                if (proof != null) Array.Clear(proof, 0, proof.Length);
                Array.Clear(challenge, 0, challenge.Length);
            }
        }

        [ServerRpc]
        private void ProfileAuthServerRpc(ulong id0, ulong id1, ulong t0, ulong t1, ulong t2, ulong t3)
        {
            if (!IsServer || IsOwner || profileAuthAttempted || profileSessions == null) return;
            profileAuthAttempted = true;
            profileId0 = id0;
            profileId1 = id1;
            profileToken0 = t0;
            profileToken1 = t1;
            profileToken2 = t2;
            profileToken3 = t3;
            profileAuthPending = true;
        }

        private void ProcessProfileAuthentication()
        {
            profileAuthPending = false;
            ulong id0 = profileId0, id1 = profileId1;
            ulong t0 = profileToken0, t1 = profileToken1, t2 = profileToken2, t3 = profileToken3;
            profileId0 = profileId1 = profileToken0 = profileToken1 = profileToken2 = profileToken3 = 0;
            byte[] idBytes = new byte[16];
            byte[] token = new byte[PlayerProfileStore.TokenBytes];
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(0, 8), id0);
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(8, 8), id1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(0, 8), t0);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(8, 8), t1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(16, 8), t2);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(24, 8), t3);
            Guid id = new(idBytes);
            try
            {
                if (!profileSessions.ConsumeChallenge(profileChallenge, Time.unscaledTimeAsDouble))
                {
                    NetworkManager.DisconnectClient(OwnerClientId);
                    return;
                }
                if (id == Guid.Empty && (t0 | t1 | t2 | t3) == 0UL)
                {
                    if (!ServiceLocator.GetService<EntitySystem>().TryConsumeProfileIssue()) { NetworkManager.DisconnectClient(OwnerClientId); return; }
                    if (!profileSessions.TryIssue(OwnerClientId, out profile, out byte[] issued)) { NetworkManager.DisconnectClient(OwnerClientId); return; }
                    profileAwaitingReceipt = true;
                    byte[] issuedId = profile.Id.ToByteArray();
                    ProfileIssuedClientRpc(new FixedString512Bytes(profileWorldId),
                        BinaryPrimitives.ReadUInt64LittleEndian(issuedId.AsSpan(0, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issuedId.AsSpan(8, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(0, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(8, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(16, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(24, 8)), OwnerTarget());
                    Array.Clear(issued, 0, issued.Length);
                }
                else NetworkManager.DisconnectClient(OwnerClientId);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                NetworkManager.DisconnectClient(OwnerClientId);
            }
            finally
            {
                Array.Clear(token, 0, token.Length);
                if (profileChallenge != null) Array.Clear(profileChallenge, 0, profileChallenge.Length);
                profileChallenge = null;
            }
        }

        [ClientRpc]
        private void ProfileIssuedClientRpc(FixedString512Bytes world, ulong id0, ulong id1, ulong t0, ulong t1, ulong t2, ulong t3,
            ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            if (world.ToString() != profileClientWorldId) { NetworkManager.Shutdown(); return; }
            byte[] idBytes = new byte[16];
            byte[] token = new byte[PlayerProfileStore.TokenBytes];
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(0, 8), id0);
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(8, 8), id1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(0, 8), t0);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(8, 8), t1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(16, 8), t2);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(24, 8), t3);
            try
            {
                LocalPlayerProfile.Save(world.ToString(), new Guid(idBytes), token);
                ProfileReceiptServerRpc();
            }
            catch (Exception)
            {
                NetworkManager.Shutdown();
            }
            finally
            {
                Array.Clear(token, 0, token.Length);
            }
        }

        [ServerRpc]
        private void ProfileReceiptServerRpc()
        {
            if (!IsServer || !profileAwaitingReceipt || profile == null) return;
            profileAwaitingReceipt = false;
            profileReceiptPending = true;
        }

        private void FinishProfileAuthentication()
        {
            if (!ledger.Restore(profile.Inventory, profile.HasInventoryLayout))
            {
                NetworkManager.DisconnectClient(OwnerClientId);
                return;
            }
            if (ServiceLocator.Services.TryGet(out IInventoryLayoutRules layoutRules))
            {
                ledger.SetLayoutKinds(layoutRules.SlotKinds);
                ledger.RefreshStackLimits(layoutRules.FindItem);
                if (profile.HasInventoryLayout && layoutRules.SlotKinds.Length == profile.Inventory.Length)
                    for (int i = 0; i < profile.Inventory.Length; i++)
                        if (layoutRules.SlotKinds[i] == SlotKind.CraftResult && !profile.Inventory[i].isEmpty)
                        {
                            allowedCraftResult = profile.Inventory[i].title;
                            allowedCraftAmount = profile.Inventory[i].amount;
                        }
            }
            RestoreOwed();
            if (playerEntity is PlayerEntity player && (!player.RestoreProfileBody(profile.Body) || !player.RestoreProfileSkills(profile.Skills)))
            {
                NetworkManager.DisconnectClient(OwnerClientId);
                return;
            }
            Chronicle?.Restore(profile.Deeds, profile.Generation);
            (playerEntity as PlayerEntity)?.RestoreLineRecipes(profile.Recipes);
            if (profile.HasBody)
            {
                transform.position = profile.Position.ToVector3();
                playerRigidbody.position = transform.position;
                if (playerEntity is PlayerEntity restoredPlayer) restoredPlayer.RestoreProfileVitals(profile.Health, profile.Energy);
            }
            profileAuthenticated = true;
            profileHandshakeStarted = false;
            playerRigidbody.isKinematic = false;
            ProfilePositionClientRpc(playerRigidbody.position, OwnerTarget());
            ProfileInventoryBeginClientRpc(profile.Inventory.Length, profile.HasInventoryLayout, OwnerTarget());
            for (int i = 0; i < profile.Inventory.Length; i++)
            {
                var slot = profile.Inventory[i];
                ProfileInventorySlotClientRpc(i, slot.isEmpty, slot.amount, slot.flaw, slot.defect, new FixedString512Bytes(slot.title), OwnerTarget());
            }
        }

        [ClientRpc]
        private void ProfilePositionClientRpc(Vector3 position, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || !math.all(math.isfinite((float3)position))) return;
            try { LocalPlayerProfile.CompleteMigration(profileClientWorldId, profileClientLegacyWorldId); }
            catch (Exception) { NetworkManager.Shutdown(); return; }
            profileRestorePosition = position;
            profilePositionPending = true;
            ApplyProfilePosition();
        }

        private void ApplyProfilePosition()
        {
            if (!profilePositionPending || playerRigidbody == null) return;
            transform.position = profileRestorePosition;
            playerRigidbody.position = profileRestorePosition;
            playerRigidbody.linearVelocity = Vector3.zero;
            profilePositionPending = false;
            NotifyAudioRelocated();
        }

        [ClientRpc]
        private void ProfileInventoryBeginClientRpc(int count, bool hasLayout, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || count < 0 || count > PlayerProfileStore.MaxSlots) return;
            ProfileInventoryReady = false;
            ProfileHasInventoryLayout = hasLayout;
            ProfileInventory = new SerializableInventorySlot[count];
            profileSlotsReceived = new bool[count];
            profileSlotsRemaining = count;
            if (count == 0) ProfileInventoryReady = true;
        }

        [ClientRpc]
        private void ProfileInventorySlotClientRpc(int index, bool empty, int amount, byte flaw, byte defect, FixedString512Bytes title,
            ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || ProfileInventory == null || (uint)index >= (uint)ProfileInventory.Length ||
                profileSlotsReceived[index] || amount < 0 || title.Length > PlayerProfileStore.MaxIdBytes || !ItemQuality.IsValid(flaw, defect) ||
                (empty ? amount != 0 : amount == 0 || title.Length == 0)) return;
            profileSlotsReceived[index] = true;
            ProfileInventory[index] = new SerializableInventorySlot { isEmpty = empty, amount = amount, title = title.ToString(), flaw = flaw, defect = defect };
            if (--profileSlotsRemaining == 0) ProfileInventoryReady = true;
        }

        public void BindProfileSkillGraph(PlayerSkillGraph graph)
        {
            skillGraph?.BindCommandSender(null);
            skillGraph = graph;
            skillGraph?.BindCommandSender(RequestSkillCommand);
        }

        private void SaveProfile()
        {
            if (!IsServer || !profileAuthenticated || profile == null) return;
            if (stats != null && !stats.IsDisposed)
            {
                profile.Position = transform.position;
                profile.Health = math.max(0f, stats.Hp);
                profile.Energy = math.max(0f, stats.En);
                profile.HasBody = true;
                profile.Skills = (playerEntity as PlayerEntity)?.CaptureProfileSkills();
                profile.Body = (playerEntity as PlayerEntity)?.CaptureProfileBody();
            }
            if (Chronicle != null)
            {
                profile.Deeds = Chronicle.Deeds;
                profile.Generation = Chronicle.Generation;
            }
            if (playerEntity is PlayerEntity line) profile.Recipes = line.LineRecipes.Bits;
            CaptureMoney();
            if (!IsOwner)
            {
                profile.Inventory = ledger.Capture();
                profile.HasInventoryLayout = ledger.HasLayout;
            }
            else if (ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld)
                profile.Inventory = registry.GetCurrentState().inventory ?? Array.Empty<SerializableInventorySlot>();
            if (!profileSessions.Save(OwnerClientId)) throw new InvalidOperationException("Player profile session is missing");
        }

    }
}
