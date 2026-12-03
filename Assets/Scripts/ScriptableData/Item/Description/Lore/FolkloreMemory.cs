using System;
using System.Collections.Generic;

namespace TheRavine.Lore
{
    public enum FolkloreSlot
    {
        RumorSource,
        Hedge,
        Connector,
        Purpose,
        Existential
    }

    public sealed class FolkloreMemory
    {
        private readonly Dictionary<(ulong, string, string, int), int> _variants = new();
        private readonly Dictionary<(ulong, string, string, int), int> _choices = new();

        public int Variant(ulong observerId, string itemId, string facetId, KnowledgeLevel level, int count, Func<int, int> random)
        {
            return Resolve(_variants, (observerId, itemId ?? string.Empty, facetId ?? string.Empty, (int)level), count, random);
        }

        public int Choice(ulong observerId, string itemId, string facetId, FolkloreSlot slot, int count, Func<int, int> random)
        {
            return Resolve(_choices, (observerId, itemId ?? string.Empty, facetId ?? string.Empty, (int)slot), count, random);
        }

        public void Clear()
        {
            _variants.Clear();
            _choices.Clear();
        }

        private static int Resolve(Dictionary<(ulong, string, string, int), int> store, (ulong, string, string, int) key, int count, Func<int, int> random)
        {
            if (count <= 0) return -1;
            if (store.TryGetValue(key, out int stored) && stored >= 0 && stored < count) return stored;

            int picked = count == 1 || random == null ? 0 : random(count);
            if (picked < 0 || picked >= count) picked = ((picked % count) + count) % count;
            store[key] = picked;
            return picked;
        }
    }
}
