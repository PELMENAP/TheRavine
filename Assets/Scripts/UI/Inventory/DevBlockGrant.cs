#if UNITY_EDITOR || UNITY_ASSERTIONS || UNITY_ENABLE_CHECKS
using System;
using System.Collections.Generic;

namespace TheRavine.Inventory
{
    public static class DevBlockGrant
    {
        public const string ItemId = "SolidBlock";
        public static readonly string[] ItemIds = { ItemId, "SolidBlock2x1x1", "SolidBlock2x2x2" };

        public static int Missing(int target, int present) => target > present ? target - present : 0;

        public static int TopUp(EventDrivenInventoryProxy inventory, object sender, IInventoryItemInfo info, Func<int, IInventoryItem> create, int target, InventorySlot preferred = null)
        {
            if (inventory == null || info == null || create == null) return 0;
            int missing = Missing(target, inventory.GetItemAmount(info.id));
            if (missing == 0) return 0;

            int left = Fill(inventory, sender, info, create, preferred, missing);
            IReadOnlyList<InventorySlot> slots = inventory.Slots;
            for (int i = 0; i < slots.Count && left > 0; i++)
                if (slots[i].kind == SlotKind.Hotbar) left = Fill(inventory, sender, info, create, slots[i], left);
            for (int i = 0; i < slots.Count && left > 0; i++)
                if (slots[i].kind == SlotKind.Bag) left = Fill(inventory, sender, info, create, slots[i], left);
            return missing - left;
        }

        private static int Fill(EventDrivenInventoryProxy inventory, object sender, IInventoryItemInfo info, Func<int, IInventoryItem> create, InventorySlot slot, int left)
        {
            if (left <= 0 || slot == null || !slot.kind.IsStorage()) return left;

            int room = slot.isEmpty ? info.maxItemsInInventorySlot : slot.itemId == info.id ? slot.capacity - slot.amount : 0;
            if (room <= 0) return left;

            int take = Math.Min(room, left);
            IInventoryItem item = create(take);
            return item != null && inventory.TryToAddSlot(sender, slot, item) ? left - take : left;
        }
    }
}
#endif
