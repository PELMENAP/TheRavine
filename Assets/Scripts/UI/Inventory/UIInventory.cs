using UnityEngine;
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

using TheRavine.Base;
using TheRavine.InventoryElements;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.Extensions;
using TheRavine.EntityControl;
using TheRavine.Events;

namespace TheRavine.Inventory
{
    public class UIInventory : MonoBehaviour, ISetAble, IPlacementSource, IInventoryLayoutRules, IInventoryDrain, IInventoryGrant
    {
        [SerializeField] private UIInventorySlot[] activeCells;
        [SerializeField] private RectTransform cell;
        [SerializeField] private DataItems dataItems;
        [SerializeField] private CraftService craftService;
        [SerializeField] private UIDragger uIDragger;
        [SerializeField] private InventoryInputHandler inventoryInputHandler;
        [SerializeField, Min(0.1f)] private float layoutRetryInterval = 1f;
        [SerializeField, Min(1f)] private float messageSeconds = 5f;
        [SerializeField, Min(1f)] private float hintSeconds = 8f;

        private InventoryTester tester;
        private EventDrivenInventoryProxy eventDrivenInventoryProxy;
        private MapGenerator generator;
        private ObjectSystem objectSystem;
        private InfoManager infoManager;
        private WorldRegistry worldRegistry;
        private RavineLogger logger;
        private PlayerEntity player;
        private EventBus playerEventBus;
        private WorldEditFeedback feedback;
        private DamageFlash damageFlash;
        private HudMessage hudMessage;
        private ColdHintPresenter coldHint;
        private UIInventorySlot[] uiSlots;
        private bool layoutDirty;
        private double nextLayoutSend;
        private ulong layoutSequence;
        public SlotKind[] SlotKinds { get; private set; }
        public IInventoryItemInfo FindItem(string id) => infoManager.FindInfo(id);
        private readonly List<PendingPlace> pendingPlaces = new();
        private readonly Dictionary<(long Position, byte Level), PendingPickUp> pendingPickUps = new();
        private readonly PickUpReservation pickUpReservation = new();

        private struct PendingPickUp
        {
            public IInventoryItemInfo Info;
            public int Amount;
        }

        private struct PendingPlace
        {
            public UIInventorySlot Cell;
            public IInventoryItem Item;
            public long Position;
            public byte Level;
        }

        public bool HasItem(InventoryItemInfo info) => 
            info != null && eventDrivenInventoryProxy.HasItem(info.id);

        public void SetUp(ISetAble.Callback callback)
        {            
            logger = ServiceLocator.GetService<RavineLogger>();
            generator = ServiceLocator.GetService<MapGenerator>();
            objectSystem = ServiceLocator.GetService<ObjectSystem>();
            worldRegistry = ServiceLocator.GetService<WorldRegistry>();

            var slotList = new List<UIInventorySlot>();
            var uiSlot = GetComponentsInChildren<UIInventorySlot>();
            for (int i = 0; i < uiSlot.Length; i++) AddUniqueSlot(slotList, uiSlot[i]);
            for (int i = 0; i < activeCells.Length; i++)
            {
                if (activeCells[i] == null) continue;
                activeCells[i].SetKind(SlotKind.Hotbar);
                AddUniqueSlot(slotList, activeCells[i]);
            }
            var craftCells = craftService.CraftCells;
            for (int i = 0; i < craftCells.Count; i++)
            {
                if (craftCells[i] == null) continue;
                craftCells[i].SetKind(SlotKind.Craft);
                AddUniqueSlot(slotList, craftCells[i]);
            }
            if (craftService.ResultCell != null)
            {
                craftService.ResultCell.SetKind(SlotKind.CraftResult);
                AddUniqueSlot(slotList, craftService.ResultCell);
            }

            var kinds = new SlotKind[slotList.Count];
            for (int i = 0; i < kinds.Length; i++) kinds[i] = slotList[i].Kind;
            SlotKinds = kinds;

            eventDrivenInventoryProxy = new EventDrivenInventoryProxy(kinds);
            ServiceLocator.Register(eventDrivenInventoryProxy);
            ServiceLocator.Register<IPlacementSource>(this);
            ServiceLocator.Register<IInventoryLayoutRules>(this);
            ServiceLocator.Register<IInventoryDrain>(this);
            ServiceLocator.Register<IInventoryGrant>(this);

            infoManager = new InfoManager(dataItems);
            uiSlots = slotList.ToArray();
            tester = new InventoryTester(uiSlots, infoManager, eventDrivenInventoryProxy);
            feedback = new WorldEditFeedback(generator);
            damageFlash = new DamageFlash();
            hudMessage = new HudMessage();
            coldHint = new ColdHintPresenter(hudMessage, hintSeconds);
            

            eventDrivenInventoryProxy.OnInventoryStateChangedEventOnce += OnInventoryStateChanged;
            ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
            ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;
            if (WorldAuthority.TryGetLocalClientId(out ulong localId) && ServiceLocator.Players.TryGetPlayerById(localId, out AEntity local))
                OnPlayerRegistered(local);

            callback?.Invoke();
        }

