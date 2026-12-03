using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TheRavine.Lore
{
    public interface IItemLoreSource
    {
        bool TryLoad(string itemId, out string json);
    }

    public sealed class ResourcesLoreSource : IItemLoreSource
    {
        public const string Folder = "ItemLore/";

        public bool TryLoad(string itemId, out string json)
        {
            json = null;
            if (!LoreVocabulary.IsPlainId(itemId)) return false;

            var asset = Resources.Load<TextAsset>(Folder + itemId);
            if (asset == null) return false;

            json = asset.text;
            return true;
        }
    }

    public sealed class ItemLoreRepository
    {
        public const int MaxJsonChars = 65536;
        private const int MaxLogChars = 160;

        private readonly struct Entry
        {
            public readonly string ItemId;
            public readonly ItemLore Lore;

            public Entry(string itemId, ItemLore lore)
            {
                ItemId = itemId;
                Lore = lore;
            }
        }

        private readonly IItemLoreSource _source;
        private readonly int _capacity;
        private readonly Dictionary<string, LinkedListNode<Entry>> _nodes = new(StringComparer.Ordinal);
        private readonly LinkedList<Entry> _order = new();
        private readonly List<string> _errors = new();

        public ItemLoreRepository(IItemLoreSource source, int cacheSize)
        {
            _source = source;
            _capacity = Math.Max(1, cacheSize);
        }

        public int CachedCount => _nodes.Count;

        public bool TryGet(string itemId, out ItemLore lore)
        {
            lore = null;
            if (_source == null || !LoreVocabulary.IsPlainId(itemId)) return false;

            if (_nodes.TryGetValue(itemId, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                lore = node.Value.Lore;
                return lore != null;
            }

            lore = Load(itemId);
            Store(itemId, lore);
            return lore != null;
        }

        public void Clear()
        {
            _nodes.Clear();
            _order.Clear();
        }

        private ItemLore Load(string itemId)
        {
            if (!_source.TryLoad(itemId, out string json) || string.IsNullOrWhiteSpace(json)) return null;
            if (json.Length > MaxJsonChars)
            {
                Warn(itemId, "file is too large");
                return null;
            }

            ItemLore parsed;
            try
            {
                parsed = JsonUtility.FromJson<ItemLore>(json);
            }
            catch (ArgumentException)
            {
                Warn(itemId, "not valid json");
                return null;
            }

            _errors.Clear();
            if (!ItemLoreValidator.Validate(parsed, _errors, null))
            {
                Warn(itemId, _errors.Count > 0 ? _errors[0] : "invalid");
                return null;
            }

            if (!string.Equals(parsed.itemId, itemId, StringComparison.Ordinal))
            {
                Warn(itemId, "itemId inside the file does not match the file name");
                return null;
            }

            return parsed;
        }

        private void Store(string itemId, ItemLore lore)
        {
            if (_nodes.Count >= _capacity)
            {
                var oldest = _order.Last;
                _order.RemoveLast();
                _nodes.Remove(oldest.Value.ItemId);
            }
            _nodes[itemId] = _order.AddFirst(new Entry(itemId, lore));
        }

        private static void Warn(string itemId, string reason)
        {
            Debug.LogWarning($"[ItemLore] {Clean(itemId)} rejected: {Clean(reason)}");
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
