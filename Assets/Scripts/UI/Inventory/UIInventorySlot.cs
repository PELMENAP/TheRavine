using UnityEngine.UIElements;

namespace TheRavine.InventoryElements
{
    public sealed class UIInventorySlot
    {
        public VisualElement View { get; private set; }

        private UIInventoryItem item;
        private Label placeholder;
        public InventorySlot slot { get; private set; }
        public int index { get; private set; }
        public SlotKind Kind { get; }

        public UIInventorySlot(SlotKind kind) => Kind = kind;

        public void Build(VisualElement parent, string zone, string key = null)
        {
            View = UiKit.Box(parent, "inventory-slot");
            View.userData = this;
            View.AddToClassList(zone);
            UiKit.Brackets(View);
            item = new UIInventoryItem();
            item.Build(View);
            if (Kind.IsEquipment()) placeholder = UiKit.Text(View, key, "inventory-placeholder");
            else if (key != null) UiKit.Text(View, key, "inventory-key");
            Refresh();
        }

        public void SetSlot(InventorySlot newSlot, int index)
        {
            slot = newSlot;
            this.index = index;
        }

        public void Refresh()
        {
            if (placeholder != null) UiKit.Show(placeholder, slot == null || slot.isEmpty);
            if (slot != null) item?.Refresh(slot);
        }
    }
}