        private void OnPlayerRegistered(AEntity candidate)
        {
            if (player != null || !WorldAuthority.TryGetLocalClientId(out ulong localId) || candidate is not PlayerEntity local ||
                local.IsDisposed || local.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;
            player = local;
            inventoryInputHandler.RegisterInput(local);
            uIDragger.SetUp(eventDrivenInventoryProxy, local.GetEntityComponent<MainComponent>(), local);
            craftService.SetUp(infoManager, eventDrivenInventoryProxy, local);
            LoadInventoryDataAsync(local).Forget();
        }

        private void OnPlayerUnregistered(AEntity candidate)
        {
            if (!ReferenceEquals(player, candidate)) return;
            UnbindPlayer();
        }

        private void UnbindPlayer()
        {
            if (player == null) return;
            player = null;
            layoutDirty = false;
            layoutSequence = 0;
            if (playerEventBus != null)
            {
                playerEventBus.Unsubscribe<PlaceEvent>(PlaceObjectEvent);
                playerEventBus.Unsubscribe<PickUpEvent>(PickUpEvent);
                playerEventBus.Unsubscribe<PlaceResultEvent>(OnPlaceResult);
                playerEventBus.Unsubscribe<PickUpResultEvent>(OnPickUpResult);
                playerEventBus.Unsubscribe<OwnerDamagedEvent>(OnOwnerDamaged);
                playerEventBus.Unsubscribe<BodyChangedEvent>(OnBodyChanged);
                playerEventBus = null;
            }
            inventoryInputHandler.UnregisterInput();
            uIDragger.BreakUp();
            craftService.BreakUp();
            pendingPickUps.Clear();
            pendingPlaces.Clear();
            pickUpReservation.Clear();
            tester.SetDataFromSerializableList(Array.Empty<SerializableInventorySlot>());
        }

        private static void AddUniqueSlot(List<UIInventorySlot> list, UIInventorySlot slot)
        {
            if (!list.Contains(slot)) list.Add(slot);
        }

        private async UniTaskVoid LoadInventoryDataAsync(PlayerEntity playerData)
        {
            try
            {
                await UniTask.WaitUntil(() => !ReferenceEquals(player, playerData) || playerData.IsDisposed || playerData.ProfileInventoryReady, cancellationToken: destroyCancellationToken);
                if (!ReferenceEquals(player, playerData) || playerData.IsDisposed) return;
                if (playerData.IsRemoteOwner)
                {
                    if (playerData.ProfileHasInventoryLayout)
                        tester.SetDataFromSerializableList(playerData.ProfileInventory);
                    else if (!tester.SetLegacyData(playerData.ProfileInventory))
                    {
                        logger.LogError("[UIInventory] Legacy inventory does not fit the available storage");
                        return;
                    }
                }
                else
                {
                    var state = worldRegistry.GetCurrentState();
                    if (!(state.starterKitIssued ?? state.cycleCount >= 1))
                    {
                        tester.FillSlots(true);
                        worldRegistry.UpdateState(s =>
                        {
                            s.starterKitIssued = true;
                            s.inventory = tester.Serialize();
                        });
                        await worldRegistry.SaveCurrentWorldAsync();
                        logger.LogInfo("[UIInventory] Начальное состояние сохранено");
                    }
                    else
                    {
                        tester.SetDataFromSerializableList(playerData.ProfileInventory ?? state.inventory);
                    }
                }

                if (!ReferenceEquals(player, playerData) || playerData.IsDisposed) return;
                if (playerData.IsRemoteOwner) layoutDirty = true;
                playerEventBus = playerData.GetEntityComponent<EventBusComponent>().EventBus;
                playerEventBus.Subscribe<PlaceEvent>(PlaceObjectEvent);
                playerEventBus.Subscribe<PickUpEvent>(PickUpEvent);
                playerEventBus.Subscribe<PlaceResultEvent>(OnPlaceResult);
                playerEventBus.Subscribe<PickUpResultEvent>(OnPickUpResult);
                playerEventBus.Subscribe<OwnerDamagedEvent>(OnOwnerDamaged);
                playerEventBus.Subscribe<BodyChangedEvent>(OnBodyChanged);
            }
            catch (Exception ex)
            {
                logger.LogError($"[UIInventory] Ошибка загрузки инвентаря: {ex.Message}");
            }
        }

        private bool TryGetActiveCell(out UIInventorySlot cell)
        {
            int index = inventoryInputHandler.ActiveCellIndex - 1;
            if (index < 0 || index >= activeCells.Length)
            {
                cell = null;
                return false;
            }

            cell = activeCells[index];
            return cell != null && cell.slot != null && !cell.slot.isEmpty;
        }

        public bool HasPlaceableInActiveCell() =>
            TryGetActiveCell(out UIInventorySlot cell) && cell.slot.item.info.isPlaceable;

        private ObjectInfo GetActivePlaceableInfo()
        {
            if (!TryGetActiveCell(out UIInventorySlot cell)) return null;
            IInventoryItemInfo itemInfo = cell.slot.item.info;
            if (!itemInfo.isPlaceable || itemInfo.prefab == null) return null;
            return objectSystem.TryGetIdByPrefab(itemInfo.prefab, out int placeId) ? objectSystem.GetInfo(placeId) : null;
        }

        public int ActivePlaceableObjectId
        {
            get
            {
                ObjectInfo info = GetActivePlaceableInfo();
                return info != null ? info.Id : -1;
            }
        }

        public int ActivePlaceableLevels
        {
            get
            {
                ObjectInfo info = GetActivePlaceableInfo();
                return info != null ? Mathf.Max(1, info.Levels) : 1;
            }
        }


        public object ActivePlaceable =>
            TryGetActiveCell(out UIInventorySlot cell) && cell.slot.item.info.isPlaceable ? cell.slot.item : null;

        private void PlaceObjectEvent(AEntity entity, PlaceEvent e)
        {
            if (!TryGetActiveCell(out UIInventorySlot cell)) return;

            InventorySlot slot = cell.slot;
            IInventoryItem item = slot.item;
            if (!item.info.isPlaceable) return;

            if (!objectSystem.TryGetIdByPrefab(item.info.prefab, out int placeId))
            {
                logger.LogWarning($"[UIInventory] Нет ObjectInfo для префаба предмета {item.info.id}");
                return;
            }

            int reserved = 0;
            foreach (PendingPlace pending in pendingPlaces)
                if (pending.Item == item) reserved++;
            if (reserved >= slot.amount) return;

            pendingPlaces.Add(new PendingPlace { Cell = cell, Item = item, Position = e.Position, Level = e.Level });
            if (!player.RequestPlace(e.Position, placeId, e.Level))
                pendingPlaces.RemoveAt(pendingPlaces.Count - 1);
        }

        private void OnOwnerDamaged(AEntity entity, OwnerDamagedEvent e) => damageFlash?.Show();

        private void OnBodyChanged(AEntity entity, BodyChangedEvent e) => hudMessage?.Show(HudText.Succession(e.Heir, e.Cause), messageSeconds);

        private void PlayEditSound(SFXType type, long position)
        {
            if (generator == null) return;
            SFXSystem.Instance?.PlayRandom(type, generator.GetRealPosition(position));
        }

        private void OnPlaceResult(AEntity entity, PlaceResultEvent e)
        {
            if (e.Ok) PlayEditSound(SFXType.DropItem, e.Position);
            else feedback?.Refused(e.Position, WorldEditFeedback.ReasonOf(e.Edit, e.Placement));
            if (pendingPlaces.Count == 0) return;

            PendingPlace pending = pendingPlaces[0];
            pendingPlaces.RemoveAt(0);
            if (!e.Ok)
            {
                logger.LogInfo($"[UIInventory] Размещение в {Position2Int.UnpackToVector(e.Position)} отклонено: {(WorldEditResult)e.Edit}/{(PlacementResult)e.Placement}");
                return;
            }
            if (pending.Position != e.Position || pending.Level != e.Level) return;

            InventorySlot slot = pending.Cell.slot;
            if (slot == null || slot.item != pending.Item) return;

            eventDrivenInventoryProxy.ConsumeFromSlot(this, slot, 1);
        }

        private void OnInventoryStateChanged(object sender)
        {
            if (player == null) return;
            craftService.OnInventoryCraftCheck(sender);
            if (player.IsRemoteOwner) { layoutDirty = true; layoutSequence = 0; nextLayoutSend = 0; }
            SaveInventory();
        }

        private void LateUpdate()
        {
            coldHint?.Tick(player, Time.unscaledTimeAsDouble);
            if (!layoutDirty || player == null || !player.IsRemoteOwner || !player.ProfileInventoryReady ||
                Time.unscaledTimeAsDouble < nextLayoutSend) return;
            if (player.IsInventoryLayoutAcknowledged(layoutSequence)) { layoutDirty = false; return; }
            nextLayoutSend = Time.unscaledTimeAsDouble + layoutRetryInterval;
            layoutSequence = player.RequestInventoryLayout(tester.Serialize());
        }

        private void PickUpEvent(AEntity entity, PickUpEvent e)
        {
            if (pendingPickUps.ContainsKey((e.Position, e.Level))) return;
            if (!generator.TryGetObject(e.Position, e.Level, out ObjectInstInfo objectInstInfo)) return;

            ObjectInfo data = objectSystem.GetInfo(objectInstInfo.PrefabID);
            if (data == null || data.InventoryItemInfo == null) return;

            IInventoryItemInfo info = data.InventoryItemInfo;
            int amount = objectInstInfo.Amount;
            if (!pickUpReservation.TryReserve(info, amount, eventDrivenInventoryProxy.FreeRoomFor(info))) return;

            pendingPickUps.Add((e.Position, e.Level), new PendingPickUp { Info = info, Amount = amount });
            if (!player.RequestPickUp(e.Position, e.Level))
            {
                pendingPickUps.Remove((e.Position, e.Level));
                pickUpReservation.Release(info, amount);
            }
        }

        private void OnPickUpResult(AEntity entity, PickUpResultEvent e)
        {
            if (pendingPickUps.Remove((e.Position, e.Level), out PendingPickUp pendingPickUp))
                pickUpReservation.Release(pendingPickUp.Info, pendingPickUp.Amount);
            if (!e.Ok)
            {
                feedback?.Refused(e.Position, WorldEditFeedback.PickUpRefusal);
                return;
            }
            PlayEditSound(SFXType.PickupItem, e.Position);

            ObjectInfo data = objectSystem.GetInfo(e.PrefabId);
            if (data == null || data.InventoryItemInfo == null) return;

            IInventoryItem item = infoManager.GetInventoryItemByInfo(data.InventoryItemInfo, e.Amount);

            if (!eventDrivenInventoryProxy.TryToAdd(this, item))
            {
                logger.LogWarning($"[UIInventory] Нет места для {data.InventoryItemInfo.id}, подобранный предмет потерян");
                return;
            }

            if (feedback != null && TryFindSlotRect(data.InventoryItemInfo.id, out RectTransform target))
                feedback.FlyIcon(e.Position, data.InventoryItemInfo.spriteIcon, target);
        }

        private bool TryFindSlotRect(string itemId, out RectTransform rect)
        {
            rect = null;
            if (uiSlots == null) return false;

            for (int i = 0; i < uiSlots.Length; i++)
            {
                UIInventorySlot candidate = uiSlots[i];
                if (candidate == null || candidate.rectTransform == null || candidate.slot == null || candidate.slot.isEmpty) continue;
                if (candidate.Kind != SlotKind.Bag && candidate.Kind != SlotKind.Hotbar) continue;
                if (!candidate.gameObject.activeInHierarchy || candidate.slot.item.info.id != itemId) continue;

                rect = candidate.rectTransform;
                return true;
            }
            return false;
        }

        private void SaveInventory()
        {
            if (player != null && player.IsRemoteOwner) return;
            try
            {   
                worldRegistry.UpdateState(state =>
                {
                    state.inventory = tester.Serialize();
                });
            }
            catch (Exception ex)
            {
                logger.LogError($"[UIInventory] Ошибка сохранения инвентаря: {ex.Message}");
            }
        }

        public bool TryGrant(IInventoryItemInfo info, int amount)
        {
            if (info is not InventoryItemInfo concrete || infoManager == null || eventDrivenInventoryProxy == null) return false;
            IInventoryItem item = infoManager.GetInventoryItemByInfo(concrete, amount);
            return item != null && eventDrivenInventoryProxy.TryToAdd(this, item);
        }

        public SerializableInventorySlot[] DrainAll()
        {
            if (tester == null) return Array.Empty<SerializableInventorySlot>();
            var items = tester.Serialize();
            tester.SetDataFromSerializableList(Array.Empty<SerializableInventorySlot>());
            return items;
        }

        public void BreakUp(ISetAble.Callback callback)
        {
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
            ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
            UnbindPlayer();
            feedback?.Dispose();
            feedback = null;
            damageFlash?.Dispose();
            damageFlash = null;
            hudMessage?.Dispose();
            hudMessage = null;
            coldHint = null;

            ServiceLocator.Services.Unregister<IPlacementSource>(this);
            ServiceLocator.Services.Unregister<IInventoryLayoutRules>(this);
            ServiceLocator.Services.Unregister<IInventoryDrain>(this);
            ServiceLocator.Services.Unregister<IInventoryGrant>(this);
            eventDrivenInventoryProxy.OnInventoryStateChangedEventOnce -= OnInventoryStateChanged;
            eventDrivenInventoryProxy.Dispose();

            callback?.Invoke();
        }
    }
}
