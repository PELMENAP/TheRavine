namespace TheRavine.EntityControl
{
    public enum CourtResult : byte
    {
        Queued,
        NotAvailable,
        Dead,
        AlreadyCourting,
        NoColony,
        NoFreeSlot,
        CannotReproduce,
        Count
    }

    public static class CourtGate
    {
        public const byte NoReply = 255;

        public static CourtResult Evaluate(bool present, bool dead, bool courting, bool civilColony, bool freeSlot, bool ableToReproduce)
        {
            if (!present) return CourtResult.NotAvailable;
            if (dead) return CourtResult.Dead;
            if (courting) return CourtResult.AlreadyCourting;
            if (!civilColony) return CourtResult.NoColony;
            if (!freeSlot) return CourtResult.NoFreeSlot;
            if (!ableToReproduce) return CourtResult.CannotReproduce;
            return CourtResult.Queued;
        }

        public static bool IsResult(byte code) => code < (byte)CourtResult.Count;
    }
}
