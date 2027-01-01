using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public enum HeldFlameResult : byte
    {
        Ok,
        NoUse,
        NoStock,
    }

    public static class HeldFlame
    {
        public const ushort None = 0;

        // A flame, a weapon or a tool: what the server has to know to be in the hands.
        public static bool HasUse(ObjectInfo info)
            => info != null && (info.EmitsWhenHeld || info.StrikeMul != 1f || MiningLaw.IsTool(info));

        // The thing and its quality in one number, as it is replicated.
        public static int KeyOf(int objectId, ItemQuality quality) => objectId | quality.Key << 16;

        public static int ObjectOf(int key) => key & ushort.MaxValue;

        public static HeldFlameResult Validate(ObjectInfo info, PlayerItemLedger ledger, ItemQuality quality = default)
        {
            if (!HasUse(info) || info.Id == ObjectInfoRegistry.NoneId) return HeldFlameResult.NoUse;
            if (ledger != null && ledger.Count(info.InventoryItemInfo, quality) < 1) return HeldFlameResult.NoStock;
            return HeldFlameResult.Ok;
        }

        public static bool NeedsRequest(int wanted, int replicated, double now, double nextSend)
        {
            int current = replicated == None ? -1 : replicated;
            return wanted != current && now >= nextSend;
        }
    }
}
