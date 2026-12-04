using System;

namespace TheRavine.Lore
{
    public enum KnowledgeLevel
    {
        Unknown,
        Wonder,
        Rumor,
        Wrong,
        Partial,
        Known
    }

    [Serializable]
    public class ItemNames
    {
        public string name;
        public string number;
    }

    [Serializable]
    public class WrongBelief
    {
        public string text;
        public string confusedWith;
    }

    [Serializable]
    public class Facet
    {
        public string id;
        public string kind;
        public int salience;
        public string[] known;
        public string[] partial;
        public string[] rumor;
        public WrongBelief[] wrong;
        public string[] wonder;
    }

    [Serializable]
    public class Impression
    {
        public string lens;
        public string text;
    }

    [Serializable]
    public class ItemLore
    {
        public string itemId;
        public ItemNames names;
        public Facet[] facets;
        public Impression[] impressions;
    }

    [Serializable]
    public class LoreIndexEntry
    {
        public string itemId;
        public string name;
        public string number;
        public string species;
        public string genus;
    }

    [Serializable]
    public class LoreIndex
    {
        public LoreIndexEntry[] items;
    }

    public static class LoreVocabulary
    {
        public const string Hungry = "hungry";
        public const string Wary = "wary";
        public const string Curious = "curious";
        public const string Handy = "handy";
        public const string Elder = "elder";

        public const string Singular = "sg";
        public const string Plural = "pl";
        public const string Mass = "mass";

        public static readonly string[] Kinds = { "material", "use", "danger", "origin", "look" };
        public static readonly string[] Lenses = { Hungry, Wary, Curious, Handy, Elder };

        public static bool IsKind(string value) => Contains(Kinds, value);
        public static bool IsLens(string value) => Contains(Lenses, value);
        public static bool IsNumber(string value) => value == Singular || value == Plural || value == Mass;

        public static bool IsPlainId(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        public static string[] GetPhrases(Facet facet, KnowledgeLevel level)
        {
            if (facet == null) return Array.Empty<string>();
            switch (level)
            {
                case KnowledgeLevel.Known: return facet.known ?? Array.Empty<string>();
                case KnowledgeLevel.Partial: return facet.partial ?? Array.Empty<string>();
                case KnowledgeLevel.Rumor: return facet.rumor ?? Array.Empty<string>();
                case KnowledgeLevel.Wonder: return facet.wonder ?? Array.Empty<string>();
                case KnowledgeLevel.Wrong:
                    if (facet.wrong == null) return Array.Empty<string>();
                    var texts = new string[facet.wrong.Length];
                    for (int i = 0; i < texts.Length; i++) texts[i] = facet.wrong[i]?.text;
                    return texts;
                default: return Array.Empty<string>();
            }
        }

        private static bool Contains(string[] set, string value)
        {
            for (int i = 0; i < set.Length; i++)
                if (string.Equals(set[i], value, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
