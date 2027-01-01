using System;
using System.Collections.Generic;
using TheRavine.Lore;

public sealed class ItemDescriptionRegistry
{
    private const int MaxCachedDescriptions = 512;

    private readonly Dictionary<Type, Func<IInventoryItem, string>> _providers = new();
    private readonly Dictionary<(ulong, string, int, int, string, int), string> _described = new();
    private Func<IInventoryItem, string> _fallback = item => item.info.description;
    private Func<ItemQuality, string> _quality;
    private ItemDescriber _describer;
    private ItemLoreRepository _lore;

    public ItemDescriptionRegistry Register<T>(Func<IInventoryItem, string> provider)
        where T : IInventoryItem
    {
        _providers[typeof(T)] = provider;
        return this;
    }

    public ItemDescriptionRegistry WithFallback(Func<IInventoryItem, string> fallback)
    {
        _fallback = fallback;
        return this;
    }

    // A line of its own under the text of a flawed unit; it is not kept with the text, which units of every quality share.
    public ItemDescriptionRegistry WithQuality(Func<ItemQuality, string> quality)
    {
        _quality = quality;
        return this;
    }

    public ItemDescriptionRegistry WithDescriber(ItemDescriber describer, ItemLoreRepository lore)
    {
        _describer = describer;
        _lore = lore;
        _described.Clear();
        return this;
    }

    public string Get(IInventoryItem item, ulong observerId, in PlayerContext observer)
    {
        string text = Describe(item, observerId, in observer);
        if (_quality == null || item?.state == null || item.state.quality.IsSound) return text;
        string line = _quality(item.state.quality);
        return string.IsNullOrEmpty(text) ? line : $"{text}\n{line}";
    }

    private string Describe(IInventoryItem item, ulong observerId, in PlayerContext observer)
    {
        if (item == null) return string.Empty;
        if (_describer == null || _lore == null) return Get(item);

        string id = item.info.id;
        var rules = _describer.Rules;
        var key = (observerId, id, rules.ExpertiseTier(observer.Expertise), rules.DoubtTier(observer.Doubt), observer.Lens ?? string.Empty, HashFacts(observer.KnownFacts));
        if (_described.TryGetValue(key, out var cached)) return cached;

        if (!_lore.TryGet(id, out var lore)) return Get(item);

        string text = _describer.Describe(lore, observerId, observer);
        if (string.IsNullOrEmpty(text)) return Get(item);

        if (_described.Count >= MaxCachedDescriptions) _described.Clear();
        _described[key] = text;
        return text;
    }

    public string Get(IInventoryItem item)
    {
        if (item == null) return string.Empty;

        return _providers.TryGetValue(item.type, out var provider)
            ? provider(item)
            : _fallback(item);
    }

    private static int HashFacts(string[] facts)
    {
        if (facts == null) return 0;
        int hash = facts.Length;
        for (int i = 0; i < facts.Length; i++)
            hash = unchecked(hash * 31 + (facts[i] == null ? 0 : facts[i].GetHashCode()));
        return hash;
    }
}