using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TheRavine.Lore
{
    public interface IItemLoreSource
    {
        bool TryLoad(string itemId, out string json);
        bool TryLoadGroup(string groupId, out string json);
        bool TryLoadIndex(out string json);
    }

    public sealed class ResourcesLoreSource : IItemLoreSource
    {
        public const string Folder = "ItemLore/";
        public const string GroupFolder = "ItemLore/groups/";
        public const string IndexPath = "ItemLore/meta/index";

        public bool TryLoad(string itemId, out string json)
        {
            return Read(Folder, itemId, out json);
        }

        public bool TryLoadGroup(string groupId, out string json)
        {
            return Read(GroupFolder, groupId, out json);
        }

        public bool TryLoadIndex(out string json)
        {
            json = null;
            var asset = Resources.Load<TextAsset>(IndexPath);
            if (asset == null) return false;

            json = asset.text;
            return true;
        }

        private static bool Read(string folder, string id, out string json)
        {
            json = null;
            if (!LoreVocabulary.IsPlainId(id)) return false;

            var asset = Resources.Load<TextAsset>(folder + id);
            if (asset == null) return false;

            json = asset.text;
            return true;
        }
    }

    public sealed class ItemLoreRepository
    {
        public const int MaxJsonChars = 65536;
        private const int MaxLogChars = 160;
        private const string GroupKeyPrefix = "group:";

        private readonly struct Entry
        {
            public readonly string Key;
            public readonly ItemLore Lore;

            public Entry(string key, ItemLore lore)
            {
                Key = key;
                Lore = lore;
            }
        }

        private readonly IItemLoreSource _source;
        private readonly int _capacity;
        private readonly Dictionary<string, LinkedListNode<Entry>> _nodes = new(StringComparer.Ordinal);
        private readonly LinkedList<Entry> _order = new();
        private readonly List<string> _errors = new();
        private Dictionary<string, LoreIndexEntry> _index;

        public ItemLoreRepository(IItemLoreSource source, int cacheSize)
        {
            _source = source;
            _capacity = Math.Max(1, cacheSize);
        }

        public int CachedCount => _nodes.Count;

        public IEnumerable<LoreIndexEntry> Entries
        {
            get
            {
                EnsureIndex();
                return _index.Values;
            }
        }

        public bool TryGet(string itemId, out ItemLore lore)
        {
            lore = null;
            if (_source == null || !LoreVocabulary.IsPlainId(itemId)) return false;

            if (TryCached(itemId, out lore)) return lore != null;

            lore = Resolve(itemId);
            Store(itemId, lore);
            return lore != null;
        }

        public bool TryGetEntry(string itemId, out LoreIndexEntry entry)
        {
            entry = null;
            if (_source == null || string.IsNullOrEmpty(itemId)) return false;
            EnsureIndex();
            return _index.TryGetValue(itemId, out entry);
        }

        public bool TryGetGroup(string groupId, out ItemLore lore)
        {
            lore = Group(groupId);
            return lore != null;
        }

        public void Clear()
        {
            _nodes.Clear();
            _order.Clear();
            _index = null;
        }

        private ItemLore Resolve(string itemId)
        {
            EnsureIndex();
            _index.TryGetValue(itemId, out var entry);

            ItemLore own = _source.TryLoad(itemId, out string json) ? Parse(itemId, itemId, json) : null;
            if (entry == null) return own;

            ItemLore species = Group(entry.species);
            ItemLore genus = Group(entry.genus);
            if (species == null && genus == null) return own;

            return Merge(itemId, own, entry, species, genus);
        }

        private ItemLore Group(string groupId)
        {
            if (_source == null || !LoreVocabulary.IsPlainId(groupId)) return null;

            string key = GroupKeyPrefix + groupId;
            if (TryCached(key, out var cached)) return cached;

            ItemLore group = _source.TryLoadGroup(groupId, out string json) ? Parse("group " + groupId, groupId, json) : null;
            Store(key, group);
            return group;
        }

        private static ItemLore Merge(string itemId, ItemLore own, LoreIndexEntry entry, ItemLore species, ItemLore genus)
        {
            ItemNames names = own != null ? own.names : new ItemNames { name = entry.name, number = entry.number };

            var facets = new List<Facet>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            AddFacets(own, facets, ids);
            AddFacets(species, facets, ids);
            AddFacets(genus, facets, ids);
            if (facets.Count == 0) return null;

            var impressions = new List<Impression>(LoreVocabulary.Lenses.Length);
            for (int i = 0; i < LoreVocabulary.Lenses.Length; i++)
            {
                var found = FindImpression(own, LoreVocabulary.Lenses[i])
                    ?? FindImpression(species, LoreVocabulary.Lenses[i])
                    ?? FindImpression(genus, LoreVocabulary.Lenses[i]);
                if (found != null) impressions.Add(found);
            }

            return new ItemLore
            {
                itemId = itemId,
                names = names,
                facets = facets.ToArray(),
                impressions = impressions.ToArray()
            };
        }

        private static void AddFacets(ItemLore layer, List<Facet> facets, HashSet<string> ids)
        {
            if (layer == null || layer.facets == null) return;
            for (int i = 0; i < layer.facets.Length; i++)
                if (ids.Add(layer.facets[i].id)) facets.Add(layer.facets[i]);
        }

        private static Impression FindImpression(ItemLore layer, string lens)
        {
            if (layer == null || layer.impressions == null) return null;
            for (int i = 0; i < layer.impressions.Length; i++)
                if (layer.impressions[i].lens == lens) return layer.impressions[i];
            return null;
        }

        private void EnsureIndex()
        {
            if (_index != null) return;

            _index = new Dictionary<string, LoreIndexEntry>(StringComparer.Ordinal);
            if (_source == null || !_source.TryLoadIndex(out string json) || string.IsNullOrWhiteSpace(json)) return;
            if (json.Length > MaxJsonChars)
            {
                Warn("index", "file is too large");
                return;
            }

            LoreIndex parsed;
            try
            {
                parsed = JsonUtility.FromJson<LoreIndex>(json);
            }
            catch (ArgumentException)
            {
                Warn("index", "not valid json");
                return;
            }
            if (parsed == null || parsed.items == null)
            {
                Warn("index", "no items");
                return;
            }

            _errors.Clear();
            for (int i = 0; i < parsed.items.Length; i++)
            {
                var entry = parsed.items[i];
                if (!ItemLoreValidator.ValidateIndexEntry(entry, _errors)) continue;
                if (!_index.TryAdd(entry.itemId, entry)) _errors.Add($"{entry.itemId} | index | - | duplicate itemId");
            }
            if (_errors.Count > 0) Warn("index", _errors[0]);
        }

        private bool TryCached(string key, out ItemLore lore)
        {
            if (_nodes.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                lore = node.Value.Lore;
                return true;
            }
            lore = null;
            return false;
        }

        private void Store(string key, ItemLore lore)
        {
            if (_nodes.Count >= _capacity)
            {
                var oldest = _order.Last;
                _order.RemoveLast();
                _nodes.Remove(oldest.Value.Key);
            }
            _nodes[key] = _order.AddFirst(new Entry(key, lore));
        }

        private ItemLore Parse(string label, string expectedId, string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            if (json.Length > MaxJsonChars)
            {
                Warn(label, "file is too large");
                return null;
            }

            ItemLore parsed;
            try
            {
                parsed = JsonUtility.FromJson<ItemLore>(json);
            }
            catch (ArgumentException)
            {
                Warn(label, "not valid json");
                return null;
            }

            _errors.Clear();
            if (!ItemLoreValidator.Validate(parsed, _errors, null))
            {
                Warn(label, _errors.Count > 0 ? _errors[0] : "invalid");
                return null;
            }

            if (!string.Equals(parsed.itemId, expectedId, StringComparison.Ordinal))
            {
                Warn(label, "itemId inside the file does not match the file name");
                return null;
            }

            return parsed;
        }

        private static void Warn(string label, string reason)
        {
            Debug.LogWarning($"[ItemLore] {Clean(label)} rejected: {Clean(reason)}");
        }

        private static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(Math.Min(value.Length, MaxLogChars));
            for (int i = 0; i < value.Length && sb.Length < MaxLogChars; i++)
                sb.Append(char.IsControl(value[i]) ? ' ' : value[i]);
            return sb.ToString();
        }
    }
}
