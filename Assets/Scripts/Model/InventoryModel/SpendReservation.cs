using System.Collections.Generic;

namespace TheRavine.Inventory
{
    public sealed class SpendReservation
    {
        private readonly Dictionary<string, int> reserved = new();

        public int Reserved(string id)
        {
            if (id == null) return 0;
            reserved.TryGetValue(id, out int current);
            return current;
        }

        public bool Fits(string id, int amount, int held) => id != null && amount > 0 && Reserved(id) + amount <= held;

        public void Reserve(string id, int amount)
        {
            if (id == null || amount <= 0) return;
            reserved.TryGetValue(id, out int current);
            reserved[id] = current + amount;
        }

        public void Release(string id, int amount)
        {
            if (id == null || !reserved.TryGetValue(id, out int current)) return;
            int left = current - amount;
            if (left > 0) reserved[id] = left;
            else reserved.Remove(id);
        }

        public void Clear() => reserved.Clear();
    }
}
