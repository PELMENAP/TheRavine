using UnityEngine;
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
            View.generateVisualContent += DrawCorners;
            item = new UIInventoryItem();
            item.Build(View);
            if (Kind.IsEquipment()) placeholder = UiKit.TextKey(View, key, "inventory-placeholder");
            else if (key != null) UiKit.Text(View, key, "inventory-key");
            Refresh();
        }

        private void DrawCorners(MeshGenerationContext ctx)
        {
            var pen = ctx.painter2D;
            Color ink = View.resolvedStyle.color;
            // Neutral grid lines are translucent. All interaction colours are opaque.
            bool active = ink.a >= 1f;
            float edge = active ? 1f : 0.5f;
            float length = active ? 9f : 5f;
            pen.strokeColor = ink;
            pen.lineWidth = edge * 2f;
            pen.BeginPath();
            void Corner(float x, float y, float dx, float dy)
            {
                pen.MoveTo(new Vector2(x, y + dy * length));
                pen.LineTo(new Vector2(x, y));
                pen.LineTo(new Vector2(x + dx * length, y));
            }
            float right = View.layout.width - edge;
            float bottom = View.layout.height - edge;
            Corner(edge, edge, 1, 1);
            Corner(right, bottom, -1, -1);
            if (active)
            {
                Corner(right, edge, -1, 1);
                Corner(edge, bottom, 1, -1);
            }
            pen.Stroke();
        }

        public void SetSlot(InventorySlot newSlot, int index)
        {
            slot = newSlot;
            this.index = index;
        }

        public void Refresh()
        {
            bool filled = slot != null && !slot.isEmpty;
            View?.EnableInClassList("inventory-filled", filled);
            if (placeholder != null) UiKit.Show(placeholder, !filled);
            if (slot != null) item?.Refresh(slot);
        }
    }
}
