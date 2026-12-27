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
        private EventDrivenInventoryProxy inventoryModel;
        private ItemDescriptionRegistry descriptionRegistry;
        private MainComponent playerMainComponent;
        private VisualElement root;
        private Image ghost, image;
        private Label text, title;
        private UIInventorySlot source;
        private int pointer = -1;

        public void Build(VisualElement root, VisualElement detail, UIInventory owner)
        {
            this.root = root;
            _uiInventory = owner;
            image = UiKit.Add(detail, new Image(), "inventory-preview");
            title = UiKit.Text(detail, "");
            text = UiStyle.Reading(UiKit.Text(detail, "", "reading"));
            ghost = UiKit.Add(root, new Image { pickingMode = PickingMode.Ignore }, "inventory-ghost");
            UiKit.Show(ghost, false);
            if (contextMenu == null) contextMenu = gameObject.AddComponent<UIItemContextMenu>();
            contextMenu.Build(root);
            root.RegisterCallback<PointerDownEvent>(Down);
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

        private void Down(PointerDownEvent e)
        {
            if (pointer >= 0 || inventoryModel == null || !_uiInventory.IsOpen || e.button != 0 && e.button != 1) return;
            if ((e.target as VisualElement)?.userData is not UIInventorySlot cell || cell.slot == null || cell.slot.isEmpty) return;
            var item = cell.slot.item;
            UiKit.Set(title, item.info.title, 80);
            image.sprite = item.info.infoSprite;
            UiKit.Set(text, descriptionRegistry.Get(item, playerMainComponent.GetClientID(), playerMainComponent.GetPlayerContext()), 2048);
            if (e.button == 1)
            {
                contextMenu.Open(cell, e.position);
                return;
            }
            source = cell;
            pointer = e.pointerId;
            root.CapturePointer(pointer);
            ghost.sprite = item.info.spriteIcon;
            Position(e.position);
            UiKit.Show(ghost, true);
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
            if (pointer == e.pointerId) Position(e.position);
        }

        private void Up(PointerUpEvent e)
        {
            if (pointer != e.pointerId || source == null) return;
            var from = source;
            var to = root.panel.Pick(e.position)?.userData as UIInventorySlot;
            Cancel();
            if (to == null || from.slot.isEmpty) return;
            if (to == from)
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) contextMenu.Open(from, e.position);
                return;
            }
            inventoryModel.TransitFromSlotToSlot(this, from.slot, to.slot);
            from.Refresh();
            to.Refresh();
        }

        public void Cancel()
        {
            int id = pointer;
            pointer = -1;
            source = null;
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
            image.sprite = null;
            UiKit.Set(text, "");
            UiKit.Set(title, "");
        }
    }
}
