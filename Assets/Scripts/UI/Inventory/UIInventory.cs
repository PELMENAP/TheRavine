using System.Threading;
using UnityEngine;
using UnityEngine.UIElements;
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
using TheRavine.SFX.Audio;

namespace TheRavine.Inventory
{
    public sealed partial class UIInventory : MonoBehaviour, ISetAble, IPlacementSource, IInventoryLayoutRules, IInventoryDrain, IInventoryGrant
    {
        [SerializeField] private List<SlotKind> slotKinds = DefaultSlotKinds();
        [SerializeField, Min(0)] private int pocketSlots = 10;
        [SerializeField] private DataItems dataItems;
        [SerializeField] private CraftService craftService;
        [SerializeField] private UIDragger uIDragger;
        [SerializeField] private InventoryInputHandler inventoryInputHandler;
        [SerializeField, Min(0.1f)] private float layoutRetryInterval = 1f;
        [SerializeField, Min(1f)] private float messageSeconds = 5f;
        [SerializeField, Min(1f)] private float hintSeconds = 8f;
        [SerializeField, Min(0.5f)] private float ageMessageSeconds = 2.5f;
        [SerializeField, Range(0f, 1f)] private float ageMature = 0.30f;
        [SerializeField, Range(0f, 1f)] private float ageOld = 0.70f;
        [SerializeField, Range(0f, 1f)] private float ageNearLimit = 0.90f;
        [SerializeField, Min(0.5f)] private float actMessageSeconds = 1.5f;
        [SerializeField] private MineBarStyle mineBarStyle = MineBarStyle.Default;
        [SerializeField] private NestZoneCueSettings nestCue = NestZoneCueSettings.Default;
        [SerializeField] private WellbeingSettings wellbeingSettings = WellbeingSettings.Default;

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
        private MineBar mineBar;
        private HudMessage hudMessage;
        private ColdHintPresenter coldHint;
        private AgeMilestonePresenter ageMilestone;
        private ColonyCuePresenter colonyCue;
        private WellbeingPresenter wellbeing;
        private ColonyActPresenter colonyAct;
        private UIInventorySlot[] uiSlots, activeCells;
        private bool layoutDirty;
        private double nextLayoutSend;
        private ulong layoutSequence;
        public SlotKind[] SlotKinds { get; private set; }
        public IInventoryItemInfo FindItem(string id) => infoManager.FindInfo(id);
        private readonly List<PendingPlace> pendingPlaces = new();
        private readonly Dictionary<(long Position, byte Level), PendingPickUp> pendingPickUps = new();
        private readonly PickUpReservation pickUpReservation = new();
        private readonly SpendReservation spendReservation = new();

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

        private CancellationToken sessionToken;

        public UniTask SetUpAsync(CancellationToken token)
        {
            sessionToken = token;
            logger = ServiceLocator.GetService<RavineLogger>();
            generator = ServiceLocator.GetService<MapGenerator>();
            objectSystem = ServiceLocator.GetService<ObjectSystem>();
            worldRegistry = ServiceLocator.GetService<WorldRegistry>();

            SlotKinds = slotKinds.ToArray();
            uiSlots = Array.ConvertAll(SlotKinds, kind => new UIInventorySlot(kind));
            activeCells = Array.FindAll(uiSlots, cell => cell.Kind == SlotKind.Hotbar);
            eventDrivenInventoryProxy = new EventDrivenInventoryProxy(SlotKinds);
            if (!ServiceLocator.Register(eventDrivenInventoryProxy) ||
                !ServiceLocator.Register<IPlacementSource>(this) ||
                !ServiceLocator.Register<IInventoryLayoutRules>(this) ||
                !ServiceLocator.Register<IInventoryDrain>(this) ||
                !ServiceLocator.Register<IInventoryGrant>(this))
                throw new InvalidOperationException("Duplicate inventory services");

            infoManager = new InfoManager(dataItems);
            tester = new InventoryTester(uiSlots, infoManager, eventDrivenInventoryProxy);
            // The server needs slot layout rules, but has no local HUD or input.
            if (!GraphicsDeviceAvailability.HasDevice) return UniTask.CompletedTask;
            BuildView();
            var worldCues = UiFocus.GameplayLayer(hud.Root);
            feedback = new WorldEditFeedback(generator, worldCues);
            damageFlash = new DamageFlash(hud.Root);
            mineBar = new MineBar(in mineBarStyle, worldCues);
            EventJournal.Clear();
            hudMessage = new HudMessage(hud.Root);
            coldHint = new ColdHintPresenter(hudMessage, hintSeconds);
            ageMilestone = new AgeMilestonePresenter(hudMessage, ageMessageSeconds, new[] { ageMature, ageOld, ageNearLimit });
            colonyCue = new ColonyCuePresenter(in nestCue);
            wellbeing = new WellbeingPresenter(in wellbeingSettings);
            colonyAct = new ColonyActPresenter(hudMessage, actMessageSeconds);
            

            eventDrivenInventoryProxy.OnInventoryStateChangedEventOnce += OnInventoryStateChanged;
            ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
            ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;
            if (WorldAuthority.TryGetLocalClientId(out ulong localId) && ServiceLocator.Players.TryGetPlayerById(localId, out AEntity local))
                return BindPlayerAsync(local);

            return UniTask.CompletedTask;
        }

