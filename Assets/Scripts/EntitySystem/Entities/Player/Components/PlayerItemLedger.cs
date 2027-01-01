using System.Collections.Generic;
using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // What the server keeps of a remote player's things: units by item and quality, and the slots the owner arranged them in.
    public sealed class PlayerItemLedger : IItemStock
    {
        private readonly Dictionary<(string Id, int Quality), int> counts = new();
        private readonly Dictionary<string, int> stackLimits = new(System.StringComparer.Ordinal);
        private SerializableInventorySlot[] layout;
        private SlotKind[] layoutKinds;
        public bool HasLayout => layout != null;

        // Units of every quality together.
        public int Count(IInventoryItemInfo info)
        {
            if (info == null || string.IsNullOrEmpty(info.id)) return 0;
            long total = 0;
            foreach (var pair in counts)
                if (pair.Key.Id == info.id) total += pair.Value;
            return total > int.MaxValue ? int.MaxValue : (int)total;
        }

        public int Count(IInventoryItemInfo info, ItemQuality quality)
            => info != null && !string.IsNullOrEmpty(info.id) && counts.TryGetValue((info.id, quality.Key), out int n) ? n : 0;

        public int NextWorst(string itemId, int below, out int count)
        {
            int worst = -1;
            count = 0;
            if (itemId == null) return worst;
            foreach (var pair in counts)
            {
                int key = pair.Key.Quality;
                if (key <= worst || key >= below || pair.Key.Id != itemId) continue;
                worst = key;
                count = pair.Value;
            }
            return worst;
        }

        public bool HasFreeSlot => FreeSlots > 0;

        public int FreeSlots
        {
            get
            {
                int left = (int)System.Math.Max(PlayerProfileStore.MaxSlots - UsedSlots(), 0L);
                if (layout == null || layoutKinds == null) return left;
                int empty = 0;
                for (int i = 0; i < layout.Length; i++)
                    if (layoutKinds[i].IsStorage() && layout[i].isEmpty) empty++;
                return System.Math.Min(left, empty);
            }
        }

        private int LimitOf(string id) => stackLimits.TryGetValue(id, out int max) && max > 0 ? max : int.MaxValue;

        private long UsedSlots()
        {
            long slots = 0;
            foreach (var pair in counts)
            {
                int limit = LimitOf(pair.Key.Id);
                slots += (pair.Value + limit - 1L) / limit;
            }
            return slots;
        }

        private static bool Holds(SerializableInventorySlot slot, string id, ItemQuality quality)
            => !slot.isEmpty && slot.title == id && slot.flaw == quality.Flaw && slot.defect == quality.Defect;

        public bool CanCredit(IInventoryItemInfo info, int amount, ItemQuality quality = default)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0 || !ItemQuality.IsValid(quality.Flaw, quality.Defect)) return false;
            if (layout != null && layoutKinds != null)
            {
                long room = 0;
                for (int i = 0; i < layout.Length; i++)
                {
                    if (!layoutKinds[i].IsStorage()) continue;
                    var slot = layout[i];
                    if (slot.isEmpty) room += info.maxItemsInInventorySlot;
                    else if (Holds(slot, info.id, quality)) room += System.Math.Max(0, info.maxItemsInInventorySlot - slot.amount);
                }
                if (room < amount) return false;
            }
            int itemLimit = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
            long slots = 0, total = amount;
            bool found = false;
            foreach (var pair in counts)
            {
                bool same = pair.Key.Id == info.id;
                long count = pair.Value;
                int limit = same ? itemLimit : LimitOf(pair.Key.Id);
                if (same) total += count;
                if (same && pair.Key.Quality == quality.Key)
                {
                    found = true;
                    count += amount;
                }
                slots += (count + limit - 1L) / limit;
                if (slots > PlayerProfileStore.MaxSlots || total > int.MaxValue) return false;
            }
            if (!found) slots += ((long)amount + itemLimit - 1L) / itemLimit;
            return slots <= PlayerProfileStore.MaxSlots;
        }

        public void Credit(IInventoryItemInfo info, int amount, ItemQuality quality = default)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0 || !ItemQuality.IsValid(quality.Flaw, quality.Defect)) return;
            CreditLayout(info, amount, quality);
            long next = (long)Count(info, quality) + amount;
            stackLimits[info.id] = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
            counts[(info.id, quality.Key)] = next > int.MaxValue ? int.MaxValue : (int)next;
        }

        // Takes the most flawed units first.
        public bool TryDebit(IInventoryItemInfo info, int amount)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0 || Count(info) < amount) return false;
            while (amount > 0)
            {
                ItemQuality quality = ItemQuality.FromKey(NextWorst(info.id, int.MaxValue, out int have));
                int take = System.Math.Min(have, amount);
                Take(info, take, quality, have);
                amount -= take;
            }
            return true;
        }

        public bool TryDebit(IInventoryItemInfo info, int amount, ItemQuality quality)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0) return false;
            int have = Count(info, quality);
            if (have < amount) return false;
            Take(info, amount, quality, have);
            return true;
        }

        private void Take(IInventoryItemInfo info, int amount, ItemQuality quality, int have)
        {
            DebitLayout(info.id, amount, quality);
            if (have == amount) counts.Remove((info.id, quality.Key));
            else counts[(info.id, quality.Key)] = have - amount;

            if (NextWorst(info.id, int.MaxValue, out _) < 0) stackLimits.Remove(info.id);
            else stackLimits[info.id] = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
        }

        public SerializableInventorySlot[] Capture()
        {
            if (layout != null) return CloneLayout(layout);
            var slots = new List<SerializableInventorySlot>(counts.Count);
            foreach (var pair in counts)
            {
                int limit = LimitOf(pair.Key.Id);
                ItemQuality quality = ItemQuality.FromKey(pair.Key.Quality);
                int remaining = pair.Value;
                if (slots.Count + ((long)remaining + limit - 1L) / limit > PlayerProfileStore.MaxSlots)
                    throw new System.IO.InvalidDataException("Player inventory exceeds the profile limit");
                while (remaining > 0)
                {
                    int amount = System.Math.Min(remaining, limit);
                    slots.Add(new SerializableInventorySlot
                    {
                        title = pair.Key.Id, amount = amount, isEmpty = false, maxStack = limit, flaw = quality.Flaw, defect = quality.Defect
                    });
                    remaining -= amount;
                }
            }
            return slots.ToArray();
        }

        public bool Restore(SerializableInventorySlot[] slots, bool preserveLayout = true)
        {
            if (slots == null) return false;
            var restored = new Dictionary<(string Id, int Quality), int>();
            var totals = new Dictionary<string, long>(System.StringComparer.Ordinal);
            var limits = new Dictionary<string, int>(System.StringComparer.Ordinal);
            foreach (var slot in slots)
            {
                if (slot == null) return false;
                if (slot.isEmpty)
                {
                    if (slot.amount != 0) return false;
                    continue;
                }
                if (string.IsNullOrEmpty(slot.title) || slot.amount <= 0 || slot.maxStack < 0 || !ItemQuality.IsValid(slot.flaw, slot.defect) ||
                    (slot.maxStack > 0 && slot.amount > slot.maxStack)) return false;
                totals.TryGetValue(slot.title, out long total);
                total += slot.amount;
                if (total > int.MaxValue) return false;
                totals[slot.title] = total;
                var key = (slot.title, new ItemQuality(slot.flaw, slot.defect).Key);
                restored.TryGetValue(key, out int previous);
                restored[key] = previous + slot.amount;
                int limit = slot.maxStack > 0 ? slot.maxStack : slot.amount;
                if (!limits.TryGetValue(slot.title, out int largest) || limit > largest) limits[slot.title] = limit;
            }
            counts.Clear();
            foreach (var pair in restored) counts.Add(pair.Key, pair.Value);
            stackLimits.Clear();
            foreach (var pair in limits) stackLimits.Add(pair.Key, pair.Value);
            layout = preserveLayout ? CloneLayout(slots) : null;
            layoutKinds = null;
            return true;
        }

        public bool TryUpdateLayout(SerializableInventorySlot[] proposed, SlotKind[] kinds,
            System.Func<string, IInventoryItemInfo> resolve, string allowedCraftResult = null, int allowedCraftAmount = 0)
        {
            if (proposed == null || kinds == null || resolve == null || proposed.Length != kinds.Length ||
                proposed.Length > PlayerProfileStore.MaxSlots) return false;
            var totals = new Dictionary<(string Id, int Quality), long>();
            var validated = new SerializableInventorySlot[proposed.Length];
            for (int i = 0; i < proposed.Length; i++)
            {
                var slot = proposed[i];
                if (slot == null) return false;
                if (slot.isEmpty)
                {
                    if (slot.amount != 0) return false;
                    validated[i] = new SerializableInventorySlot { isEmpty = true, title = string.Empty };
                    continue;
                }
                if (string.IsNullOrEmpty(slot.title) || slot.amount <= 0 || !ItemQuality.IsValid(slot.flaw, slot.defect) ||
                    (kinds[i] == SlotKind.CraftResult && (slot.title != allowedCraftResult || slot.amount > allowedCraftAmount))) return false;
                IInventoryItemInfo info = resolve(slot.title);
                if (info == null || info.id != slot.title || info.maxItemsInInventorySlot <= 0 ||
                    slot.amount > info.maxItemsInInventorySlot ||
                    (!kinds[i].IsStorage() && kinds[i] != SlotKind.CraftResult && kinds[i] != SlotKind.CraftSpare && !info.Accepts(kinds[i]))) return false;
                var key = (slot.title, new ItemQuality(slot.flaw, slot.defect).Key);
                totals.TryGetValue(key, out long previous);
                long total = previous + slot.amount;
                if (total > int.MaxValue) return false;
                totals[key] = total;
                validated[i] = new SerializableInventorySlot
                {
                    title = info.id, amount = slot.amount, isEmpty = false, maxStack = info.maxItemsInInventorySlot,
                    flaw = slot.flaw, defect = slot.defect
                };
            }
            if (totals.Count != counts.Count) return false;
            foreach (var pair in counts)
                if (!totals.TryGetValue(pair.Key, out long total) || total != pair.Value) return false;
            layout = validated;
            layoutKinds = (SlotKind[])kinds.Clone();
            return true;
        }

        public void SetLayoutKinds(SlotKind[] kinds)
        {
            layoutKinds = layout != null && kinds != null && kinds.Length == layout.Length ? (SlotKind[])kinds.Clone() : null;
        }

        public void RefreshStackLimits(System.Func<string, IInventoryItemInfo> resolve)
        {
            if (resolve == null) return;
            foreach (var pair in counts)
            {
                string id = pair.Key.Id;
                IInventoryItemInfo info = resolve(id);
                if (info != null && info.id == id && info.maxItemsInInventorySlot > 0)
                    stackLimits[id] = info.maxItemsInInventorySlot;
            }
        }

        private void CreditLayout(IInventoryItemInfo info, int amount, ItemQuality quality)
        {
            if (layout == null) return;
            if (layoutKinds == null) { layout = null; return; }
            int left = amount;
            for (int i = 0; i < layout.Length && left > 0; i++)
            {
                var slot = layout[i];
                if (!Holds(slot, info.id, quality) || !layoutKinds[i].IsStorage()) continue;
                int take = System.Math.Min(left, System.Math.Max(0, info.maxItemsInInventorySlot - slot.amount));
                slot.amount += take;
                slot.maxStack = info.maxItemsInInventorySlot;
                left -= take;
            }
            if (layoutKinds != null)
            {
                for (int i = 0; i < layout.Length && left > 0; i++)
                {
                    if (!layoutKinds[i].IsStorage() || !layout[i].isEmpty) continue;
                    int take = System.Math.Min(left, info.maxItemsInInventorySlot);
                    if (take <= 0) break;
                    layout[i] = new SerializableInventorySlot
                    {
                        title = info.id, amount = take, maxStack = info.maxItemsInInventorySlot, isEmpty = false,
                        flaw = quality.Flaw, defect = quality.Defect
                    };
                    left -= take;
                }
            }
            if (left > 0) { layout = null; layoutKinds = null; }
        }

        private void DebitLayout(string id, int amount, ItemQuality quality)
        {
            if (layout == null) return;
            int left = amount;
            for (int i = layout.Length - 1; i >= 0 && left > 0; i--)
            {
                var slot = layout[i];
                if (!Holds(slot, id, quality)) continue;
                int take = System.Math.Min(left, slot.amount);
                slot.amount -= take;
                left -= take;
                if (slot.amount == 0) slot.SetEmpty();
            }
            if (left > 0) { layout = null; layoutKinds = null; }
        }

        private static SerializableInventorySlot[] CloneLayout(SerializableInventorySlot[] source)
        {
            var copy = new SerializableInventorySlot[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                var slot = source[i];
                copy[i] = new SerializableInventorySlot
                {
                    title = slot.title, amount = slot.amount, isEmpty = slot.isEmpty, maxStack = slot.maxStack,
                    flaw = slot.isEmpty ? (byte)0 : slot.flaw, defect = slot.isEmpty ? (byte)0 : slot.defect
                };
            }
            return copy;
        }

        public void Clear()
        {
            counts.Clear();
            stackLimits.Clear();
            layout = null;
            layoutKinds = null;
        }
    }
}
