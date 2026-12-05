using System;
using System.Collections.Generic;

namespace TheRavine.Lore
{
    public static class ItemLoreValidator
    {
        public const int MaxPhraseLength = 90;
        public const int ImpressionCount = 5;
        public const int KnownCount = 3;
        public const int MinVariants = 4;
        public const int MaxVariants = 6;

        // Must mirror the "Not in the Hollow" line of docs/lore_authoring/LORE_1_system_prompt.md.
        public static readonly string[] ForbiddenWorldWords =
        {
            "river", "swamp", "autumn", "willow", "briar", "snake", "leather", "blade", "snare", "scout", "insect", "sap"
        };

        private static readonly string[] QuantityWords = { "twice", "double", "half", "triple", "thrice", "times" };
        private static readonly string[] NumberWords =
        {
            "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
            "hundred", "thousand", "first", "second", "third", "once"
        };
        private static readonly string[] BadFirstWords = { "is", "are", "was", "were", "has", "have", "had" };
        private static readonly string[] RumorOpeners =
        {
            "in nest-memory,", "by nest-memory,", "to believers,", "to doubters,", "among townsfolk,", "supposedly", "rumored", "they say"
        };

        private const string LevelKnown = "known";
        private const string LevelPartial = "partial";
        private const string LevelRumor = "rumor";
        private const string LevelWrong = "wrong";
        private const string LevelWonder = "wonder";
        private const string LevelImpressions = "impressions";
        private const string SaidTo = "said to";

        private readonly struct Token
        {
            public readonly string Text;
            public readonly int Start;

            public Token(string text, int start)
            {
                Text = text;
                Start = start;
            }
        }

        private sealed class Context
        {
            public string HeadNoun;
            public string FullName;
            public List<string> Errors;
            public List<string> Warnings;

            public void Error(string facet, string level, string phrase, string reason)
            {
                Errors.Add(Format(facet, level, phrase, reason));
            }

            public void Warn(string facet, string level, string phrase, string reason)
            {
                Warnings?.Add(Format(facet, level, phrase, reason));
            }

            private static string Format(string facet, string level, string phrase, string reason)
            {
                return $"{facet} | {level} | {phrase} | {reason}";
            }
        }

        public static bool Validate(ItemLore lore, List<string> errors, List<string> warnings)
        {
            int before = errors.Count;
            if (lore == null)
            {
                errors.Add("item | - | - | no lore object");
                return false;
            }

            string itemLabel = string.IsNullOrEmpty(lore.itemId) ? "item" : lore.itemId;
            var ctx = new Context { Errors = errors, Warnings = warnings };

            if (string.IsNullOrEmpty(lore.itemId)) ctx.Error("item", "-", "-", "missing itemId");
            else if (!LoreVocabulary.IsPlainId(lore.itemId)) ctx.Error("item", "-", lore.itemId, "itemId is not a plain id (letters, digits, _ and -)");

            if (lore.names == null)
            {
                ctx.Error("names", "-", "-", "missing names");
            }
            else
            {
                if (!LoreVocabulary.IsNumber(lore.names.number))
                    ctx.Error("names", "-", lore.names.number ?? "-", "number must be sg, pl or mass");
                if (string.IsNullOrWhiteSpace(lore.names.name))
                    ctx.Error("names", "-", "-", "missing name");
                else
                {
                    ctx.FullName = lore.names.name.Trim();
                    ctx.HeadNoun = LastWord(ctx.FullName);
                }
            }

            if (lore.facets == null || lore.facets.Length == 0)
            {
                ctx.Error(itemLabel, "-", "-", "no facets");
            }
            else
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var knownTexts = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < lore.facets.Length; i++)
                {
                    var facet = lore.facets[i];
                    if (facet?.known == null) continue;
                    for (int k = 0; k < facet.known.Length; k++)
                        if (facet.known[k] != null) knownTexts.Add(facet.known[k]);
                }

                int confusedCount = 0;
                for (int i = 0; i < lore.facets.Length; i++)
                    ValidateFacet(lore.facets[i], i, ids, knownTexts, ctx, ref confusedCount);

                if (confusedCount > 1)
                    ctx.Error(itemLabel, LevelWrong, "-", "more than one non-empty confusedWith in the item");
            }