        private void OnPlayerRegistered(AEntity candidate) => BindPlayerAsync(candidate).Forget();

        private async UniTask BindPlayerAsync(AEntity candidate)
        {
            if (player != null || !WorldAuthority.TryGetLocalClientId(out ulong localId) || candidate is not PlayerEntity local ||
                local.IsDisposed || local.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;
            player = local;
            inventoryInputHandler.RegisterInput(local, activeCells.Length);
            uIDragger.SetUp(eventDrivenInventoryProxy, local.GetEntityComponent<MainComponent>(), local);
            craftService.SetUp(infoManager, eventDrivenInventoryProxy, objectSystem, local, OnCraftOutcome, OnCraftForeseen);
            await LoadInventoryDataAsync(local);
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
                playerEventBus.Unsubscribe<DepositResultEvent>(OnDepositResult);
                playerEventBus.Unsubscribe<EatResultEvent>(OnEatResult);
                playerEventBus.Unsubscribe<CraftResultEvent>(OnCraftResult);
                playerEventBus.Unsubscribe<ThingBrokeEvent>(OnThingBroke);
                playerEventBus.Unsubscribe<TakeApartResultEvent>(OnTakenApart);
                playerEventBus.Unsubscribe<ForageResultEvent>(OnForageResult);
                playerEventBus.Unsubscribe<DeedEvent>(OnDeed);
                playerEventBus.Unsubscribe<MarketResultEvent>(OnMarketResult);
                playerEventBus.Unsubscribe<MarketGoodsEvent>(OnMarketGoods);
                playerEventBus.Unsubscribe<PlaceBlueprintResultEvent>(OnBlueprintResult);
                playerEventBus.Unsubscribe<PickUpResultEvent>(OnPickUpResult);
                playerEventBus.Unsubscribe<MineEvent>(OnMine);
                playerEventBus.Unsubscribe<OwnerDamagedEvent>(OnOwnerDamaged);
                playerEventBus.Unsubscribe<BuildResultEvent>(OnBuildResult);
                playerEventBus.Unsubscribe<MarkResultEvent>(OnMarkResult);
                playerEventBus.Unsubscribe<NothingHeldEvent>(OnNothingHeld);
                playerEventBus.Unsubscribe<RestResultEvent>(OnRestResult);
                playerEventBus.Unsubscribe<CourtResultEvent>(OnCourtResult);
                playerEventBus.Unsubscribe<CourtOutcomeEvent>(OnCourtOutcome);
                playerEventBus.Unsubscribe<BodyChangedEvent>(OnBodyChanged);
                playerEventBus = null;
            }
            wellbeing?.Reset();
            mineBar?.Hide();
            ResetArtifactEffects(player);
            inventoryInputHandler.UnregisterInput();
            uIDragger.BreakUp();
            craftService.BreakUp();
            pendingPickUps.Clear();
            pendingPlaces.Clear();
            pickUpReservation.Clear();
            spendReservation.Clear();
            tester.SetDataFromSerializableList(Array.Empty<SerializableInventorySlot>());
        }

        // Indices in existing profiles follow the former Inventory hierarchy, then the hotbar.
        private static List<SlotKind> DefaultSlotKinds()
        {
            var kinds = new List<SlotKind> { SlotKind.CraftResult };
            Add(SlotKind.Craft, CraftMix.MaxParts);
            Add(SlotKind.CraftSpare, 8 - CraftMix.MaxParts);
            Add(SlotKind.Bag, 50);
            Add(SlotKind.Artifact, 8);
            kinds.Add(SlotKind.Head);
            kinds.Add(SlotKind.Chest);
            kinds.Add(SlotKind.Legs);
            kinds.Add(SlotKind.Boots);
            Add(SlotKind.Bag, 10);
            Add(SlotKind.Hotbar, 8);
            return kinds;

            void Add(SlotKind kind, int count)
            {
                for (int i = 0; i < count; i++) kinds.Add(kind);
            }
        }

