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
        [SerializeField, Min(0f)] private float verticalBuildReach = 3f;

        private bool CanReachBuildHeight(float selfY, float targetY) =>
            AimStand.WithinBuildHeight(TerrainPhysicsResolver.FeetHeight(selfY, characterHalfHeight), targetY, verticalBuildReach);

        private static readonly Func<float> Roll = RavineRandom.RangeFloat;
        private readonly PlayerHandling handling = new();
        private readonly PlayerCarriedFood carriedFood = new();
        private readonly System.Collections.Generic.List<string> spoiledFoodBuffer = new();
        private ushort constructionAppearance;

        internal void TickCarriedFood(float2 at, ChunkFoodIndex foodIndex, EnergyLedger energy)
        {
            if (carriedFood.Count == 0) return;
            spoiledFoodBuffer.Clear();
            if (carriedFood.TickSpoilage(SimulationClock.TimeD, at, foodIndex, energy, in SimulationRules.Frame, spoiledFoodBuffer) <= 0) return;
            if (!ServiceLocator.Services.TryGet(out ObjectSystem objects) || !ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules)) return;
            for (int i = 0; i < spoiledFoodBuffer.Count; i++)
            {
                IInventoryItemInfo item = rules.FindItem(spoiledFoodBuffer[i]);
                if (item == null || item.prefab == null || !objects.TryGetIdByPrefab(item.prefab, out int objectId)) continue;
                ItemQuality quality = ItemQuality.Sound;
                ServerStock?.TryWorst(item.id, out quality);
                LoseUnit(objects.GetInfo(objectId), quality);
            }
        }

        private void OnActionStarted(InputAction.CallbackContext ctx) => isHolding = CanControl;
        private void OnActionCanceled(InputAction.CallbackContext ctx) => isHolding = false;

        private void Aim()
        {
            if (!isHolding)
            {
                ResetAim();
                return;
            }

            if (map == null || map.Settings == null) return;
            Vector3 self = transform.position;
            AimStand stand = StandAt(self);
            int maxLevel = UpdateAimLevel(in stand);
            if (currentController is PCController pc) pc.SetAimPlaneY(stand.WorkY + aimRaise * map.Settings.levelHeight);

            Vector2 aim = currentController.GetAim();
            Vector2 aimNorm = aim.normalized;
            float magnitude = aim.magnitude;

            SetAimAddition(magnitude, aimNorm);

            ObjectInstInfo mined = default;
            bool mining = !aimManual && TryLookAtMineable(in stand, out mined);
            if (!mining && !TryLookAt(in stand, aimPlaceable != null, maxLevel, aimCell, out aimCell, out aimLevel))
            {
                float2 target = magnitude < aimComponent.CrosshairDistance
                    ? new float2(aim.x + self.x, aim.y + self.z)
                    : new float2(aimNorm.x * aimComponent.CrosshairDistance + self.x, aimNorm.y * aimComponent.CrosshairDistance + self.z);
                aimCell = SnapAim(target, aimCell, aimInfo);
                aimLevel = AimLevelAt(in stand, aimCell, maxLevel);
            }

            if (!mining) mining = IsMineable(aimCell, aimLevel, out mined);
            AimMining(mining, in mined);

            Vector3 aimPosition = map.GetRealPosition(aimCell);
            if (mining)
                aimPosition = mined.Position;
            else if (aimPlaceable == null && map.TryGetObject(aimCell, aimLevel, out ObjectInstInfo aimObject))
                aimPosition = aimObject.Position;
            else
                aimPosition.y = map.PlacementY(aimCell, aimInfo, aimLevel);
            crosshair.position = aimPosition;
            if (mining) placementOutline?.Hide();
            else UpdatePlacementPreview(self, aimPosition.y);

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
            if (!CanReachBuildHeight(self.y, y)) edit = WorldEditResult.Refused;
            placementOutline.Show(aimCell, aimInfo, y, PlacementPreviewRules.Resolve(true, edit));
        }

        private AimStand StandAt(Vector3 self) =>
            AimStand.Of(map, new float2(self.x, self.z), TerrainPhysicsResolver.FeetHeight(self.y, characterHalfHeight),
                2f * characterHalfHeight, bodyRadius, maxStepHeight);

        // The cells are drawn around their integer position, the snap counts them from it.
        private long SnapAim(float2 target, long previousCell, ObjectInfo info) =>
            AimSnap.Resolve(target + 0.5f * MapGenerator.BuildScale, previousCell, aimHysteresis, AimSnap.TerrainAligned(info));

        private int AimLevelAt(in AimStand stand, long cell, int maxLevel) =>
            math.clamp(stand.LevelAt(map, cell, aimInfo, maxLevel) + aimRaise, 0, maxLevel);

        private bool TryLookAt(in AimStand stand, bool placing, int maxLevel, long previousCell, out long cell, out int level)
        {
            cell = previousCell;
            level = 0;
            if (aimObjects == null || currentController is not PCController pc || !pc.TryGetRay(out Ray ray)) return false;

            ObjectInfo info = placing ? aimInfo : null;
            var trace = new AimTrace
            {
                Map = map, Registry = aimObjects.infoRegistry, Stand = stand, Placeable = info, Placing = placing,
                Manual = aimManual, Raise = aimRaise, MaxLevel = maxLevel
            };
            if (!trace.TryTrace(ray, aimComponent.CrosshairDistance, out AimHit hit)) return false;

            cell = hit.OnObject && !placing
                ? Position2Int.Pack((int)hit.Point.x, (int)hit.Point.y)
                : SnapAim(hit.Point, previousCell, info);
            level = hit.OnObject || (!placing && !aimManual) ? hit.Level : AimLevelAt(in stand, cell, maxLevel);
            return true;
        }

        private int UpdateAimLevel(in AimStand stand)
        {
            if (aimObjects == null) ServiceLocator.Services.TryGet(out aimObjects);
            if (cameraInput == null && !ServiceLocator.Services.TryGet(out cameraInput)) return ObjectInfo.MaxLevels - 1;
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
            if (!ReferenceEquals(placeable, aimPlaceable))
            {
                aimPlaceable = placeable;
                aimInfo = null;
                int aimObjectId = placeable != null ? placement.ActivePlaceableObjectId : -1;
                if (aimObjectId >= 0 && aimObjects != null) aimInfo = aimObjects.GetInfo(aimObjectId);
                cameraInput.ConsumeWheelStep();
            }

            int step = cameraInput.ConsumeWheelStep();
            if (step != 0 && aimCell != AimSnap.NoCell)
            {
                int next = math.clamp(aimLevel + step, 0, maxAimLevel);
                if (aimInfo != null && !CanReachBuildHeight(transform.position.y, map.PlacementY(aimCell, aimInfo, next)))
                    return maxAimLevel;
                aimRaise = next - stand.LevelAt(map, aimCell, aimInfo, maxAimLevel);
                aimManual = true;
            }
            return maxAimLevel;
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
                if (map == null || map.Settings == null) return;
                AimStand stand = StandAt(transform.position);
                for (int xOffset = -aimComponent.PickDistance; xOffset <= aimComponent.PickDistance; xOffset++)
                    for (int zOffset = -aimComponent.PickDistance; zOffset <= aimComponent.PickDistance; zOffset++)
                    {
                        long cell = Position2Int.Pack(currentX + xOffset, currentZ + zOffset);
                        byte level = (byte)stand.LevelAt(map, cell, null, ObjectInfo.MaxLevels - 1);
                        entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = cell, Level = level });
                    }
            }
            else if (aimCell != AimSnap.NoCell)
            {
                // With a thing to place in hand the aim marks a free cell, so the one to take is looked for again.
                long cell = aimCell;
                int level = aimLevel;
                if (aimPlaceable != null && !aimManual &&
                    TryLookAt(StandAt(transform.position), false, ObjectInfo.MaxLevels - 1, AimSnap.NoCell, out long seen, out int seenLevel))
                {
                    cell = seen;
                    level = seenLevel;
                }
                entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = cell, Level = (byte)level, Aimed = true });
            }
        }

        // With the aim raised a click works on the world, without it a click is a blow.
        private void OnViewClick(AEntity sender, ViewClick e)
        {
            if (AimRaised)
            {
                OnViewPressLost(sender, default);
                AimPlace(new InputAction.CallbackContext());
            }
            else if (!e.OverUi) StrikeClick(e.Position);
        }

        private bool AimRaised => isHolding || isAimMode || crosshair.gameObject.activeSelf;

        private void AimPlace(InputAction.CallbackContext obj)
        {
            if (!CanControl) return;
            if (crosshair.gameObject.activeSelf && canPlace && !mineAimed && aimCell != AimSnap.NoCell)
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
                entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = position, Level = level, Aimed = true });

            await UniTask.Delay(placeObjectDelay);
            canPlace = true;
        }

        public bool RequestPlace(long position, int objectId, byte level = 0)
        {
            ushort appearance = 0;
            if (constructionAppearance != 0 && ServiceLocator.Services.TryGet(out ObjectSystem objects)
                && ConstructionAppearanceCatalog.Allows(objects.GetInfo(objectId), constructionAppearance))
                appearance = constructionAppearance;
            return RequestPlace(position, objectId, level, appearance);
        }

        public bool RequestPlace(long position, int objectId, byte level, ushort appearance)
        {
            if (!IsSpawned || !IsOwner) return false;
            PlaceRequestServerRpc(position, objectId, level, appearance);
            return true;
        }

        public bool RequestRepaint(long position, byte level, ushort appearance)
        {
            if (!IsSpawned || !IsOwner) return false;
            RepaintRequestServerRpc(position, level, appearance);
            return true;
        }

        private void ConstructionPaintInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.pKey.wasPressedThisFrame || !AimRaised || aimCell == AimSnap.NoCell
                || map == null || aimObjects == null) return;
            if (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed)
            {
                RequestRepaint(aimCell, (byte)aimLevel, constructionAppearance);
                return;
            }

            ObjectInfo type = aimInfo;
            if (type == null && map.TryGetObject(aimCell, aimLevel, out ObjectInstInfo target))
                type = aimObjects.GetInfo(target.PrefabID);
            ushort next = ConstructionAppearanceCatalog.Next(type, ConstructionAppearanceCatalog.ResolveId(type, constructionAppearance));
            if (next == 0) return;
            constructionAppearance = next;
            RavineLog.Info($"[Construction] Appearance {next}");
        }

        public bool RequestPickUp(long position, byte level = 0)
        {
            if (!IsSpawned || !IsOwner) return false;
            PickUpRequestServerRpc(position, level);
            return true;
        }

        [ServerRpc]
        private void PlaceRequestServerRpc(long position, int objectId, byte level, ushort appearance)
        {
            WorldEditResult result = WorldEditResult.Refused;
            PlacementResult placement = PlacementResult.Ok;
            ItemQuality quality = ItemQuality.Sound;
            if (aimComponent != null && TryResolveEditor(position, aimComponent.CrosshairDistance, out MapGenerator generator, out ObjectSystem objects, out float reach))
            {
                IInventoryItemInfo item = (uint)objectId <= ushort.MaxValue ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
                if (item != null) ServerStock?.TryWorst(item.id, out quality);
                int stock = UsesLedger ? ledger.Count(item) : 1;

                Vector3 self = transform.position;
                var at = new float2(self.x, self.z);
                ObjectInfo target = item != null ? objects.GetInfo(objectId) : null;
                if (!ConstructionAppearanceCatalog.Allows(target, appearance))
                {
                    result = WorldEditResult.InvalidAppearance;
                    placement = PlacementResult.InvalidAppearance;
                    Refuse(position, EditRefusal.Place, result, placement);
                    PlaceResultClientRpc(position, level, objectId, (byte)result, (byte)placement, quality.Flaw, quality.Defect, OwnerTarget());
                    return;
                }
                if (target == null || level >= ObjectInfo.MaxLevels ||
                    !CanReachBuildHeight(self.y, generator.PlacementY(position, target, level)))
                {
                    Refuse(position, EditRefusal.OutOfReach);
                    PlaceResultClientRpc(position, level, objectId, (byte)result, (byte)placement, quality.Flaw, quality.Defect, OwnerTarget());
                    return;
                }
                bool hasCarried = false;
                PlayerCarriedFood.Entry carried = default;
                ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);
                ServiceLocator.Services.TryGet(out EnergyLedger energyLedger);
                if (target.IsFood && stock > 0)
                {
                    hasCarried = carriedFood.TryPop(item.id, SimulationClock.TimeD, at, foodIndex, energyLedger, in SimulationRules.Frame, out carried);
                    if (hasCarried && carried.Kind == FoodKind.Meat && !(carried.Thing.Energy > 0f))
                    {
                        result = WorldEditResult.FellApart;
                        if (UsesLedger) ledger.TryDebit(item, 1, quality);
                        Refuse(position, EditRefusal.Place, result, placement);
                        PlaceResultClientRpc(position, level, objectId, (byte)result, (byte)placement, quality.Flaw, quality.Defect, OwnerTarget());
                        return;
                    }
                }
                result = quality.IsSound
                    ? WorldEditResult.Ok
                    : WorldEdits.CanPlace(generator, objects.infoRegistry, at, reach, position, level, objectId, 1, stock, out placement);
                if (result == WorldEditResult.Ok)
                    result = CraftLaw.Settle(quality, Roll())
                        ? WorldEdits.TryPlace(generator, objects.infoRegistry, at, reach, position, level, objectId, 1, stock, true, out placement, appearance)
                        : WorldEditResult.FellApart;

                if (hasCarried)
                {
                    if (result == WorldEditResult.Ok)
                    {
                        float settledEnergy = carried.Thing.Energy;
                        long foodCell = ChunkFoodIndex.CellOf(Position2Int.GetX(position), Position2Int.GetY(position));
                        if (foodIndex != null && foodIndex.SettleThing(foodCell, ref carried.Thing))
                        {
                            if (energyLedger != null && settledEnergy > 0f) energyLedger.Flows.GutRelease += settledEnergy;
                        }
                        else
                        {
                            PlayerCarriedFood.ReturnToSoil(foodIndex, energyLedger, at, settledEnergy, false);
                            ChunkFoodIndex.DiscardThing(foodIndex, ref carried.Thing);
                        }
                    }
                    else if (result == WorldEditResult.FellApart)
                    {
                        PlayerCarriedFood.ReturnToSoil(foodIndex, energyLedger, at, carried.Thing.Energy, false);
                        ChunkFoodIndex.DiscardThing(foodIndex, ref carried.Thing);
                    }
                    else
                    {
                        carriedFood.Unpop(item.id, ref carried);
                    }
                }

                if (UsesLedger && (result == WorldEditResult.Ok || result == WorldEditResult.FellApart)) ledger.TryDebit(item, 1, quality);
                if (result == WorldEditResult.Ok) AwardPut(objectId, new float2(Position2Int.GetX(position), Position2Int.GetY(position)));
                if (result != WorldEditResult.Ok) Refuse(position, EditRefusal.Place, result, placement);
            }
            PlaceResultClientRpc(position, level, objectId, (byte)result, (byte)placement, quality.Flaw, quality.Defect, OwnerTarget());
        }

        [ServerRpc]
        private void RepaintRequestServerRpc(long position, byte level, ushort appearance)
        {
            WorldEditResult result = WorldEditResult.Refused;
            if (aimComponent != null && TryResolveEditor(position, aimComponent.CrosshairDistance,
                out MapGenerator generator, out ObjectSystem objects, out float reach))
            {
                Vector3 self = transform.position;
                if (!generator.TryGetObject(position, level, out ObjectInstInfo target))
                    result = WorldEditResult.NoObject;
                else if (CanReachBuildHeight(self.y, target.Position.y))
                    result = WorldEdits.TryRepaint(generator, objects.infoRegistry, new float2(self.x, self.z),
                        reach, position, level, appearance, true);
                if (result != WorldEditResult.Ok) Refuse(position, EditRefusal.Place, result);
            }
            RepaintResultClientRpc((byte)result, OwnerTarget());
        }

        [ClientRpc]
        private void RepaintResultClientRpc(byte result, ClientRpcParams rpcParams = default)
        {
            if (result != (byte)WorldEditResult.Ok) RavineLog.Warning($"[Construction] Repaint refused ({(WorldEditResult)result})");
        }

        [ServerRpc]
        private void PickUpRequestServerRpc(long position, byte level)
        {
            bool ok = false;
            int prefabId = ObjectInstInfo.PlaceholderId, amount = 0;
            if (aimComponent != null && TryResolveEditor(position, PickReach, out MapGenerator generator, out ObjectSystem objects, out float reach))
            {
                bool hasSource = generator.TryGetObject(position, level, out ObjectInstInfo source);
                ObjectInfo sourceInfo = hasSource ? objects.GetInfo(source.PrefabID) : null;
                bool harvested = sourceInfo?.CanGather == true;
                bool isFood = !harvested && sourceInfo != null && sourceInfo.IsFood;
                bool canReceive = CanReceive(generator, objects, position, level);

                ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);
                ServiceLocator.Services.TryGet(out EnergyLedger energyLedger);
                FoodThing lifted = FoodThing.Empty;
                long foodCell = ChunkFoodIndex.CellOf(Position2Int.GetX(position), Position2Int.GetY(position));
                bool liftedFood = false;
                if (isFood && canReceive)
                {
                    if (sourceInfo.FoodKind == FoodKind.Large) canReceive = false;
                    else if (foodIndex != null)
                    {
                        liftedFood = foodIndex.TryLiftThing(foodCell, out lifted);
                        if (!liftedFood && sourceInfo.FoodKind == FoodKind.Meat) canReceive = false;
                    }
                    else if (sourceInfo.FoodKind == FoodKind.Meat)
                    {
                        canReceive = false;
                    }
                }

                Vector3 self = transform.position;
                WorldEditResult result = WorldEdits.TryPickUp(generator, objects.infoRegistry, new float2(self.x, self.z), reach,
                    position, level, canReceive, true, out prefabId, out amount);
                ok = result == WorldEditResult.Ok;
                if (ok)
                {
                    if (isFood && sourceInfo.FoodKind == FoodKind.Meat) amount = 1;
                    if (liftedFood)
                    {
                        foodIndex.RefreshCell(foodCell);
                        carriedFood.Push(sourceInfo.InventoryItemInfo.id, ref lifted, sourceInfo.FoodKind, SimulationClock.TimeD, energyLedger);
                    }
                    if (harvested && skillGraph != null)
                    {
                        amount = SkillPractice.Gather(amount, skillGraph.Modifiers.GatherYield, Roll());
                        skillGraph.Train(SkillEvent.Gather);
                    }
                    Receive(objects, position, level, prefabId, amount, harvested);
                }
                else
                {
                    if (liftedFood) foodIndex.SettleThing(foodCell, ref lifted);
                    Refuse(position, EditRefusal.PickUp, result);
                }
            }
            PickUpResultClientRpc(position, level, prefabId, amount, ok, OwnerTarget());
        }

        private bool CanReceive(MapGenerator generator, ObjectSystem objects, long position, byte level, bool mined = false)
        {
            if (!generator.TryGetObject(position, level, out ObjectInstInfo target)) return true;
            ObjectInfo info = objects.GetInfo(target.PrefabID);
            if (info == null) return true;
            if (!mined && info.IsFood && info.FoodKind == FoodKind.Large) return false;
            if (SimulationRules.Frame.HandleEnabled && !info.CanGather && !info.NeedsTool)
            {
                var traits = ObjectTraitsTable.Of(objects.infoRegistry, info.Id);
                float grip = skillGraph != null ? skillGraph.Modifiers.HandleWeight : 1f;
                if (traits.Liftable && traits.Weight > SimulationRules.Frame.HandleMaxWeight * grip) return false;
            }
            var item = info.PickupStack(target.Amount, skillGraph != null ? skillGraph.Modifiers.GatherYield : 1f,
                mined, out int amount);
            if (item == null || amount <= 0) return false;
            if (UsesLedger) return ledger.CanCredit(item, amount);
            return ServiceLocator.Services.TryGet(out EventDrivenInventoryProxy inventory) && inventory.CanFit(item, amount);
        }



        // What a thing taken from the ground means for the stock, the skills and the building it was a part of.
        private void Receive(ObjectSystem objects, long position, byte level, int prefabId, int amount, bool harvested)
        {
            if (UsesLedger) ledger.Credit(objects.GetInfo(prefabId)?.InventoryItemInfo, amount);
            if (SimulationRules.Frame.HandleEnabled) handling.NotePicked(prefabId, amount, position);
            else skillGraph?.Award(EntityAction.Take, SimulationClock.Time);
            if (harvested) return;
            if (ServiceLocator.Services.TryGet(out HandleLog handled))
                handled.NoteTaken(Footprint.Anchor(objects.GetInfo(prefabId), position), 0);
            if (SimulationRules.Frame.BuildingsEnabled && ServiceLocator.Services.TryGet(out ColonyRegistry colonies))
                BuildingWorks.NoteTaken(colonies, position, level, ColonyState.PhenotypeId((playerEntity as PlayerEntity)?.Body?.Colony), in SimulationRules.Frame);
        }

        [ClientRpc]
        private void PlaceResultClientRpc(long position, byte level, int objectId, byte result, byte placement, byte flaw, byte defect,
            ClientRpcParams rpcParams = default)
        {
            bool ok = result == (byte)WorldEditResult.Ok;
            entityEventBus?.Invoke(playerEntity, new PlaceResultEvent
            {
                Position = position, Level = level, Ok = ok, Edit = result, Placement = placement, Flaw = flaw, Defect = defect
            });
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
