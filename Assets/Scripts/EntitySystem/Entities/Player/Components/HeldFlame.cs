using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public enum HeldFlameResult : byte
    {
        Ok,
        NotFlame,
        NoStock,
    }

    public static class HeldFlame
    {
        public const ushort None = 0;

        public static HeldFlameResult Validate(ObjectInfo info, PlayerItemLedger ledger)
        {
            if (info == null || !info.EmitsWhenHeld || info.Id == ObjectInfoRegistry.NoneId) return HeldFlameResult.NotFlame;
            if (ledger != null && ledger.Count(info.InventoryItemInfo) < 1) return HeldFlameResult.NoStock;
            return HeldFlameResult.Ok;
        }

        public static bool NeedsRequest(int wanted, ushort replicated, double now, double nextSend)
        {
            int current = replicated == None ? -1 : replicated;
            return wanted != current && now >= nextSend;
        }
    }
}
