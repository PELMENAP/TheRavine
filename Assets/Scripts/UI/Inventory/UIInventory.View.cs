using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.InventoryElements;
using static UiKit;

namespace TheRavine.Inventory
{
    public sealed partial class UIInventory
    {
        private UiLayer view, hud;
        private SeasonWheel wheel;
        private VisualElement backdrop, figure;
        private Label load;
        private SlotMask worn;
        private int stored;
        public bool IsOpen { get; private set; }

        private void BuildView()
        {
            view = new UiLayer("Inventory", 50);
            hud = new UiLayer("Overlay", 480);
            hud.Root.Add(wheel = new SeasonWheel());
            var root = view.Root;
            var sheet = Resources.Load<StyleSheet>("UI/Craft");
            if (sheet != null) root.styleSheets.Add(sheet);
            backdrop = Box(root, "window-backdrop");
            var stage = Box(backdrop, "inventory-stage");
            var frame = Window(stage, "inventory");
            var header = Box(frame, "inventory-header");
            TextKey(header, "inventory.inventory", "inventory-title");
            load = Text(header, "", "inventory-load");
            Box(header, "ui-grow");
            if (!TouchButton.IsTouchControl())
                TextKey(header, "inventory.lmb_inspect_rmb_actions", "inventory-hint");
            PressKey(header, "inventory.close", inventoryInputHandler.Toggle);

            var body = Box(frame, "inventory-body");
            var left = Scroll(body, "inventory-left");
            var equipment = Section(left, "inventory.artifacts", "zone-equip", SlavicMotifs.RuneKind.Shield, "inventory.armour");
            var suit = Box(equipment, "inventory-suit");
            var artifacts = Box(suit, "inventory-artifacts");
            figure = Box(suit, "inventory-figure");
            figure.pickingMode = PickingMode.Ignore;
            figure.generateVisualContent += DrawFigure;
            var armor = Box(suit, "inventory-armor");
            var pockets = Section(left, "inventory.pockets", "zone-pouch", SlavicMotifs.RuneKind.Seed);
            var pouch = Box(pockets, "inventory-grid");

            var center = Box(body, "inventory-center");
            var crafting = Section(center, "inventory.craft", "zone-craft", SlavicMotifs.RuneKind.Loom);
            var bench = Box(crafting, "inventory-bench");
            var craft = Box(bench, "inventory-grid");
            var actions = Box(bench, "inventory-actions");
            var readout = Box(crafting, "inventory-readout");
            Show(readout, false);
            var returns = Box(crafting, "inventory-returns");
            TextKey(returns, "inventory.take", "inventory-hint");
            // Keep ingredient targets in reach while scrolling through the backpack.
            var storageView = Scroll(center, "inventory-storage");
            var bag = Box(Section(storageView, "inventory.backpack", "zone-bag", SlavicMotifs.RuneKind.Bag), "inventory-grid");

            var right = Box(body, "inventory-right");
            var inspection = Section(right, "inventory.inspect", "zone-analysis", SlavicMotifs.RuneKind.Eye);
            var detail = Scroll(inspection, "inventory-detail");

            // The final storage slots were a separate two-row pocket in the original layout.
            int bagCount = 0;
            foreach (var cell in uiSlots) if (cell.Kind == SlotKind.Bag) bagCount++;
            int firstPocket = bagCount > pocketSlots ? bagCount - pocketSlots : bagCount;
            Show(pockets, firstPocket < bagCount);
            int storage = 0;
            foreach (var cell in uiSlots)
            {
                if (cell.Kind == SlotKind.Hotbar) continue;
                if (cell.Kind == SlotKind.Artifact) cell.Build(artifacts, "zone-equip", "+");
                else if (cell.Kind.IsEquipment()) cell.Build(armor, "zone-equip", ArmorName(cell.Kind));
                else if (cell.Kind == SlotKind.Bag)
                {
                    bool pocket = storage++ >= firstPocket;
                    cell.Build(pocket ? pouch : bag, pocket ? "zone-pouch" : "zone-bag");
                }
                else if (cell.Kind == SlotKind.Craft) cell.Build(craft, "zone-craft");
                else cell.Build(returns, "zone-craft");
            }

            var bar = Box(root, "inventory-bar");
            bar.pickingMode = PickingMode.Ignore;
            for (int i = 0; i < activeCells.Length; i++)
            {
                int number = i + 1;
                activeCells[i].Build(bar, "zone-pouch", number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                activeCells[i].View.RegisterCallback<ClickEvent>(_ =>
                {
                    if (!IsOpen && TouchButton.IsTouchControl()) inventoryInputHandler.Select(number);
                });
            }

            stage.RegisterCallback<GeometryChangedEvent>(e =>
            {
                bool portrait = e.newRect.height > e.newRect.width;
                if (portrait != frame.ClassListContains("inventory--portrait"))
                {
                    frame.EnableInClassList("inventory--portrait", portrait);
                    if (portrait) center.BringToFront();
                    else center.PlaceBehind(right);
                }
                Fit(frame, stage);
            });
            frame.RegisterCallback<GeometryChangedEvent>(_ => Fit(frame, stage));
            root.RegisterCallback<GeometryChangedEvent>(_ => Fit(bar, root));
            bar.RegisterCallback<GeometryChangedEvent>(_ => Fit(bar, root));

            uIDragger.Build(root, detail, this);
            craftService.Build(readout, actions, returns, uiSlots);
            inventoryInputHandler.DismissChild = uIDragger.DismissChild;
            inventoryInputHandler.ShownChanged += ShowInventory;
            inventoryInputHandler.OnActiveCellChanged += SelectCell;
            ShowInventory(false);
            Loc.Watch(load, () =>
            {
                stored = -1;
                if (IsOpen) RefreshInspection();
            });
        }

        private static VisualElement Section(VisualElement parent, string title, string zone, SlavicMotifs.RuneKind rune, string second = null)
        {
            var section = Box(parent, "inventory-section");
            section.AddToClassList(zone);
            var heading = Box(section, "inventory-heading");
            var group = Box(heading, "inventory-heading-group");
            Emblem(group, "inventory-rune", ctx =>
                SlavicMotifs.DrawRune(ctx, ctx.visualElement.contentRect, rune,
                    ctx.visualElement.resolvedStyle.color));
            TextKey(group, title, "inventory-category");
            if (second != null) TextKey(heading, second, "inventory-category");
            return section;
        }

        private static void Fit(VisualElement element, VisualElement area)
        {
            if (!(element.layout.width > 0 && element.layout.height > 0 && area.layout.width > 0 && area.layout.height > 0)) return;
            float scale = Mathf.Min(1f, Mathf.Min(area.layout.width / element.layout.width, area.layout.height / element.layout.height));
            element.style.scale = new Scale(new Vector3(scale, scale, 1));
        }

        private static string ArmorName(SlotKind kind) => kind switch
        {
            SlotKind.Head => "inventory.head",
            SlotKind.Chest => "hints.body_2",
            SlotKind.Legs => "inventory.legs",
            SlotKind.Boots => "inventory.feet",
            _ => ""
        };

        private void ShowInventory(bool open)
        {
            IsOpen = open;
            if (hudMessage != null) hudMessage.InventoryOwner = open ? inventoryInputHandler : null;
            Show(backdrop, open);
            if (!open) uIDragger.HideInspection();
            craftService.Show(open);
            SelectCell(inventoryInputHandler.ActiveCellIndex);
            var picking = open || TouchButton.IsTouchControl() ? PickingMode.Position : PickingMode.Ignore;
            foreach (var slot in activeCells) slot.View.pickingMode = picking;
            if (open)
            {
                stored = -1;
                RefreshInspection();
            }
        }

        private void RefreshInspection()
        {
            if (!IsOpen) return;
            int used = 0, total = 0;
            SlotMask equipped = SlotMask.None;
            UIInventorySlot first = null;
            foreach (var cell in uiSlots)
            {
                if (cell.Kind.IsStorage()) total++;
                if (cell.slot == null || cell.slot.isEmpty) continue;
                first ??= cell;
                if (cell.Kind.IsStorage()) used++;
                if (cell.Kind.IsEquipment()) equipped |= cell.Kind.ToMask();
            }
            if (stored != used)
            {
                stored = used;
                Set(load, Loc.Format("inventory.used", used, total));
            }
            if (worn != equipped)
            {
                worn = equipped;
                figure.MarkDirtyRepaint();
            }
            int index = inventoryInputHandler.ActiveCellIndex - 1;
            if (index >= 0 && index < activeCells.Length && activeCells[index].slot?.isEmpty == false)
                first = activeCells[index];
            uIDragger.RefreshInspection(first);
        }

        // Each part lights up from the equipped slot, including changes made by the context menu.
        private void DrawFigure(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            Color ink = figure.resolvedStyle.color;
            float unit = Mathf.Min(figure.contentRect.width / 24, figure.contentRect.height / 52);
            Vector2 origin = figure.contentRect.center - new Vector2(12, 26) * unit;

            void Block(SlotMask part, float shade, int x, int y, int width, int height)
            {
                Color color = ink;
                color.a *= (worn & part) == 0 ? shade * 0.32f : shade;
                pen.fillColor = color;
                pen.BeginPath();
                pen.MoveTo(origin + new Vector2(x, y) * unit);
                pen.LineTo(origin + new Vector2(x + width, y) * unit);
                pen.LineTo(origin + new Vector2(x + width, y + height) * unit);
                pen.LineTo(origin + new Vector2(x, y + height) * unit);
                pen.ClosePath();
                pen.Fill();
            }

            Block(SlotMask.Head, 1, 8, 2, 8, 1);
            Block(SlotMask.Head, 1, 7, 3, 10, 4);
            Block(SlotMask.Head, 0.7f, 8, 7, 8, 4);
            Block(SlotMask.Head, 0.5f, 10, 11, 4, 2);
            Block(SlotMask.Chest, 1, 6, 13, 12, 5);
            Block(SlotMask.Chest, 0.8f, 7, 18, 10, 9);
            Block(SlotMask.Chest, 1, 11, 16, 2, 2);
            Block(SlotMask.Chest, 1, 10, 18, 4, 2);
            Block(SlotMask.Chest, 1, 11, 20, 2, 2);
            Block(SlotMask.Chest, 0.5f, 7, 27, 10, 2);
            Block(SlotMask.Legs, 0.9f, 7, 29, 10, 4);
            for (int side = 0; side < 2; side++)
            {
                Block(SlotMask.Chest, 0.9f, 3 + side * 15, 14, 3, 7);
                Block(SlotMask.Chest, 0.6f, 2 + side * 17, 21, 3, 9);
                Block(SlotMask.Legs, 0.8f, 7 + side * 6, 33, 4, 11);
                Block(SlotMask.Boots, 0.7f, 7 + side * 6, 44, 4, 4);
                Block(SlotMask.Boots, 1, 5 + side * 8, 48, 6, 2);
            }
        }

        private void SelectCell(int number)
        {
            for (int i = 0; i < activeCells.Length; i++)
                activeCells[i].View.EnableInClassList("inventory-selected", number == i + 1);
        }

        private void ReleaseView()
        {
            if (view == null) return;
            inventoryInputHandler.DismissChild = null;
            inventoryInputHandler.ShownChanged -= ShowInventory;
            inventoryInputHandler.OnActiveCellChanged -= SelectCell;
            view?.Dispose();
            hud?.Dispose();
            view = hud = null;
        }
    }
}
