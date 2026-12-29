using System;
using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public static class InventoryMirror
    {
        public static int DepositUnits(byte result) => result == (byte)FuelDepositResult.Ok ? 1 : 0;

        public static int EatUnits(byte result) => result == (byte)EatResult.Ok ? 1 : 0;

        // The most flawed units first, as the server does.
        public static int Consume(EventDrivenInventoryProxy proxy, object sender, string itemId, int amount)
        {
            if (proxy == null || itemId == null || amount <= 0) return 0;

            int left = amount;
            while (left > 0 && ItemStocks.TryWorst(proxy, itemId, out ItemQuality quality))
            {
                int taken = Consume(proxy, sender, itemId, left, quality);
                if (taken <= 0) break;
                left -= taken;
            }
            return amount - left;
        }

        // The units the server named.
        public static int Consume(EventDrivenInventoryProxy proxy, object sender, string itemId, int amount, ItemQuality quality, int preferred = -1, bool craftFirst = false)
        {
            if (proxy == null || itemId == null || amount <= 0) return 0;

            var slots = proxy.Slots;
            int left = amount;
            // The owner can move a stack while the server is replying. Reconcile only the same quality.
            if ((uint)preferred < (uint)slots.Count && slots[preferred].Holds(itemId, quality))
            {
                int n = Math.Min(left, slots[preferred].amount);
                if (proxy.ConsumeFromSlot(sender, slots[preferred], n, false)) left -= n;
            }
            if (craftFirst)
                for (int i = 0; i < slots.Count && left > 0; i++)
                {
                    InventorySlot ingredient = slots[i];
                    if (ingredient.kind != SlotKind.Craft || !ingredient.Holds(itemId, quality)) continue;
                    int n = Math.Min(left, ingredient.amount);
                    if (proxy.ConsumeFromSlot(sender, ingredient, n, false)) left -= n;
                }
            for (int i = slots.Count - 1; i >= 0 && left > 0; i--)
            {
                InventorySlot slot = slots[i];
                if (!slot.Holds(itemId, quality)) continue;
                int take = Math.Min(slot.amount, left);
                if (proxy.ConsumeFromSlot(sender, slot, take, false)) left -= take;
            }

            int taken = amount - left;
            if (taken > 0) proxy.NotifyStateChanged(sender);
            return taken;
        }
    }
}
