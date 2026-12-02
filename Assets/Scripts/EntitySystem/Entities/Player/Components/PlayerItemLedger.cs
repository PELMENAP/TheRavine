using System.Collections.Generic;
using TheRavine.Base;

namespace TheRavine.EntityControl
{
    public sealed class PlayerItemLedger
    {
        private readonly Dictionary<string, int> counts = new(System.StringComparer.Ordinal);
        private readonly Dictionary<string, int> stackLimits = new(System.StringComparer.Ordinal);
        private SerializableInventorySlot[] layout;
        private SlotKind[] layoutKinds;
        public bool HasLayout => layout != null;

        public int Count(IInventoryItemInfo info) => info != null && !string.IsNullOrEmpty(info.id) && counts.TryGetValue(info.id, out int n) ? n : 0;

        public bool CanCredit(IInventoryItemInfo info, int amount)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0) return false;
            if (layout != null && layoutKinds != null)
            {
                long room = 0;
                for (int i = 0; i < layout.Length; i++)
                {
                    if (!layoutKinds[i].IsStorage()) continue;
                    var slot = layout[i];
                    if (slot.isEmpty) room += info.maxItemsInInventorySlot;
                    else if (slot.title == info.id) room += System.Math.Max(0, info.maxItemsInInventorySlot - slot.amount);
                }
                if (room < amount) return false;
            }
            long slots = 0;
            bool found = false;
            foreach (var pair in counts)
            {
                long count = pair.Value;
                int limit = stackLimits.TryGetValue(pair.Key, out int max) && max > 0 ? max : int.MaxValue;
                if (pair.Key == info.id)
                {
                    found = true;
                    count += amount;
                    limit = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
                    if (count > int.MaxValue) return false;
                }
                slots += (count + limit - 1L) / limit;
                if (slots > PlayerProfileStore.MaxSlots) return false;
            }
            if (!found)
            {
                int limit = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
                slots += ((long)amount + limit - 1L) / limit;
            }
            return slots <= PlayerProfileStore.MaxSlots;
        }

        public void Credit(IInventoryItemInfo info, int amount)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0) return;
            CreditLayout(info, amount);
            long next = (long)Count(info) + amount;
            stackLimits[info.id] = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
            counts[info.id] = next > int.MaxValue ? int.MaxValue : (int)next;
        }

        public bool TryDebit(IInventoryItemInfo info, int amount)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0) return false;
            int have = Count(info);
            if (have < amount) return false;
            DebitLayout(info.id, amount);
            if (have == amount)
            {
                counts.Remove(info.id);
                stackLimits.Remove(info.id);
            }
            else
            {
                counts[info.id] = have - amount;
                stackLimits[info.id] = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
            }
            return true;
        }

        public bool TryCraft(CraftRecipe recipe)
        {
            if (recipe == null) return false;
            CraftIngredient[] ingredients = recipe.Ingredients;

            for (int i = 0; i < ingredients.Length; i++)
                if (Count(ingredients[i].info) < ingredients[i].amount) return false;

            if (!FitsCraft(recipe)) return false;
            for (int i = 0; i < ingredients.Length; i++)
                if (!ingredients[i].isCatalyst) TryDebit(ingredients[i].info, ingredients[i].amount);

            Credit(recipe.Result, recipe.ResultCount);
            return true;
        }

        private bool FitsCraft(CraftRecipe recipe)
        {
            if (recipe.Result == null || string.IsNullOrEmpty(recipe.Result.id) || recipe.ResultCount <= 0) return false;
            long slots = 0;
            bool hasResult = false;
            foreach (var pair in counts)
            {
                long count = pair.Value;
                for (int i = 0; i < recipe.Ingredients.Length; i++)
                {
                    var ingredient = recipe.Ingredients[i];
                    if (!ingredient.isCatalyst && ingredient.info != null && ingredient.info.id == pair.Key) count -= ingredient.amount;
                }
                int limit = stackLimits.TryGetValue(pair.Key, out int max) && max > 0 ? max : int.MaxValue;
                if (pair.Key == recipe.Result.id)
                {
                    hasResult = true;
                    count += recipe.ResultCount;
                    limit = recipe.Result.maxItemsInInventorySlot > 0 ? recipe.Result.maxItemsInInventorySlot : int.MaxValue;
                }
                if (count < 0 || count > int.MaxValue) return false;
                slots += (count + limit - 1L) / limit;
                if (slots > PlayerProfileStore.MaxSlots) return false;
            }
            if (!hasResult)
            {
                int limit = recipe.Result.maxItemsInInventorySlot > 0 ? recipe.Result.maxItemsInInventorySlot : int.MaxValue;
                slots += ((long)recipe.ResultCount + limit - 1L) / limit;
            }
            return slots <= PlayerProfileStore.MaxSlots;
        }

        public SerializableInventorySlot[] Capture()
        {
            if (layout != null) return CloneLayout(layout);
            var slots = new List<SerializableInventorySlot>(counts.Count);
            foreach (var pair in counts)
            {
                int limit = stackLimits.TryGetValue(pair.Key, out int max) && max > 0 ? max : int.MaxValue;
                int remaining = pair.Value;
                if (slots.Count + ((long)remaining + limit - 1L) / limit > PlayerProfileStore.MaxSlots)
                    throw new System.IO.InvalidDataException("Player inventory exceeds the profile limit");
                while (remaining > 0)
                {
                    int amount = System.Math.Min(remaining, limit);
                    slots.Add(new SerializableInventorySlot { title = pair.Key, amount = amount, isEmpty = false, maxStack = limit });
                    remaining -= amount;
                }
            }
            return slots.ToArray();
        }

        public bool Restore(SerializableInventorySlot[] slots, bool preserveLayout = true)
        {
            if (slots == null) return false;
            var restored = new Dictionary<string, int>(System.StringComparer.Ordinal);
            var limits = new Dictionary<string, int>(System.StringComparer.Ordinal);
            foreach (var slot in slots)
            {
                if (slot == null) return false;
                if (slot.isEmpty)
                {
                    if (slot.amount != 0) return false;
                    continue;
                }
                if (string.IsNullOrEmpty(slot.title) || slot.amount <= 0 || slot.maxStack < 0 ||
                    (slot.maxStack > 0 && slot.amount > slot.maxStack)) return false;
                restored.TryGetValue(slot.title, out int previous);
                long sum = (long)previous + slot.amount;
                if (sum > int.MaxValue) return false;
                restored[slot.title] = (int)sum;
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
            var totals = new Dictionary<string, long>(System.StringComparer.Ordinal);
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
                if (string.IsNullOrEmpty(slot.title) || slot.amount <= 0 ||
                    (kinds[i] == SlotKind.CraftResult && (slot.title != allowedCraftResult || slot.amount > allowedCraftAmount))) return false;
                IInventoryItemInfo info = resolve(slot.title);
                if (info == null || info.id != slot.title || info.maxItemsInInventorySlot <= 0 ||
                    slot.amount > info.maxItemsInInventorySlot ||
                    (!kinds[i].IsStorage() && kinds[i] != SlotKind.CraftResult && !info.Accepts(kinds[i]))) return false;
                totals.TryGetValue(slot.title, out long previous);
                long total = previous + slot.amount;
                if (total > int.MaxValue) return false;
                totals[slot.title] = total;
                validated[i] = new SerializableInventorySlot
                {
                    title = info.id, amount = slot.amount, isEmpty = false, maxStack = info.maxItemsInInventorySlot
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
                IInventoryItemInfo info = resolve(pair.Key);
                if (info != null && info.id == pair.Key && info.maxItemsInInventorySlot > 0)
                    stackLimits[pair.Key] = info.maxItemsInInventorySlot;
            }
        }

        private void CreditLayout(IInventoryItemInfo info, int amount)
        {
            if (layout == null) return;
            if (layoutKinds == null) { layout = null; return; }
            int left = amount;
            for (int i = 0; i < layout.Length && left > 0; i++)
            {
                var slot = layout[i];
                if (slot.isEmpty || slot.title != info.id || !layoutKinds[i].IsStorage()) continue;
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
                    layout[i] = new SerializableInventorySlot { title = info.id, amount = take, maxStack = info.maxItemsInInventorySlot, isEmpty = false };
                    left -= take;
                }
            }
            if (left > 0) { layout = null; layoutKinds = null; }
        }

        private void DebitLayout(string id, int amount)
        {
            if (layout == null) return;
            int left = amount;
            for (int i = layout.Length - 1; i >= 0 && left > 0; i--)
            {
                var slot = layout[i];
                if (slot.isEmpty || slot.title != id) continue;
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
                    title = slot.title, amount = slot.amount, isEmpty = slot.isEmpty, maxStack = slot.maxStack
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
