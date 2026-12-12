using System;
using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public static class InventoryMirror
    {
        public static int DepositUnits(byte result) => result == (byte)FuelDepositResult.Ok ? 1 : 0;

        public static int EatUnits(byte result) => result == (byte)EatResult.Ok ? 1 : 0;

        public static int Consume(EventDrivenInventoryProxy proxy, object sender, string itemId, int amount)
        {
            if (proxy == null || itemId == null || amount <= 0) return 0;

            var slots = proxy.Slots;
            int left = amount;
            for (int i = slots.Count - 1; i >= 0 && left > 0; i--)
            {
                InventorySlot slot = slots[i];
                if (slot.isEmpty || slot.itemId != itemId) continue;
                int take = Math.Min(slot.amount, left);
                if (proxy.ConsumeFromSlot(sender, slot, take, false)) left -= take;
            }

            int taken = amount - left;
            if (taken > 0) proxy.NotifyStateChanged(sender);
            return taken;
        }
    }
}
