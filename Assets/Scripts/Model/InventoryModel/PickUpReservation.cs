using System.Collections.Generic;

namespace TheRavine.Inventory
{
    public sealed class PickUpReservation
    {
        private readonly Dictionary<IInventoryItemInfo, int> reserved = new();

        public int Reserved(IInventoryItemInfo info)
        {
            reserved.TryGetValue(info, out int current);
            return current;
        }

        // A free storage slot can back only one pending item id.
        public int Available(IInventoryItemInfo info, EventDrivenInventoryProxy inventory)
        {
            if (info == null || info.maxItemsInInventorySlot <= 0) return 0;
            int empty = inventory.FreeSlots;
            int available = inventory.FreeRoomFor(info);
            foreach (var pair in reserved)
            {
                if (pair.Key.id == info.id)
                {
                    available -= pair.Value;
                    continue;
                }
                int capacity = pair.Key.maxItemsInInventorySlot;
                int partial = inventory.FreeRoomFor(pair.Key) - empty * capacity;
                int overflow = pair.Value - partial;
                if (overflow > 0) available -= (1 + (overflow - 1) / capacity) * info.maxItemsInInventorySlot;
            }
            return System.Math.Max(0, available);
        }

        public bool TryReserve(IInventoryItemInfo info, int amount, int freeRoom)
        {
            if (info == null || amount <= 0 || info.maxItemsInInventorySlot <= 0) return false;
            reserved.TryGetValue(info, out int current);
            if (freeRoom < amount || current > freeRoom - amount) return false;
            reserved[info] = current + amount;
            return true;
        }

        public void Release(IInventoryItemInfo info, int amount)
        {
            if (info == null || !reserved.TryGetValue(info, out int current)) return;
            int left = current - amount;
            if (left > 0) reserved[info] = left;
            else reserved.Remove(info);
        }

        public void Clear()
        {
            reserved.Clear();
        }
    }
}
