using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.InventoryElements;
using TheRavine.Lore;

namespace TheRavine.Inventory
{
    public class UIDragger : MonoBehaviour
    {
        [SerializeField] private UIInventory _uiInventory;
        [SerializeField] private UIItemContextMenu contextMenu;
        [SerializeField] private ItemDescriptionRules _rules = new();
        [SerializeField, Min(0)] private float dragThreshold = 6f;
        private Vector2 pressPoint;
        private bool dragging;
        private EventDrivenInventoryProxy inventoryModel;
        private ItemDescriptionRegistry descriptionRegistry;
        private MainComponent playerMainComponent;
        private VisualElement root;
        private Image ghost, image;
        private Label text, title, stack;
        private ScrollView inspection;
        private UIInventorySlot selected;
        private IInventoryItem inspected, pressedItem;
        private ItemQuality inspectedQuality;
        private int shownAmount;
        private UIInventorySlot source, destination;
        private int pointer = -1;

        public void Build(VisualElement root, ScrollView detail, UIInventory owner)
        {
            this.root = root;
            _uiInventory = owner;
            inspection = detail;
            var summary = UiKit.Box(detail, "inventory-summary");
            image = UiKit.Add(summary, new Image { scaleMode = ScaleMode.ScaleToFit }, "inventory-preview");
            var caption = UiKit.Box(summary, "inventory-caption");
            title = UiKit.Text(caption, "", "inventory-name");
            stack = UiKit.Text(caption, "", "inventory-amount");
            text = UiStyle.Reading(UiKit.Text(detail, "", "reading"));
            ghost = UiKit.Add(root, new Image { pickingMode = PickingMode.Ignore }, "inventory-ghost");
            UiKit.Show(ghost, false);
            if (contextMenu == null) contextMenu = gameObject.AddComponent<UIItemContextMenu>();
            contextMenu.Build(root);
            root.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerMoveEvent>(Move);
            root.RegisterCallback<PointerUpEvent>(Up);
            root.RegisterCallback<PointerCancelEvent>(e => { if (pointer == e.pointerId) Cancel(); });
            root.RegisterCallback<PointerCaptureOutEvent>(e => { if (pointer == e.pointerId) Cancel(); });
        }

        public void SetUp(EventDrivenInventoryProxy inventoryModel, MainComponent playerMainComponent, AEntity entity = null)
        {
            var describer = new ItemDescriber(new ExpertiseKnowledgeSource(_rules), _rules, new FolkloreMemory(), RavineRandom.RangeInt);
            descriptionRegistry = new ItemDescriptionRegistry()
                .WithQuality(HudText.Quality)
                .WithDescriber(describer, new ItemLoreRepository(new ResourcesLoreSource(), _rules.cacheSize));
            this.inventoryModel = inventoryModel;
            this.playerMainComponent = playerMainComponent;
            contextMenu.SetUp(inventoryModel, entity, _uiInventory);
        }

        public void RefreshInspection(UIInventorySlot fallback)
        {
            Inspect(selected?.slot?.isEmpty == false ? selected : fallback);
        }

        private void Inspect(UIInventorySlot cell)
        {
            if (selected != cell)
            {
                selected?.View.RemoveFromClassList("inventory-inspected");
                selected = cell;
                selected?.View.AddToClassList("inventory-inspected");
                inspection.scrollOffset = Vector2.zero;
            }
            var item = cell?.slot?.item;
            if (item == null)
            {
                inspected = null;
                image.sprite = null;
                UiKit.Show(image, false);
                UiKit.Set(title, Loc.Get("inventory.no_items"));
                UiKit.Set(text, "");
                UiKit.Set(stack, "");
                return;
            }
            if (inspected != item || !inspectedQuality.Equals(cell.slot.quality))
            {
                inspected = item;
                inspectedQuality = cell.slot.quality;
                shownAmount = -1;
                UiKit.Set(title, string.IsNullOrEmpty(item.info.title) ? item.info.id : item.info.title, 80);
                image.sprite = item.info.infoSprite != null ? item.info.infoSprite : item.info.spriteIcon;
                UiKit.Show(image, image.sprite != null);
                UiKit.Set(text, descriptionRegistry.Get(item, playerMainComponent.GetClientID(), playerMainComponent.GetPlayerContext()), 2048);
            }
            if (shownAmount == cell.slot.amount) return;
            shownAmount = cell.slot.amount;
            UiKit.Set(stack, $"{shownAmount} / {cell.slot.capacity}");
        }

        private void Down(PointerDownEvent e)
        {
            if (pointer >= 0 || contextMenu.IsOpen || inventoryModel == null || !_uiInventory.IsOpen || e.button != 0 && e.button != 1) return;
            if ((e.target as VisualElement)?.userData is not UIInventorySlot cell || cell.slot == null || cell.slot.isEmpty) return;
            Inspect(cell);
            if (e.button == 1)
            {
                contextMenu.Open(cell, e.position);
                return;
            }
            source = cell;
            pressedItem = cell.slot.item;
            pointer = e.pointerId;
            root.CapturePointer(pointer);
            pressPoint = e.position;
            e.StopPropagation();
        }

        private void Position(Vector2 position)
        {
            Vector2 local = root.WorldToLocal(position);
            ghost.style.left = local.x;
            ghost.style.top = local.y;
        }

        private void Move(PointerMoveEvent e)
        {
            if (pointer != e.pointerId) return;
            if (!dragging)
            {
                if (((Vector2)e.position - pressPoint).sqrMagnitude < dragThreshold * dragThreshold) return;
                if (!ReferenceEquals(source.slot?.item, pressedItem)) { Cancel(); return; }
                dragging = true;
                ghost.sprite = source.slot.item.info.spriteIcon;
                UiKit.Show(ghost, true);
            }
            Position(e.position);
            var over = root.panel.Pick(e.position)?.userData as UIInventorySlot;
            SetDestination(over == source ? null : over);
        }

        private void SetDestination(UIInventorySlot next)
        {
            if (destination == next) return;
            destination?.View.RemoveFromClassList("inventory-drop");
            destination = next;
            destination?.View.AddToClassList("inventory-drop");
        }

        private void Up(PointerUpEvent e)
        {
            if (pointer != e.pointerId || source == null) return;
            if (!ReferenceEquals(source.slot?.item, pressedItem)) { Cancel(); return; }
            bool moved = dragging;
            var from = source;
            var to = root.panel.Pick(e.position)?.userData as UIInventorySlot;
            Cancel();
            if (to == null || from.slot.isEmpty) return;
            if (to == from)
            {
                if (!moved && e.pointerType == UnityEngine.UIElements.PointerType.touch) contextMenu.Open(from, e.position);
                return;
            }
            if (moved && inventoryModel.TransitFromSlotToSlot(this, from.slot, to.slot)) Inspect(to);
        }

        public void HideInspection()
        {
            Cancel();
            selected?.View.RemoveFromClassList("inventory-inspected");
            selected = null;
            inspected = null;
        }

        public bool DismissChild()
        {
            if (pointer < 0 && !contextMenu.IsOpen) return false;
            Cancel();
            return true;
        }

        public void Cancel()
        {
            SetDestination(null);
            int id = pointer;
            pointer = -1;
            source = null;
            pressedItem = null;
            dragging = false;
            if (id >= 0 && root.HasPointerCapture(id)) root.ReleasePointer(id);
            UiKit.Show(ghost, false);
            contextMenu.Close();
        }

        public void BreakUp()
        {
            Cancel();
            contextMenu.TearDown();
            inventoryModel = null;
            playerMainComponent = null;
            Inspect(null);
        }
    }
}
