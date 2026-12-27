using UnityEngine;
using UnityEngine.UIElements;
using static UiKit;

namespace TheRavine.Inventory
{
    public sealed partial class UIInventory
    {
        private UiLayer view, hud;
        private VisualElement backdrop;
        public bool IsOpen { get; private set; }

        private void BuildView()
        {
            Retire(GetComponentInParent<Canvas>(true));
            view = new UiLayer("Inventory", 50);
            hud = new UiLayer("Overlay", 480);
            var root = view.Root;
            var sheet = Resources.Load<StyleSheet>("UI/Craft");
            if (sheet != null) root.styleSheets.Add(sheet);
            backdrop = Box(root, "window-backdrop");
            var frame = Window(backdrop, "inventory");
            var header = Box(frame, "ui-row");
            Text(header, "ИНВЕНТАРЬ", "section-title");
            Box(header, "ui-grow");
            Press(header, "Закрыть", inventoryInputHandler.Toggle);
            var body = Box(frame, "inventory-body");
            var grid = Scroll(body);
            var detail = Scroll(body);
            detail.AddToClassList("inventory-detail");
            var equip = Box(grid, "ui-row");
            var bag = Box(grid, "ui-row");
            var readout = Box(grid, "inventory-readout");
            var craft = Box(grid, "ui-row");
            var actions = Box(grid, "inventory-actions");
            var analysis = Box(grid, "ui-row");
            var bar = Box(root, "inventory-bar");
            foreach (var cell in uiSlots)
            {
                if (cell.Kind == SlotKind.Hotbar) continue;
                if (cell.Kind.IsEquipment()) cell.Build(equip, "zone-equip", cell.Kind.ToString());
                else if (cell.Kind == SlotKind.Bag) cell.Build(bag, "zone-bag");
                else if (cell.Kind == SlotKind.Craft) cell.Build(craft, "zone-craft");
                else cell.Build(analysis, "zone-analysis");
            }
            for (int i = 0; i < activeCells.Length; i++)
            {
                if (activeCells[i] == null) continue;
                int number = i + 1;
                activeCells[i].Build(bar, "zone-pouch", number.ToString());
                activeCells[i].View.RegisterCallback<ClickEvent>(_ =>
                {
                    if (!IsOpen && TouchButton.IsTouchControl()) inventoryInputHandler.Select(number);
                });
            }

            uIDragger.Build(root, detail, this);
            craftService.Build(readout, actions);
            inventoryInputHandler.ShownChanged += ShowInventory;
            inventoryInputHandler.OnActiveCellChanged += SelectCell;
            ShowInventory(false);
        }

        private void ShowInventory(bool open)
        {
            IsOpen = open;
            Show(backdrop, open);
            if (!open) uIDragger.Cancel();
            craftService.Show(open);
            SelectCell(inventoryInputHandler.ActiveCellIndex);
            foreach (var slot in activeCells)
                if (slot != null) slot.View.pickingMode = open || TouchButton.IsTouchControl() ? PickingMode.Position : PickingMode.Ignore;
        }

        private void SelectCell(int number)
        {
            for (int i = 0; i < activeCells.Length; i++)
                if (activeCells[i] != null) activeCells[i].View.EnableInClassList("inventory-selected", number == i + 1);
        }

        private void ReleaseView()
        {
            if (view == null) return;
            inventoryInputHandler.ShownChanged -= ShowInventory;
            inventoryInputHandler.OnActiveCellChanged -= SelectCell;
            view?.Dispose();
            hud?.Dispose();
            view = hud = null;
        }
    }
}
