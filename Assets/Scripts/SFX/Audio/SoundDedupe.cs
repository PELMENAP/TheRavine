namespace TheRavine.SFX.Audio
{
    public sealed class SoundDedupe
    {
        private struct Slot
        {
            public long Cell;
            public int Family;
            public int Level;
            public double Until;
            public bool Used;
        }

        private const int Window = 8;

        private readonly Slot[] slots;
        private readonly int mask;

        public SoundDedupe(int capacity)
        {
            int size = 16;
            while (size < capacity) size <<= 1;
            slots = new Slot[size];
            mask = size - 1;
        }

        public int Capacity => slots.Length;

        public static int HashOf(int family, long cell, int level)
        {
            ulong x = (ulong)cell * 0x9E3779B97F4A7C15UL;
            x ^= (ulong)(family * 31 + level + 1) * 0xC2B2AE3D27D4EB4FUL;
            x ^= x >> 32;
            x ^= x >> 17;
            return (int)(x & 0x7FFFFFFFUL);
        }

        public bool IsCoolingDown(int family, long cell, int level, double now)
        {
            int start = HashOf(family, cell, level);
            for (int p = 0; p < Window; p++)
            {
                ref Slot s = ref slots[(start + p) & mask];
                if (!s.Used) return false;
                if (s.Cell == cell && s.Family == family && s.Level == level) return s.Until > now;
            }
            return false;
        }

        public void Mark(int family, long cell, int level, double until, double now)
        {
            int start = HashOf(family, cell, level);
            int reuse = -1;
            int oldest = start & mask;
            double oldestUntil = double.MaxValue;

            for (int p = 0; p < Window; p++)
            {
                int index = (start + p) & mask;
                ref Slot s = ref slots[index];
                if (!s.Used)
                {
                    if (reuse < 0) reuse = index;
                    break;
                }
                if (s.Cell == cell && s.Family == family && s.Level == level)
                {
                    s.Until = until;
                    return;
                }
                if (s.Until <= now)
                {
                    if (reuse < 0) reuse = index;
                }
                else if (s.Until < oldestUntil)
                {
                    oldestUntil = s.Until;
                    oldest = index;
                }
            }

            int target = reuse >= 0 ? reuse : oldest;
            slots[target] = new Slot { Cell = cell, Family = family, Level = level, Until = until, Used = true };
        }

        public void Clear()
        {
            System.Array.Clear(slots, 0, slots.Length);
        }
    }
}