            ValidateImpressions(lore.impressions, ctx);
            return errors.Count == before;
        }

        public static bool ValidateIndex(LoreIndex index, List<string> errors)
        {
            int before = errors.Count;
            if (index == null || index.items == null || index.items.Length == 0)
            {
                errors.Add("index | index | - | no items");
                return false;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < index.items.Length; i++)
            {
                var entry = index.items[i];
                ValidateIndexEntry(entry, errors);
                if (entry != null && !string.IsNullOrEmpty(entry.itemId) && !ids.Add(entry.itemId))
                    errors.Add($"{entry.itemId} | index | - | duplicate itemId");
            }
            return errors.Count == before;
        }

        public static bool ValidateIndexEntry(LoreIndexEntry entry, List<string> errors)
        {
            int before = errors.Count;
            if (entry == null)
            {
                errors.Add("index | index | - | empty entry");
                return false;
            }

            string label = string.IsNullOrEmpty(entry.itemId) ? "index" : entry.itemId;
            if (!LoreVocabulary.IsPlainId(entry.itemId)) errors.Add($"{label} | index | {entry.itemId ?? "-"} | itemId is not a plain id");
            if (!LoreVocabulary.IsNumber(entry.number)) errors.Add($"{label} | index | {entry.number ?? "-"} | number must be sg, pl or mass");
            if (!string.IsNullOrEmpty(entry.species) && !LoreVocabulary.IsPlainId(entry.species)) errors.Add($"{label} | index | {entry.species} | species is not a plain id");
            if (!string.IsNullOrEmpty(entry.genus) && !LoreVocabulary.IsPlainId(entry.genus)) errors.Add($"{label} | index | {entry.genus} | genus is not a plain id");

            string name = entry.name;
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add($"{label} | index | - | missing name");
            }
            else
            {
                if (name.Length > MaxPhraseLength) errors.Add($"{label} | index | {name} | name longer than {MaxPhraseLength} characters");
                for (int i = 0; i < name.Length; i++)
                {
                    char c = name[i];
                    if (c == '<' || c == '>' || c == '{' || c == '}' || c == '[' || c == ']' || char.IsDigit(c) || IsQuote(c) || char.IsControl(c) || c == '\u2028' || c == '\u2029')
                    {
                        errors.Add($"{label} | index | {name} | name contains a forbidden character, digit, quotation mark or line break");
                        break;
                    }
                }
            }
            return errors.Count == before;
        }

        public static void CheckNameLeaks(ItemLore lore, List<string> errors)
        {
            if (lore == null || lore.names == null || string.IsNullOrWhiteSpace(lore.names.name)) return;

            var ctx = new Context { Errors = errors, FullName = lore.names.name.Trim() };
            ctx.HeadNoun = LastWord(ctx.FullName);

            if (lore.facets != null)
            {
                for (int i = 0; i < lore.facets.Length; i++)
                {
                    var facet = lore.facets[i];
                    if (facet == null) continue;
                    string id = string.IsNullOrEmpty(facet.id) ? $"#{i}" : facet.id;
                    LeakCheck(id, LevelKnown, facet.known, ctx);
                    LeakCheck(id, LevelPartial, facet.partial, ctx);
                    LeakCheck(id, LevelRumor, facet.rumor, ctx);
                    LeakCheck(id, LevelWrong, LoreVocabulary.GetPhrases(facet, KnowledgeLevel.Wrong), ctx);
                }
            }

            if (lore.impressions != null)
            {
                for (int i = 0; i < lore.impressions.Length; i++)
                    if (lore.impressions[i] != null)
                        LeakCheck(LevelImpressions, LevelImpressions, new[] { lore.impressions[i].text }, ctx);
            }
        }

        private static void LeakCheck(string facetId, string level, string[] phrases, Context ctx)
        {
            if (phrases == null) return;
            for (int i = 0; i < phrases.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(phrases[i])) continue;
                CheckHeadNoun(facetId, level, phrases[i], Tokenize(phrases[i]), ctx);
            }
        }

        private static void ValidateFacet(Facet facet, int index, HashSet<string> ids, HashSet<string> knownTexts, Context ctx, ref int confusedCount)
        {
            if (facet == null)
            {
                ctx.Error($"#{index}", "-", "-", "empty facet entry");
                return;
            }

            string id = string.IsNullOrEmpty(facet.id) ? $"#{index}" : facet.id;
            if (string.IsNullOrEmpty(facet.id)) ctx.Error(id, "-", "-", "missing facet id");
            else if (!ids.Add(facet.id)) ctx.Error(id, "-", "-", "duplicate facet id");

            if (!LoreVocabulary.IsKind(facet.kind)) ctx.Error(id, "-", facet.kind ?? "-", "kind must be material, use, danger, origin or look");
            if (facet.salience < 1 || facet.salience > 5) ctx.Error(id, "-", facet.salience.ToString(), "salience must be 1 to 5");

            CheckFragments(id, LevelKnown, facet.known, ctx);
            CheckFragments(id, LevelPartial, facet.partial, ctx);
            CheckFragments(id, LevelRumor, facet.rumor, ctx);
            CheckFragments(id, LevelWonder, facet.wonder, ctx, true);

            CheckCount(id, LevelKnown, facet.known, KnownCount, KnownCount, true, ctx);
            CheckCount(id, LevelPartial, facet.partial, MinVariants, MaxVariants, true, ctx);
            CheckCount(id, LevelRumor, facet.rumor, MinVariants, MaxVariants, true, ctx);
            CheckCount(id, LevelWonder, facet.wonder, MinVariants, MaxVariants, false, ctx);
            CheckWrongCount(id, facet.wrong, ctx);

            if (facet.wrong != null)
            {
                var wrongTexts = new string[facet.wrong.Length];
                for (int i = 0; i < facet.wrong.Length; i++)
                {
                    var belief = facet.wrong[i];
                    if (belief == null)
                    {
                        ctx.Error(id, LevelWrong, "-", "empty wrong entry");
                        continue;
                    }
                    wrongTexts[i] = belief.text;
                    CheckPhrase(id, LevelWrong, belief.text, false, ctx);
                    if (belief.text != null && knownTexts.Contains(belief.text))
                        ctx.Error(id, LevelWrong, belief.text, "wrong text equals a known text");
                    if (!string.IsNullOrEmpty(belief.confusedWith))
                    {
                        confusedCount++;
                        if (!LoreVocabulary.IsPlainId(belief.confusedWith))
                            ctx.Error(id, LevelWrong, belief.confusedWith, "confusedWith is not a plain id");
                    }
                }
                CheckStarts(id, LevelWrong, wrongTexts, ctx);
            }

            CheckStarts(id, LevelKnown, facet.known, ctx);
            CheckStarts(id, LevelPartial, facet.partial, ctx);
            CheckStarts(id, LevelRumor, facet.rumor, ctx);
            CheckStarts(id, LevelWonder, facet.wonder, ctx);

            if (facet.rumor != null)
            {
                for (int i = 0; i < facet.rumor.Length; i++)
                {
                    string phrase = facet.rumor[i];
                    if (phrase == null) continue;
                    string opener = FindOpener(phrase);
                    if (opener != null) ctx.Warn(id, LevelRumor, phrase, "rumor begins with a source or hedge opener: " + opener);
                }
            }
        }

        private static void ValidateImpressions(Impression[] impressions, Context ctx)
        {
            if (impressions == null || impressions.Length == 0) return;

            if (impressions.Length != ImpressionCount)
                ctx.Error(LevelImpressions, LevelImpressions, "-", $"impressions must have exactly {ImpressionCount} entries, found {impressions.Length}");

            var lenses = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < impressions.Length; i++)
            {
                var impression = impressions[i];
                if (impression == null)
                {
                    ctx.Error(LevelImpressions, LevelImpressions, "-", "empty impression entry");
                    continue;
                }
                if (!LoreVocabulary.IsLens(impression.lens))
                    ctx.Error(LevelImpressions, LevelImpressions, impression.lens ?? "-", "unknown lens");
                else if (!lenses.Add(impression.lens))
                    ctx.Error(LevelImpressions, LevelImpressions, impression.lens, "lens repeated");
                CheckPhrase(LevelImpressions, LevelImpressions, impression.text, false, ctx);
            }
        }

        private static void CheckFragments(string facetId, string level, string[] phrases, Context ctx, bool isWonder = false)
        {
            if (phrases == null) return;
            for (int i = 0; i < phrases.Length; i++) CheckPhrase(facetId, level, phrases[i], isWonder, ctx);
        }

        private static void CheckCount(string facetId, string level, string[] phrases, int min, int max, bool mayBeEmpty, Context ctx)
        {
            int count = phrases == null ? 0 : phrases.Length;
            if (count == 0)
            {
                if (!mayBeEmpty) ctx.Error(facetId, level, "-", "must not be empty");
                return;
            }
            if (count < min || count > max)
                ctx.Error(facetId, level, "-", min == max ? $"needs exactly {min} variants (or none), found {count}" : $"needs {min} to {max} variants, found {count}");
        }

        private static void CheckWrongCount(string facetId, WrongBelief[] wrong, Context ctx)
        {
            int count = wrong == null ? 0 : wrong.Length;
            if (count == 0)
            {
                ctx.Error(facetId, LevelWrong, "-", "must not be empty");
                return;
            }
            if (count < MinVariants || count > MaxVariants)
                ctx.Error(facetId, LevelWrong, "-", $"needs {MinVariants} to {MaxVariants} variants, found {count}");
        }

        private static void CheckStarts(string facetId, string level, string[] phrases, Context ctx)
        {
            if (phrases == null) return;

            int saidTo = 0;
            var firstWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < phrases.Length; i++)
            {
                string phrase = phrases[i];
                if (string.IsNullOrWhiteSpace(phrase)) continue;
                if (phrase.TrimStart().StartsWith(SaidTo, StringComparison.OrdinalIgnoreCase)) saidTo++;

                var tokens = Tokenize(phrase);
                if (tokens.Count == 0) continue;
                string first = tokens[0].Text;
                if (!firstWords.Add(first) && reported.Add(first))
                    ctx.Warn(facetId, level, phrase, "two variants start with the same word: " + first);
            }
            if (saidTo > 1) ctx.Warn(facetId, level, SaidTo, "more than one variant begins with said to");
        }

        private static void CheckPhrase(string facetId, string level, string phrase, bool isWonder, Context ctx)
        {
            if (string.IsNullOrWhiteSpace(phrase))
            {
                ctx.Error(facetId, level, phrase ?? "-", "empty phrase");
                return;
            }

            if (phrase.Length > MaxPhraseLength) ctx.Error(facetId, level, phrase, $"longer than {MaxPhraseLength} characters");

            bool forbiddenChar = false, digit = false, quote = false, lineBreak = false;
            for (int i = 0; i < phrase.Length; i++)
            {
                char c = phrase[i];
                if (c == '<' || c == '>' || c == '{' || c == '}' || c == '[' || c == ']') forbiddenChar = true;
                else if (char.IsDigit(c)) digit = true;
                else if (IsQuote(c)) quote = true;
                else if (c == '\n' || c == '\r' || c == '\u2028' || c == '\u2029') lineBreak = true;
            }
            if (forbiddenChar) ctx.Error(facetId, level, phrase, "contains a forbidden character (< > { } [ ])");
            if (digit) ctx.Error(facetId, level, phrase, "contains a digit");
            if (quote) ctx.Error(facetId, level, phrase, "contains a quotation mark");
            if (lineBreak) ctx.Error(facetId, level, phrase, "contains a line break");

            char first = phrase.TrimStart()[0];
            char last = phrase.TrimEnd()[phrase.TrimEnd().Length - 1];
            if (isWonder)
            {
                if (!char.IsUpper(first)) ctx.Error(facetId, level, phrase, "wonder must start with a capital letter");
                if (last != '?') ctx.Error(facetId, level, phrase, "wonder must end with ?");
            }
            else
            {
                if (char.IsUpper(first)) ctx.Error(facetId, level, phrase, "fragment starts with a capital letter");
                if (last == '.' || last == '!' || last == '?') ctx.Error(facetId, level, phrase, "fragment ends with terminal punctuation");
            }

            var tokens = Tokenize(phrase);
            bool reportedIt = false, reportedThey = false;
            for (int i = 0; i < tokens.Count; i++)
            {
                string word = tokens[i].Text;
                if (!reportedIt && EqualsIgnoreCase(word, "it")) { ctx.Error(facetId, level, phrase, "contains the word it"); reportedIt = true; }
                if (!reportedThey && EqualsIgnoreCase(word, "they")) { ctx.Error(facetId, level, phrase, "contains the word they"); reportedThey = true; }
            }

            if (isWonder)
            {
                if (HasWord(tokens, "its")) ctx.Error(facetId, level, phrase, "wonder contains the word its");
            }
            else
            {
                if (HasWord(tokens, "this")) ctx.Error(facetId, level, phrase, "fragment contains the word this");
                if (HasWord(tokens, "these")) ctx.Error(facetId, level, phrase, "fragment contains the word these");
                if (HasWord(tokens, "those")) ctx.Error(facetId, level, phrase, "fragment contains the word those");
                if (tokens.Count > 0 && Contains(BadFirstWords, tokens[0].Text))
                    ctx.Error(facetId, level, phrase, "fragment starts with " + tokens[0].Text);
                CheckHeadNoun(facetId, level, phrase, tokens, ctx);
            }

            for (int i = 0; i < QuantityWords.Length; i++)
                if (HasWord(tokens, QuantityWords[i]))
                    ctx.Error(facetId, level, phrase, "contains the quantity word " + QuantityWords[i]);

            for (int i = 0; i < tokens.Count; i++)
            {
                string lower = tokens[i].Text.ToLowerInvariant();
                bool midPhraseCapital = i > 0 && char.IsUpper(tokens[i].Text[0]);
                if (!midPhraseCapital && Contains(NumberWords, lower))
                    ctx.Warn(facetId, level, phrase, "contains the number word " + lower);
                if (Contains(ForbiddenWorldWords, lower))
                    ctx.Warn(facetId, level, phrase, "contains the word that is not in the Hollow: " + lower);
            }
        }

        private static void CheckHeadNoun(string facetId, string level, string phrase, List<Token> tokens, Context ctx)
        {
            if (!string.IsNullOrEmpty(ctx.HeadNoun))
            {
                string head = ctx.HeadNoun.ToLowerInvariant();
                for (int i = 0; i < tokens.Count; i++)
                {
                    if (string.Equals(tokens[i].Text, head, StringComparison.Ordinal))
                    {
                        ctx.Error(facetId, level, phrase, "contains the head noun of the item: " + head);
                        break;
                    }
                }
            }

            if (!string.IsNullOrEmpty(ctx.FullName) && ContainsPhrase(phrase, ctx.FullName))
                ctx.Error(facetId, level, phrase, "contains the name of the item: " + ctx.FullName);
        }

        private static bool ContainsPhrase(string text, string phrase)
        {
            int from = 0;
            while (from <= text.Length - phrase.Length)
            {
                int at = text.IndexOf(phrase, from, StringComparison.OrdinalIgnoreCase);
                if (at < 0) return false;
                bool leftOk = at == 0 || !char.IsLetter(text[at - 1]);
                int end = at + phrase.Length;
                bool rightOk = end >= text.Length || !char.IsLetter(text[end]);
                if (leftOk && rightOk) return true;
                from = at + 1;
            }
            return false;
        }

        private static string FindOpener(string phrase)
        {
            string trimmed = phrase.TrimStart();
            for (int i = 0; i < RumorOpeners.Length; i++)
                if (trimmed.StartsWith(RumorOpeners[i], StringComparison.OrdinalIgnoreCase)) return RumorOpeners[i];
            return null;
        }

        private static List<Token> Tokenize(string text)
        {
            var tokens = new List<Token>();
            int start = -1;
            for (int i = 0; i <= text.Length; i++)
            {
                bool letter = i < text.Length && char.IsLetter(text[i]);
                if (letter)
                {
                    if (start < 0) start = i;
                }
                else if (start >= 0)
                {
                    tokens.Add(new Token(text.Substring(start, i - start), start));
                    start = -1;
                }
            }
            return tokens;
        }

        private static string LastWord(string name)
        {
            var tokens = Tokenize(name);
            return tokens.Count == 0 ? string.Empty : tokens[tokens.Count - 1].Text;
        }

        private static bool HasWord(List<Token> tokens, string word)
        {
            for (int i = 0; i < tokens.Count; i++)
                if (EqualsIgnoreCase(tokens[i].Text, word)) return true;
            return false;
        }

        private static bool Contains(string[] set, string value)
        {
            for (int i = 0; i < set.Length; i++)
                if (EqualsIgnoreCase(set[i], value)) return true;
            return false;
        }

        private static bool EqualsIgnoreCase(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static bool IsQuote(char c)
        {
            return c == '"' || c == '\u201C' || c == '\u201D' || c == '\u201E' || c == '\u00AB' || c == '\u00BB' || c == '`';
        }
    }
}
