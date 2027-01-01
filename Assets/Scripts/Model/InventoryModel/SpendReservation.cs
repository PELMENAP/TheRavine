using System.Collections.Generic;

namespace TheRavine.Inventory
{
    public sealed class SpendReservation
    {
        // All reserved units of an item, and those of them that must be sound.
        private readonly Dictionary<string, int> reserved = new();
        private readonly Dictionary<string, int> reservedSound = new();

        public int Reserved(string id) => Get(reserved, id);

        private static int Get(Dictionary<string, int> of, string id)
        {
            if (id == null) return 0;
            of.TryGetValue(id, out int current);
            return current;
        }

        public bool Fits(string id, int amount, int held) => id != null && amount > 0 && Reserved(id) + amount <= held;

        // Requests that do not ask for sound units take the flawed ones first and only then the sound.
        public bool FitsSound(string id, int amount, int held, int soundHeld)
        {
            if (!Fits(id, amount, held)) return false;
            int sound = Get(reservedSound, id);
            int spill = System.Math.Max(0, Reserved(id) - sound - (held - soundHeld));
            return sound + spill + amount <= soundHeld;
        }

        public void Reserve(string id, int amount, bool sound = false)
        {
            if (id == null || amount <= 0) return;
            reserved[id] = Reserved(id) + amount;
            if (sound) reservedSound[id] = Get(reservedSound, id) + amount;
        }

        public void Release(string id, int amount, bool sound = false)
        {
            if (id == null) return;
            Drop(reserved, id, amount);
            if (sound) Drop(reservedSound, id, amount);
        }

        private static void Drop(Dictionary<string, int> of, string id, int amount)
        {
            if (!of.TryGetValue(id, out int current)) return;
            int left = current - amount;
            if (left > 0) of[id] = left;
            else of.Remove(id);
        }

        public void Clear()
        {
            reserved.Clear();
            reservedSound.Clear();
        }
    }
}
