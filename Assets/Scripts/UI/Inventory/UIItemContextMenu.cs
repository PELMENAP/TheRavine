using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.EntityControl;
using TheRavine.InventoryElements;

namespace TheRavine.Inventory
{
    public class UIItemContextMenu : MonoBehaviour
    {
        private VisualElement root, panel, controls;
        private Button useButton, splitButton, unequipButton, apartButton;
        private Label amountText;
        private Vector2 anchor;

        private EventDrivenInventoryProxy inventory;
        private AEntity entity;
        private UIInventory owner;
        private UIInventorySlot target;
        private int splitAmount;
        private IInventoryItem selected;
        private InventorySlot SelectedSlot => selected != null && ReferenceEquals(target?.slot?.item, selected) ? target.slot : null;
        public bool IsOpen => target != null;

        public void Build(VisualElement parent)
        {
            root = parent;
            panel = UiKit.Window(root, "inventory-popup");
            useButton = UiKit.PressKey(panel, "inventory.use", OnUse);
            apartButton = UiKit.PressKey(panel, "inventory.dismantle", OnTakeApart);
            unequipButton = UiKit.PressKey(panel, "inventory.unequip", OnUnequip);
            controls = UiKit.Box(panel, "ui-row");
            UiKit.Press(controls, "−", OnAmountMinus);
            amountText = UiKit.Text(controls, "1");
            UiKit.Press(controls, "+", OnAmountPlus);
            splitButton = UiKit.PressKey(panel, "inventory.split", OnSplit);
            panel.RegisterCallback<GeometryChangedEvent>(_ => Clamp());
            root.RegisterCallback<GeometryChangedEvent>(_ => Clamp());
            root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!IsOpen || panel.worldBound.Contains(e.position)) return;
                Close();
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(e =>
            {
                if (!IsOpen || e.keyCode != KeyCode.Escape) return;
                e.StopImmediatePropagation();
                Close();
            }, TrickleDown.TrickleDown);
            Close();
        }

        public void SetUp(EventDrivenInventoryProxy inventory, AEntity entity, UIInventory owner)
        {
            this.inventory = inventory;
            this.entity = entity;
            this.owner = owner;
        }

        public void TearDown()
        {
            Close();
            inventory = null;
            entity = null;
            owner = null;
        }

        public void Open(UIInventorySlot slotUI, Vector2 screenPosition)
        {
            if (panel == null || inventory == null || slotUI == null) return;
            var slot = slotUI.slot;
            if (slot == null || slot.isEmpty) { Close(); return; }

            bool storage = slot.kind.IsStorage();
            bool canUse = storage && (slot.item is ItemClass itemClass && itemClass.IsUsable || CanUseByOwner(slot.item));
            bool canTakeApart = storage && slot.item != null && owner != null && owner.CanTakeApart(slot.item.info);
            bool canSplit = storage && slot.amount > 1;
            bool canUnequip = slot.kind.IsEquipment();
            if (!canUse && !canTakeApart && !canSplit && !canUnequip) { Close(); return; }

            target = slotUI;
            selected = slot.item;
            splitAmount = Mathf.Clamp(slot.amount / 2, 1, Mathf.Max(1, slot.amount - 1));

            UiKit.Show(useButton, canUse);
            UiKit.Show(apartButton, canTakeApart);
            UiKit.Show(splitButton, canSplit);
            UiKit.Show(controls, canSplit);
            UiKit.Show(unequipButton, canUnequip);
            SetSplitAmount(splitAmount);
            anchor = root.WorldToLocal(screenPosition);
            UiKit.Show(panel, true);
            panel.BringToFront();
            panel.focusable = true;
            panel.Focus();
            Clamp();
        }

        private void Clamp()
        {
            if (IsOpen && !float.IsNaN(panel.layout.width)) UiKit.Place(panel, root, anchor);
        }

        public void Close()
        {
            target = null;
            selected = null;
            UiKit.Show(panel, false);
        }

        private void OnAmountMinus() => SetSplitAmount(splitAmount - 1);
        private void OnAmountPlus() => SetSplitAmount(splitAmount + 1);

        private void SetSplitAmount(int value)
        {
            if (target == null || target.slot == null || target.slot.isEmpty) { Close(); return; }
            splitAmount = Mathf.Clamp(value, 1, Mathf.Max(1, target.slot.amount - 1));
            if (amountText != null) amountText.text = splitAmount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private bool CanUseByOwner(IInventoryItem item) =>
            item != null && owner != null && owner.CanUse(item.info);

        private void OnUse()
        {
            var slot = SelectedSlot;
            Close();
            if (slot == null || slot.isEmpty || inventory == null) return;
            if (slot.item is ItemClass itemClass && itemClass.IsUsable)
            {
                if (itemClass.TryUse(new UseContext { Entity = entity, Inventory = inventory }))
                    inventory.ConsumeFromSlot(this, slot, 1);
                return;
            }
            if (owner != null && owner.CanUse(slot.item.info)) owner.TryUse(slot);
        }

        private void OnTakeApart()
        {
            var slot = SelectedSlot;
            Close();
            if (slot == null || slot.isEmpty) return;
            if (owner != null) owner.TryTakeApart(slot.item.info, slot.quality);
        }

        private void OnSplit()
        {
            var slot = SelectedSlot;
            int amount = splitAmount;
            Close();
            if (slot == null || inventory == null) return;
            inventory.TrySplit(this, slot, amount, out _);
        }

        private void OnUnequip()
        {
            var slot = SelectedSlot;
            Close();
            if (slot == null || inventory == null) return;
            inventory.TryUnequip(this, slot);
        }
    }
}
