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
        private readonly PlayerHandling handling = new();

        private void OnActionStarted(InputAction.CallbackContext ctx) => isHolding = CanControl;
        private void OnActionCanceled(InputAction.CallbackContext ctx) => isHolding = false;

        private void Aim()
        {
            if (!isHolding)
            {
                ResetAim();
                return;
            }

            if (map == null) return;
            Vector3 self = transform.position;
            UpdateAimLevel(self);
            if (currentController is PCController pc) pc.SetAimPlaneY(AimPlaneY(self));

            Vector2 aim = currentController.GetAim();
            Vector2 aimNorm = aim.normalized;
            float magnitude = aim.magnitude;

            SetAimAddition(magnitude, aimNorm);


            float2 target = magnitude < aimComponent.CrosshairDistance
                ? new float2(aim.x + self.x, aim.y + self.z)
                : new float2(aimNorm.x * aimComponent.CrosshairDistance + self.x, aimNorm.y * aimComponent.CrosshairDistance + self.z);

            aimCell = AimSnap.Resolve(target, aimCell, aimHysteresis, AimSnap.TerrainAligned(aimInfo));
            Vector3 aimPosition = map.GetRealPosition(aimCell);
            if (aimPlaceable == null && map.TryGetObject(aimCell, aimLevel, out ObjectInstInfo aimObject))
                aimPosition = aimObject.Position;
            else
                aimPosition.y = map.PlacementY(aimCell, aimInfo, aimLevel);
            crosshair.position = aimPosition;
            UpdatePlacementPreview(self, aimPosition.y);

            crosshair.gameObject.SetActive(true);
            isAccurance = true;
        }

        private void UpdatePlacementPreview(Vector3 self, float y)
        {
            if (aimPlaceable == null || aimInfo == null || aimObjects == null || aimCell == AimSnap.NoCell || aimComponent == null)
            {
                placementOutline?.Hide();
                return;
            }

            placementOutline ??= new PlacementOutline(previewFreeColor, previewBlockedColor, previewLineWidth);

            WorldEditResult edit = WorldEdits.CanPlace(map, aimObjects.infoRegistry, new float2(self.x, self.z),
                aimComponent.CrosshairDistance + reachTolerance, aimCell, aimLevel, aimInfo.Id, 1, 1, out _);
            placementOutline.Show(aimCell, aimInfo, y, PlacementPreviewRules.Resolve(true, edit));
        }

        private void UpdateAimLevel(Vector3 self)
        {
            if (cameraInput == null && !ServiceLocator.Services.TryGet(out cameraInput)) return;
            cameraInput.WheelCaptured = true;

            int placeableLevels = 1;
            object placeable = null;
            IPlacementSource placement = null;
            if (ServiceLocator.Services.TryGet(out placement))
            {
                placeable = placement.ActivePlaceable;
                if (placeable != null) placeableLevels = placement.ActivePlaceableLevels;
            }

            int maxAimLevel = math.max(0, ObjectInfo.MaxLevels - placeableLevels);
            if (!aimLevelInitialized)
            {
                aimLevel = StandingLevel(self, maxAimLevel);
                aimLevelInitialized = true;
                cameraInput.ConsumeWheelStep();
            }
            if (!ReferenceEquals(placeable, aimPlaceable))
            {
                aimPlaceable = placeable;
                aimInfo = null;
                int aimObjectId = placeable != null ? placement.ActivePlaceableObjectId : -1;
                if (aimObjectId >= 0 && ServiceLocator.Services.TryGet(out aimObjects))
                    aimInfo = aimObjects.GetInfo(aimObjectId);
                aimLevel = math.clamp(aimLevel, 0, maxAimLevel);
                cameraInput.ConsumeWheelStep();
            }


            aimLevel = math.clamp(aimLevel + cameraInput.ConsumeWheelStep(), 0, maxAimLevel);
        }

        private int StandingLevel(Vector3 self, int maxLevel)
        {
            if (map == null || map.Settings == null || !map.TrySampleHeightBilinear(self.x, self.z, out float ground))
                return 0;
            float feetY = TerrainPhysicsResolver.FeetHeight(self.y, characterHalfHeight);
            return LevelSpace.LevelOf(ground, feetY, map.Settings.levelHeight, maxLevel);
        }

        private float AimPlaneY(Vector3 self)
        {
            float feetY = TerrainPhysicsResolver.FeetHeight(self.y, characterHalfHeight);
            if (map == null || map.Settings == null || !map.TrySampleHeightBilinear(self.x, self.z, out float ground))
                return feetY;
            return LevelSpace.SnapY(ground, aimLevel, map.Settings.levelHeight);
        }

        private void SetAimAddition(float magnitude, Vector2 aimNorm)
        {
            float factMouseFactor = controlType == ControlType.Mobile && isAimMode ? 0.2f : 1f;

            if (magnitude > aimComponent.MaxCrosshairDistance * factMouseFactor)
                aimNorm *= aimComponent.MaxCrosshairDistance;
            else if (magnitude < aimComponent.CrosshairDistance * factMouseFactor + 1)
                aimNorm = Vector2.zero;

            entityEventBus.Invoke(playerEntity, new AimAddition { Position = aimNorm });
        }

        public void ChangeAimMode()
        {
            if (CanControl) isAimMode = !isAimMode;
        }

        public void AimRaiseMobile() => AimRaise(new InputAction.CallbackContext());
        public void AimPlaceMobile() => AimPlace(new InputAction.CallbackContext());

        private void AimRaise(InputAction.CallbackContext obj)
        {
            if (!CanControl) return;
            if (!isAccurance)
            {
                int currentX = Mathf.RoundToInt(transform.position.x);
                int currentZ = Mathf.RoundToInt(transform.position.z);
                byte level = (byte)StandingLevel(transform.position, ObjectInfo.MaxLevels - 1);
                for (int xOffset = -aimComponent.PickDistance; xOffset <= aimComponent.PickDistance; xOffset++)
                    for (int zOffset = -aimComponent.PickDistance; zOffset <= aimComponent.PickDistance; zOffset++)
                        entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = Position2Int.Pack(currentX + xOffset, currentZ + zOffset), Level = level });
            }
            else if (aimCell != AimSnap.NoCell)
            {
                entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = aimCell, Level = (byte)aimLevel });
            }
        }

        // With the aim raised a click works on the world, without it a click is a blow.
        private void OnViewClick(AEntity sender, ViewClick e)
        {
            if (isHolding || isAimMode || crosshair.gameObject.activeSelf) AimPlace(new InputAction.CallbackContext());
            else if (!e.OverUi) StrikeClick(e.Position);
        }

        private void AimPlace(InputAction.CallbackContext obj)
        {
            if (!CanControl) return;
            if (crosshair.gameObject.activeSelf && canPlace && aimCell != AimSnap.NoCell)
                Placing().Forget();
        }

        private async UniTaskVoid Placing()
        {
            canPlace = false;

            long position = aimCell;
            byte level = (byte)aimLevel;
            if (ServiceLocator.Services.TryGet(out IPlacementSource placement) && placement.HasPlaceableInActiveCell())
                entityEventBus.Invoke(playerEntity, new PlaceEvent { Position = position, Level = level });
            else
                entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = position, Level = level });

            await UniTask.Delay(placeObjectDelay);
            canPlace = true;
        }

        public bool RequestPlace(long position, int objectId, byte level = 0)
        {
            if (!IsSpawned || !IsOwner) return false;
            PlaceRequestServerRpc(position, objectId, level);
            return true;
        }

        public bool RequestPickUp(long position, byte level = 0)
        {
            if (!IsSpawned || !IsOwner) return false;
            PickUpRequestServerRpc(position, level);
            return true;
        }

        [ServerRpc]
        private void PlaceRequestServerRpc(long position, int objectId, byte level)
        {
            WorldEditResult result = WorldEditResult.Refused;
            PlacementResult placement = PlacementResult.Ok;
            if (aimComponent != null && TryResolveEditor(position, aimComponent.CrosshairDistance, out MapGenerator generator, out ObjectSystem objects, out float reach))
            {
                IInventoryItemInfo item = UsesLedger ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
    
                Vector3 self = transform.position;
                result = WorldEdits.TryPlace(generator, objects.infoRegistry, new float2(self.x, self.z), reach,
                    position, level, objectId, 1, UsesLedger ? ledger.Count(item) : 1, true, out placement);

                if (result == WorldEditResult.Ok && UsesLedger) ledger.TryDebit(item, 1);
                if (result == WorldEditResult.Ok) AwardPut(objectId, new float2(Position2Int.GetX(position), Position2Int.GetY(position)));
                if (result != WorldEditResult.Ok) Refuse(position, EditRefusal.Place, result, placement);
            }
            PlaceResultClientRpc(position, level, objectId, (byte)result, (byte)placement, OwnerTarget());
        }

        [ServerRpc]
        private void PickUpRequestServerRpc(long position, byte level)
        {
            bool ok = false;
            int prefabId = ObjectInstInfo.PlaceholderId, amount = 0;
            if (aimComponent != null && TryResolveEditor(position,
                    math.max(aimComponent.PickDistance * math.SQRT2, aimComponent.CrosshairDistance),
                    out MapGenerator generator, out ObjectSystem objects, out float reach))
            {
                bool canReceive = !(UsesLedger && generator.TryGetObject(position, level, out ObjectInstInfo target) &&
                    objects.GetInfo(target.PrefabID)?.InventoryItemInfo is IInventoryItemInfo item && !ledger.CanCredit(item, target.Amount));
    
                Vector3 self = transform.position;
                WorldEditResult result = WorldEdits.TryPickUp(generator, objects.infoRegistry, new float2(self.x, self.z), reach,
                    position, level, canReceive, true, out prefabId, out amount);
                ok = result == WorldEditResult.Ok;
                if (ok && UsesLedger) ledger.Credit(objects.GetInfo(prefabId)?.InventoryItemInfo, amount);
                if (ok)
                {
                    if (SimulationRules.Frame.HandleEnabled) handling.NotePicked(prefabId, amount, position);
                    else skillGraph?.Award(EntityAction.Take, SimulationClock.Time);
                    if (ServiceLocator.Services.TryGet(out HandleLog handled))
                        handled.NoteTaken(Footprint.Anchor(objects.GetInfo(prefabId), position), 0);
                }
                if (ok && SimulationRules.Frame.BuildingsEnabled && ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
                    BuildingWorks.NoteTaken(colonies, position, level, ColonyState.PhenotypeId((playerEntity as PlayerEntity)?.Body?.Colony), in SimulationRules.Frame);
                if (!ok) Refuse(position, EditRefusal.PickUp, result);
            }
            PickUpResultClientRpc(position, level, prefabId, amount, ok, OwnerTarget());
        }

        [ClientRpc]
        private void PlaceResultClientRpc(long position, byte level, int objectId, byte result, byte placement, ClientRpcParams rpcParams = default)
        {
            bool ok = result == (byte)WorldEditResult.Ok;
            entityEventBus?.Invoke(playerEntity, new PlaceResultEvent { Position = position, Level = level, Ok = ok, Edit = result, Placement = placement });
        }

        [ClientRpc]
        private void PickUpResultClientRpc(long position, byte level, int prefabId, int amount, bool ok, ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new PickUpResultEvent { Position = position, Level = level, PrefabId = prefabId, Amount = amount, Ok = ok });
        }

        private bool TryResolveEditor(long position, float reach, out MapGenerator generator, out ObjectSystem objects, out float limit)
        {
            generator = null;
            objects = null;
            limit = 0f;

            if (!ProfileAuthorityReady) return false;
            if (!TryConsumeEdit())
                return Refuse(position, EditRefusal.Rate);

            if (playerEntity == null || playerEntity.IsDisposed || !playerEntity.IsActive.Value)
                return Refuse(position, EditRefusal.Inactive);

            MortalityComponent mortality = mortalityComponent ??= playerEntity.GetEntityComponent<MortalityComponent>();
            if (mortality != null && mortality.IsDead)
                return Refuse(position, EditRefusal.Dead);


            Vector3 self = transform.position;
            limit = reach + reachTolerance + LatencyCompensation();
            if (!WorldEdits.InReach(new float2(self.x, self.z), position, limit))
                return Refuse(position, EditRefusal.OutOfReach);

            if (!ServiceLocator.Services.TryGet(out generator) || !ServiceLocator.Services.TryGet(out objects))
                return Refuse(position, EditRefusal.NotReady);

            return true;
        }

    }
}
