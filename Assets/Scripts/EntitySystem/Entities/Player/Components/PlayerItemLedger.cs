using System.Collections.Generic;
using TheRavine.Base;

namespace TheRavine.EntityControl
{
    public sealed class PlayerItemLedger
    {
        private readonly Dictionary<string, int> counts = new(System.StringComparer.Ordinal);
        private readonly Dictionary<string, int> stackLimits = new(System.StringComparer.Ordinal);

        public int Count(IInventoryItemInfo info) => info != null && !string.IsNullOrEmpty(info.id) && counts.TryGetValue(info.id, out int n) ? n : 0;

        public bool CanCredit(IInventoryItemInfo info, int amount)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0) return false;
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
            long next = (long)Count(info) + amount;
            stackLimits[info.id] = info.maxItemsInInventorySlot > 0 ? info.maxItemsInInventorySlot : int.MaxValue;
            counts[info.id] = next > int.MaxValue ? int.MaxValue : (int)next;
        }

        public bool TryDebit(IInventoryItemInfo info, int amount)
        {
            if (info == null || string.IsNullOrEmpty(info.id) || amount <= 0) return false;
            int have = Count(info);
            if (have < amount) return false;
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

        public bool Restore(SerializableInventorySlot[] slots)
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
            return true;
        }

        public void Clear()
        {
            counts.Clear();
            stackLimits.Clear();
        }
    }
}
