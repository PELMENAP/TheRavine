using System.Text;

namespace TheRavine.Lore
{
    public static class PhraseComposer
    {
        public const string Dash = "—";
        public const string SaidTo = "said to";
        public const int MaxSentences = 3;

        public static string DisplayName(ItemLore lore)
        {
            string name = lore.names?.name;
            if (string.IsNullOrWhiteSpace(name)) name = (lore.itemId ?? string.Empty).Replace('_', ' ').Replace('-', ' ');
            name = name.Trim();
            if (lore.names != null && lore.names.number == LoreVocabulary.Singular && name.Length > 0)
                return Article(name) + " " + name;
            return name;
        }

        public static string Article(string name)
        {
            if (string.IsNullOrEmpty(name)) return "a";
            switch (char.ToLowerInvariant(name[0]))
            {
                case 'a':
                case 'e':
                case 'i':
                case 'o':
                case 'u':
                    return "an";
                default:
                    return "a";
            }
        }

        public static bool StartsWithSaidTo(string phrase)
        {
            return phrase != null && phrase.TrimStart().StartsWith(SaidTo, System.StringComparison.OrdinalIgnoreCase);
        }

        public static string WithPrefix(string prefix, string phrase)
        {
            return string.IsNullOrWhiteSpace(prefix) ? phrase : prefix.Trim() + " " + phrase;
        }

        public static string Titled(string name, string fact)
        {
            return string.IsNullOrWhiteSpace(fact) ? name : name + " " + Dash + " " + fact;
        }

        public static string Finish(string sentence)
        {
            string clean = Sanitize(sentence);
            if (clean.Length == 0) return clean;

            char last = clean[clean.Length - 1];
            if (last == '!') clean = clean.Substring(0, clean.Length - 1) + ".";
            else if (last != '.' && last != '?') clean += ".";

            return char.ToUpperInvariant(clean[0]) + clean.Substring(1);
        }

        public static string Sanitize(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            var sb = new StringBuilder(text.Length);
            bool space = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<' || c == '>' || c == '{' || c == '}') continue;
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    space = sb.Length > 0;
                    continue;
                }
                if (space)
                {
                    sb.Append(' ');
                    space = false;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