        private async UniTask LoadInventoryDataAsync(PlayerEntity playerData)
        {
            await UniTask.WaitUntil(() => !ReferenceEquals(player, playerData) || playerData.IsDisposed || playerData.ProfileInventoryReady ||
                playerData.ProfileFailed, cancellationToken: sessionToken);
            if (playerData.ProfileFailed) throw new InvalidOperationException("Профиль игрока недоступен");
            if (!ReferenceEquals(player, playerData) || playerData.IsDisposed) return;
            if (playerData.IsRemoteOwner)
            {
                if (playerData.ProfileHasInventoryLayout)
                    tester.SetDataFromSerializableList(playerData.ProfileInventory);
                else if (!tester.SetLegacyData(playerData.ProfileInventory))
                {
                    throw new InvalidOperationException("Недостаточно места для старого инвентаря");
                }
            }
            else if (worldRegistry.HasLoadedWorld)
            {
                var state = worldRegistry.GetCurrentState();
                if (state.starterKitIssued != true)
                {
                    // Bootstrap persists this together with the profile once the population is ready.
                    worldRegistry.PrepareStarterInventory(tester.Serialize());
                }
                else
                {
                    tester.SetDataFromSerializableList(worldRegistry.StarterSavePending
                        ? state.inventory : playerData.ProfileInventory ?? state.inventory);
                }
            }

            if (!ReferenceEquals(player, playerData) || playerData.IsDisposed) return;
            if (playerData.IsRemoteOwner) layoutDirty = true;
            playerEventBus = playerData.GetEntityComponent<EventBusComponent>().EventBus;
            playerEventBus.Subscribe<PlaceEvent>(PlaceObjectEvent);
            playerEventBus.Subscribe<PickUpEvent>(PickUpEvent);
            playerEventBus.Subscribe<PlaceResultEvent>(OnPlaceResult);
            playerEventBus.Subscribe<DepositResultEvent>(OnDepositResult);
            playerEventBus.Subscribe<EatResultEvent>(OnEatResult);
            playerEventBus.Subscribe<CraftResultEvent>(OnCraftResult);
            playerEventBus.Subscribe<ThingBrokeEvent>(OnThingBroke);
            playerEventBus.Subscribe<TakeApartResultEvent>(OnTakenApart);
            playerEventBus.Subscribe<ForageResultEvent>(OnForageResult);
            playerEventBus.Subscribe<DeedEvent>(OnDeed);
            playerEventBus.Subscribe<MarketResultEvent>(OnMarketResult);
            playerEventBus.Subscribe<MarketGoodsEvent>(OnMarketGoods);
            playerEventBus.Subscribe<PlaceBlueprintResultEvent>(OnBlueprintResult);
            playerEventBus.Subscribe<PickUpResultEvent>(OnPickUpResult);
            playerEventBus.Subscribe<MineEvent>(OnMine);
            playerEventBus.Subscribe<OwnerDamagedEvent>(OnOwnerDamaged);
            playerEventBus.Subscribe<BodyChangedEvent>(OnBodyChanged);
            playerEventBus.Subscribe<BuildResultEvent>(OnBuildResult);
            playerEventBus.Subscribe<MarkResultEvent>(OnMarkResult);
            playerEventBus.Subscribe<NothingHeldEvent>(OnNothingHeld);
            playerEventBus.Subscribe<RestResultEvent>(OnRestResult);
            playerEventBus.Subscribe<CourtResultEvent>(OnCourtResult);
            playerEventBus.Subscribe<CourtOutcomeEvent>(OnCourtOutcome);
            craftService.OnInventoryCraftCheck(this);
            RefreshInspection();
            SyncEquipmentEffects();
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
            return cell.slot != null && !cell.slot.isEmpty;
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

        public int ActiveHeldObjectId
        {
            get
            {
                ObjectInfo info = GetActiveInfo();
                return HeldFlame.HasUse(info) ? info.Id : -1;
            }
        }

        public int ActiveFoodObjectId =>
            TryGetActiveCell(out UIInventorySlot cell) && TryResolveEdible(cell.slot.item.info, out int id) ? id : -1;

        public int ActiveSlotIndex => TryGetActiveCell(out UIInventorySlot cell) ? IndexOfSlot(cell.slot) : -1;
        private int IndexOfSlot(InventorySlot slot)
        {
            var slots = eventDrivenInventoryProxy.Slots;
            for (int i = 0; i < slots.Count; i++)
                if (ReferenceEquals(slots[i], slot)) return i;
            return -1;
        }

        public ItemQuality ActiveHeldQuality => TryGetActiveCell(out UIInventorySlot cell) ? cell.slot.quality : ItemQuality.Sound;

        public int ActiveMinerObjectId
        {
            get
            {
                ObjectInfo info = GetActiveInfo();
                return MiningLaw.IsTool(info) ? info.Id : -1;
            }
        }

        private ObjectInfo GetActiveInfo()
        {
            if (objectSystem == null || !TryGetActiveCell(out UIInventorySlot cell)) return null;
            GameObject prefab = cell.slot.item.info.prefab;
            return prefab != null && objectSystem.TryGetIdByPrefab(prefab, out int objectId) ? objectSystem.GetInfo(objectId) : null;
        }

        public bool HasRoomFor(int objectId, int amount)
        {
            IInventoryItemInfo info = objectSystem?.GetInfo(objectId)?.InventoryItemInfo;
            return info != null && amount <= pickUpReservation.Available(info, eventDrivenInventoryProxy);
        }

        private void OnMine(AEntity entity, MineEvent e)
        {
            if (!(e.Seconds > 0f) || !generator.TryGetObject(e.Position, e.Level, out ObjectInstInfo target))
            {
                mineBar?.Hide();
                return;
            }

            Vector3 top = target.Position;
            ObjectInfo info = objectSystem.GetInfo(target.PrefabID);
            if (info != null && generator.Settings != null)
            {
                CollisionShape shape = info.BakeCollision(MapGenerator.BuildScale, generator.Settings.levelHeight);
                top += new Vector3(shape.Offset.x, shape.Bottom + shape.Height, shape.Offset.y);
            }
            mineBar?.Show(top, e.Seconds);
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

        private void OnOwnerDamaged(AEntity entity, OwnerDamagedEvent e)
        {
            ChargePanel.Combat(messageSeconds);
            damageFlash?.Show();
            EventJournal.Add(HudText.Hurt);
        }

        private void OnBodyChanged(AEntity entity, BodyChangedEvent e)
        {
            ageMilestone?.Reset();
            colonyCue?.Reset();
            wheel?.Succession();
            hudMessage?.Show(HudText.Succession(e.Heir, e.Cause), messageSeconds, rank: HudMessage.Priority.Danger);
        }

        private void PlayEditSound(SoundCue cue, long position, byte level, SoundSurface material)
        {
            var director = WorldSoundDirector.Instance;
            if (generator == null || director == null || !director.HasListener) return;
            int x = Position2Int.GetX(position), z = Position2Int.GetY(position);
            if (!generator.TrySampleHeightBilinear(x, z, out float height)) return;
            if (generator.Settings != null) height = LevelSpace.SnapY(height, level, generator.Settings.levelHeight);
            var request = SoundRequest.Create(cue, new Vector3(x, height, z))
                .WithSurface(material, level);
            director.Submit(in request);
        }

        private SoundSurface MaterialOf(IInventoryItemInfo info)
            => objectSystem.TryGetIdByPrefab(info.prefab, out int objectId)
                ? WorldContactAudio.MaterialOf(objectSystem.GetInfo(objectId))
                : SoundSurface.Unknown;

        private void OnPlaceResult(AEntity entity, PlaceResultEvent e)
        {
            if (e.Ok) PlayEditSound(SoundCue.PlaceBlock, e.Position, e.Level, pendingPlaces.Count > 0 ? MaterialOf(pendingPlaces[0].Item.info) : SoundSurface.Unknown);
            else feedback?.Refused(e.Position, WorldEditFeedback.ReasonOf(e.Edit, e.Placement));
            if (pendingPlaces.Count == 0) return;

            PendingPlace pending = pendingPlaces[0];
            pendingPlaces.RemoveAt(0);
            if (!e.Ok && e.Edit != (byte)WorldEditResult.FellApart)
            {
                logger.LogInfo($"[UIInventory] Размещение в {Position2Int.UnpackToVector(e.Position)} отклонено: {(WorldEditResult)e.Edit}/{(PlacementResult)e.Placement}");
                return;
            }
            if (pending.Position != e.Position || pending.Level != e.Level) return;

            // The server named the unit it took; the cell it was placed from gives it when it holds such a one.
            string id = pending.Item.info.id;
            var quality = new ItemQuality(e.Flaw, e.Defect);
            InventorySlot slot = pending.Cell.slot;
            if (slot != null && slot.Holds(id, quality)) eventDrivenInventoryProxy.ConsumeFromSlot(this, slot, 1);
            else InventoryMirror.Consume(eventDrivenInventoryProxy, this, id, 1, quality);
        }

        public int AvailableSound(int objectId)
        {
            if (objectSystem == null || eventDrivenInventoryProxy == null) return -1;
            string id = ItemIdOf(objectId);
            if (id == null) return -1;
            int held = eventDrivenInventoryProxy.GetItemAmount(id);
            int sound = ItemStocks.CountOf(eventDrivenInventoryProxy, id, ItemQuality.Sound);
            int low = 0, high = sound;
            while (low < high)
            {
                int middle = high - (high - low) / 2;
                if (spendReservation.FitsSound(id, middle, held, sound)) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        public bool TryReserveObjects(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts, bool sound = false)
        {
            if (eventDrivenInventoryProxy == null || objectSystem == null) return false;
            for (int i = 0; i < objectIds.Length; i++)
            {
                string id = ItemIdOf(objectIds[i]);
                if (id == null) return false;
                int held = eventDrivenInventoryProxy.GetItemAmount(id);
                if (sound
                    ? !spendReservation.FitsSound(id, counts[i], held, ItemStocks.CountOf(eventDrivenInventoryProxy, id, ItemQuality.Sound))
                    : !spendReservation.Fits(id, counts[i], held)) return false;
            }
            for (int i = 0; i < objectIds.Length; i++) spendReservation.Reserve(ItemIdOf(objectIds[i]), counts[i], sound);
            return true;
        }

        public void ReleaseObjects(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts, bool sound = false)
        {
            if (objectSystem == null) return;
            for (int i = 0; i < objectIds.Length; i++) spendReservation.Release(ItemIdOf(objectIds[i]), counts[i], sound);
        }

        private string ItemIdOf(int objectId) => objectSystem.GetInfo(objectId)?.InventoryItemInfo?.id;

        private void OnDepositResult(AEntity entity, DepositResultEvent e)
        {
            ReadOnlySpan<int> ids = stackalloc int[] { e.ObjectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            ReleaseObjects(ids, one);
            InventoryMirror.Consume(eventDrivenInventoryProxy, this, ItemIdOf(e.ObjectId), InventoryMirror.DepositUnits(e.Result),
                new ItemQuality(e.Flaw, e.Defect));
            colonyAct?.OnDeposit(e.Result);
        }

        private void OnMarketResult(AEntity entity, MarketResultEvent e)
        {
            if (e.Action == (byte)MarketAction.Ended) EventJournal.Add(MarketView.Refusal((MarketResult)e.Result));
            if (e.Reserved <= 0) return;
            ReadOnlySpan<int> ids = stackalloc int[] { e.ObjectId };
            ReadOnlySpan<int> counts = stackalloc int[] { e.Reserved };
            ReleaseObjects(ids, counts, true);
            InventoryMirror.Consume(eventDrivenInventoryProxy, this, ItemIdOf(e.ObjectId), e.Taken, ItemQuality.Sound);
        }

        private void OnMarketGoods(AEntity entity, MarketGoodsEvent e)
        {
            IInventoryItemInfo info = objectSystem.GetInfo(e.ObjectId)?.InventoryItemInfo;
            if (info != null && !TryGrant(info, e.Amount))
                logger.LogWarning($"[UIInventory] Нет места для {info.id} с биржи × {e.Amount}");
        }

        public bool CanUse(IInventoryItemInfo info) => TryResolveEdible(info, out _);

        public bool TryUse(InventorySlot slot)
        {
            if (player == null || slot == null || slot.isEmpty || !TryResolveEdible(slot.item.info, out int id)) return false;
            int index = IndexOfSlot(slot);
            return index >= 0 && player.RequestEat(id, index, slot.quality);
        }

        public bool CanTakeApart(IInventoryItemInfo info) => TryResolveProduct(info, out _);

        public bool TryTakeApart(IInventoryItemInfo info, ItemQuality quality) =>
            player != null && TryResolveProduct(info, out int objectId) && player.RequestTakeApart(objectId, quality);

        private bool TryResolveProduct(IInventoryItemInfo info, out int objectId)
        {
            objectId = -1;
            return info != null && info.prefab != null && objectSystem != null && SimulationRules.Frame.CraftEnabled &&
                objectSystem.TryGetIdByPrefab(info.prefab, out objectId) && CraftCatalog.For(objectSystem.infoRegistry).TryByResult(objectId, out _);
        }

        private bool TryResolveEdible(IInventoryItemInfo info, out int objectId)
        {
            objectId = -1;
            if (info == null || info.prefab == null || objectSystem == null) return false;
            return objectSystem.TryGetIdByPrefab(info.prefab, out objectId) && PlayerEating.IsEdible(objectSystem.GetInfo(objectId));
        }

        private void OnBuildResult(AEntity entity, BuildResultEvent e) => colonyAct?.OnBuild(e.Result);

        private void OnMarkResult(AEntity entity, MarkResultEvent e) => colonyAct?.OnMark(e.Kind, e.Ok);

        private void OnNothingHeld(AEntity entity, NothingHeldEvent e) => colonyAct?.OnNothingHeld();

        private void OnRestResult(AEntity entity, RestResultEvent e) => colonyAct?.OnRest(e.Result);

        private void OnCourtResult(AEntity entity, CourtResultEvent e) => colonyAct?.OnCourt(e.Result);

        private void OnCourtOutcome(AEntity entity, CourtOutcomeEvent e) => colonyAct?.OnBirth(e.Outcome);

        private void OnEatResult(AEntity entity, EatResultEvent e)
        {
            ReadOnlySpan<int> ids = stackalloc int[] { e.ObjectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            ReleaseObjects(ids, one);
            InventoryMirror.Consume(eventDrivenInventoryProxy, this, ItemIdOf(e.ObjectId), InventoryMirror.EatUnits(e.Result),
                new ItemQuality(e.Flaw, e.Defect), preferred: e.SourceSlot);
            if (e.Result != (byte)EatResult.Ok) hudMessage?.Show(HudText.EatRefusal(e.Result), messageSeconds);
        }

        private void OnCraftResult(AEntity entity, CraftResultEvent e)
        {
            Span<int> ids = stackalloc int[CraftMix.MaxParts];
            Span<int> counts = stackalloc int[CraftMix.MaxParts];
            int parts = Mathf.Min(e.Mix.Count, CraftMix.MaxParts);
            for (int i = 0; i < parts; i++)
            {
                ids[i] = e.Mix.IdAt(i);
                counts[i] = e.Mix.UnitsAt(i);
            }
            ReleaseObjects(ids[..parts], counts[..parts], true);
            if (!e.Outcome.Refused)
                for (int i = 0; i < parts; i++)
                    InventoryMirror.Consume(eventDrivenInventoryProxy, this, ItemIdOf(ids[i]), counts[i] - e.Returned.UnitsOf(ids[i]), ItemQuality.Sound, craftFirst: true);
            craftService.OnResult(in e.Outcome, e.Mix.TotalUnits, e.Returned.TotalUnits);
        }

        private void OnThingBroke(AEntity entity, ThingBrokeEvent e)
        {
            ObjectInfo info = objectSystem.GetInfo(e.ObjectId);
            if (info == null || info.InventoryItemInfo == null) return;
            InventoryMirror.Consume(eventDrivenInventoryProxy, this, info.InventoryItemInfo.id, 1, new ItemQuality(e.Flaw, e.Defect));
            hudMessage?.Show(HudText.WornOut(info.InventoryItemInfo.title, info.EmitsWhenHeld), messageSeconds);
        }

        private void OnTakenApart(AEntity entity, TakeApartResultEvent e)
        {
            ReadOnlySpan<int> ids = stackalloc int[] { e.ObjectId };
            ReadOnlySpan<int> one = stackalloc int[] { 1 };
            ReleaseObjects(ids, one);
            if (e.Refusal != CraftRefusal.None)
            {
                hudMessage?.Show(HudText.CraftRefusalText(e.Refusal), messageSeconds);
                UISoundSystem.Instance?.PlayDeny();
                return;
            }

            InventoryMirror.Consume(eventDrivenInventoryProxy, this, ItemIdOf(e.ObjectId), 1, e.Quality);
            for (int i = 0; i < e.Returned.Count && i < CraftMix.MaxParts; i++)
            {
                IInventoryItemInfo part = objectSystem.GetInfo(e.Returned.IdAt(i))?.InventoryItemInfo;
                int units = e.Returned.UnitsAt(i);
                if (part != null && units > 0 && !TryGrant(part, units))
                    logger.LogWarning($"[UIInventory] Нет места для {part.id} после разборки × {units}");
            }
            hudMessage?.Show(HudText.TakenApart(objectSystem.GetInfo(e.ObjectId)?.InventoryItemInfo?.title, e.Returned.TotalUnits), messageSeconds);
        }

        private void OnCraftForeseen(CraftOutcome expected)
        {
            CraftCatalog catalog = CraftCatalog.For(objectSystem.infoRegistry);
            if (!catalog.TryByNumber(expected.Number, out int index)) return;
            ref readonly CraftCatalog.Attractor recipe = ref catalog.At(index);
            hudMessage?.Show(HudText.Foreseen(objectSystem.GetInfo(recipe.ResultId)?.InventoryItemInfo?.title, expected.Match, in recipe), messageSeconds, false);
        }

        private void OnCraftOutcome(CraftOutcome outcome)
        {
            string text = HudText.CraftResult(in outcome, objectSystem.GetInfo(outcome.ResultId)?.InventoryItemInfo?.title, in SimulationRules.Frame);
            // The readout already says it beside the cells.
            if (!craftService.ReadoutShown) hudMessage?.Show(text, messageSeconds);
            else if (!outcome.Refused) EventJournal.Add(text);
        }

        private void OnForageResult(AEntity entity, ForageResultEvent e) => colonyAct?.OnForage(e.Result);

        private void OnDeed(AEntity entity, DeedEvent e)
        {
            hudMessage?.Show(ChronicleView.Recorded(e.Deed), messageSeconds);
            MusicSystem.Instance?.PlayDeed(ChronicleView.IsGreat(e.Deed));
        }

        private void OnBlueprintResult(AEntity entity, PlaceBlueprintResultEvent e)
        {
            BlueprintInfo blueprint = objectSystem.infoRegistry.GetBlueprint(e.BlueprintId);
            if (blueprint == null) return;

            Span<int> ids = stackalloc int[BlueprintInfo.CellCap];
            Span<int> counts = stackalloc int[BlueprintInfo.CellCap];
            int kinds = blueprint.Tally(blueprint.CellCount, ids, counts);
            ReleaseObjects(ids[..kinds], counts[..kinds]);

            // In threes: object id, quality key, units.
            for (int i = 0; e.Spent != null && i + 2 < e.Spent.Length; i += 3)
                InventoryMirror.Consume(eventDrivenInventoryProxy, this, ItemIdOf(e.Spent[i]), e.Spent[i + 2], ItemQuality.FromKey(e.Spent[i + 1]));
            if (e.Edit == (byte)WorldEditResult.FellApart) hudMessage?.Show(HudText.FellApart, messageSeconds);
        }

        private void OnInventoryStateChanged(object sender)
        {
            if (player == null) return;
            craftService.OnInventoryCraftCheck(sender);
            RefreshInspection();
            SyncEquipmentEffects();
            if (player.IsRemoteOwner) { layoutDirty = true; layoutSequence = 0; nextLayoutSend = 0; }
            SaveInventory();
        }

        private readonly HeldThing[] wornBuffer = new HeldThing[PlayerBody.MaxEquipmentSlots];

        private void SyncEquipmentEffects()
        {
            if (player == null || eventDrivenInventoryProxy == null || objectSystem == null) return;
            var slots = eventDrivenInventoryProxy.Slots;
            int count = 0;
            for (int i = 0; i < slots.Count && count < wornBuffer.Length; i++)
            {
                InventorySlot slot = slots[i];
                if (slot == null || slot.isEmpty || !slot.kind.IsEquipment()) continue;
                GameObject prefab = slot.item.info.prefab;
                if (prefab == null || !objectSystem.TryGetIdByPrefab(prefab, out int objectId)) continue;
                ObjectInfo info = objectSystem.GetInfo(objectId);
                if (info != null) wornBuffer[count++] = new HeldThing(info, slot.quality);
            }

            var span = new ReadOnlySpan<HeldThing>(wornBuffer, 0, count);
            EquipmentLoadout loadout = EquipmentLoadout.Combine(span);
            if (!player.IsRemoteOwner && player.Body != null)
            {
                player.Body.SetEquipment(span);
                player.Body.BindEquipmentBreak(OnEquipmentBroke);
            }
            ArtifactGating.Sync(in loadout, UiElements.State, SimulationRules.CameraSettings, out _, out _);
            player.GetEntityComponent<CameraComponent>()?.SetOptics(loadout.CameraFovDelta, loadout.CameraDistanceDelta);
        }

        private void OnEquipmentBroke(ObjectInfo info, ItemQuality quality)
        {
            if (info?.InventoryItemInfo == null || eventDrivenInventoryProxy == null) return;
            InventoryMirror.Consume(eventDrivenInventoryProxy, this, info.InventoryItemInfo.id, 1, quality);
            hudMessage?.Show(HudText.WornOut(info.InventoryItemInfo.title, false), messageSeconds);
        }

        private static void ResetArtifactEffects(PlayerEntity target)
        {
            ArtifactGating.Reset(UiElements.State, SimulationRules.CameraSettings, out _, out _);
            target?.GetEntityComponent<CameraComponent>()?.SetOptics(0f, 0f);
        }

        private void LateUpdate()
        {
            mineBar?.Tick();
            coldHint?.Tick(player, Time.unscaledTimeAsDouble);
            ageMilestone?.Tick(player, Time.unscaledTimeAsDouble);
            colonyCue?.Tick(player, Time.unscaledTimeAsDouble);
            wellbeing?.Tick(player, Time.unscaledTimeAsDouble);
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
            if (data == null || (data.IsFood && data.FoodKind == FoodKind.Large)) return;
            if (data.NeedsTool && !data.CanGather)
            {
                if (e.Aimed) feedback?.Refused(e.Position, WorldEditFeedback.ToolRefusal);
                return;
            }

            var skills = player.SkillGraph;
            var info = data.PickupStack(objectInstInfo.Amount, skills != null ? skills.Modifiers.GatherYield : 1f,
                false, out int amount);
            if (info == null) return;
            if (amount > pickUpReservation.Available(info, eventDrivenInventoryProxy) ||
                !pickUpReservation.TryReserve(info, amount, eventDrivenInventoryProxy.FreeRoomFor(info))) return;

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

            ObjectInfo data = objectSystem.GetInfo(e.PrefabId);
            SoundSurface material = WorldContactAudio.MaterialOf(data);
            PlayEditSound(material != SoundSurface.Unknown ? SoundCue.Break : SoundCue.Gather, e.Position, e.Level, material);
            if (data == null || data.InventoryItemInfo == null) return;

            IInventoryItem item = infoManager.GetInventoryItemByInfo(data.InventoryItemInfo, e.Amount);

            if (!eventDrivenInventoryProxy.TryToAdd(this, item))
            {
                logger.LogWarning($"[UIInventory] Нет места для {data.InventoryItemInfo.id}, подобранный предмет потерян");
                return;
            }

            if (feedback != null && TryFindSlotRect(data.InventoryItemInfo.id, out VisualElement target))
                feedback.FlyIcon(e.Position, data.InventoryItemInfo.spriteIcon, target);
        }

        private bool TryFindSlotRect(string itemId, out VisualElement rect)
        {
            rect = null;
            if (uiSlots == null) return false;

            for (int i = 0; i < uiSlots.Length; i++)
            {
                UIInventorySlot candidate = uiSlots[i];
                if (candidate == null || candidate.View == null || candidate.slot == null || candidate.slot.isEmpty) continue;
                if (candidate.Kind != SlotKind.Bag && candidate.Kind != SlotKind.Hotbar) continue;
                if ((!IsOpen && candidate.Kind != SlotKind.Hotbar) || candidate.slot.item.info.id != itemId) continue;

                rect = candidate.View;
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
            // Until the saved inventory is in (the bus is bound after it), a grant would be overwritten.
            if (info is not InventoryItemInfo concrete || infoManager == null || eventDrivenInventoryProxy == null || playerEventBus == null) return false;
            IInventoryItem item = infoManager.GetInventoryItemByInfo(concrete, amount);
            return item != null && eventDrivenInventoryProxy.TryToAdd(this, item);
        }

        public SerializableInventorySlot[] DrainAll()
        {
            if (tester == null) return Array.Empty<SerializableInventorySlot>();
            var items = tester.Serialize();
            craftService.Forget();
            tester.SetDataFromSerializableList(Array.Empty<SerializableInventorySlot>());
            return items;
        }

        public void BreakUp()
        {
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
            ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
            UnbindPlayer();
            feedback?.Dispose();
            feedback = null;
            damageFlash?.Dispose();
            damageFlash = null;
            mineBar?.Dispose();
            mineBar = null;
            hudMessage?.Dispose();
            hudMessage = null;
            ReleaseView();
            tester?.Dispose();
            coldHint = null;
            ageMilestone = null;
            colonyCue = null;
            colonyAct = null;
            KinObserver.Clear();

            ServiceLocator.Services.Unregister<IPlacementSource>(this);
            ServiceLocator.Services.Unregister<IInventoryLayoutRules>(this);
            ServiceLocator.Services.Unregister<IInventoryDrain>(this);
            ServiceLocator.Services.Unregister<IInventoryGrant>(this);
            if (eventDrivenInventoryProxy == null) return;
            ServiceLocator.Services.Unregister(eventDrivenInventoryProxy);
            eventDrivenInventoryProxy.OnInventoryStateChangedEventOnce -= OnInventoryStateChanged;
            eventDrivenInventoryProxy.Dispose();
            eventDrivenInventoryProxy = null;

        }
    }
}
