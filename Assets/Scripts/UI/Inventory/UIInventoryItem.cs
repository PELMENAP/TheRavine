using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.InventoryElements
{
    public sealed class UIInventoryItem
    {
        private Image icon;
        private Label amount;
        private VisualElement notch;
        private bool flawed;
        private int shownAmount = -1;
        public IInventoryItem item { get; private set; }

        public void Build(VisualElement parent)
        {
            icon = UiKit.Add(parent, new Image { pickingMode = PickingMode.Ignore }, "inventory-icon");
            amount = UiKit.Text(parent, "", "inventory-count");
            notch = UiKit.Box(parent, "inventory-notch");
            notch.pickingMode = PickingMode.Ignore;
            flawed = false;
            shownAmount = -1;
            UiKit.Show(notch, false);
            UiKit.Show(amount, false);
        }

        public void Refresh(InventorySlot slot)
        {
            if (icon == null) return;
            item = slot.isEmpty ? null : slot.item;
            Sprite sprite = item?.info.spriteIcon;
            if (icon.sprite != sprite) icon.sprite = sprite;
            Mark(slot.isEmpty ? ItemQuality.Sound : slot.quality);
            if (shownAmount == slot.amount) return;
            shownAmount = slot.amount;
            UiKit.Show(amount, shownAmount > 1);
            if (shownAmount > 1) UiKit.Set(amount, shownAmount.ToString());
        }

        public void Mark(ItemQuality quality)
        {
            bool showFlaw = !quality.IsSound;
            if (icon == null || flawed == showFlaw) return;
            flawed = showFlaw;
            icon.EnableInClassList("inventory-flawed", flawed);
            UiKit.Show(notch, flawed);
        }
    }
}
