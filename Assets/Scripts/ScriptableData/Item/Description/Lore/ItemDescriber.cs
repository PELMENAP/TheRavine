using System;
using System.Collections.Generic;

namespace TheRavine.Lore
{
    public sealed class ItemDescriber
    {
        private const int FactSentences = PhraseComposer.MaxSentences - 1;

        private static readonly KnowledgeLevel[] StepDownOrder =
        {
            KnowledgeLevel.Known,
            KnowledgeLevel.Partial,
            KnowledgeLevel.Rumor,
            KnowledgeLevel.Wrong,
            KnowledgeLevel.Wonder
        };

        private readonly IKnowledgeSource _knowledge;
        private readonly ItemDescriptionRules _rules;
        private readonly FolkloreMemory _memory;
        private readonly Func<int, int> _random;

        public ItemDescriber(IKnowledgeSource knowledge, ItemDescriptionRules rules, FolkloreMemory memory, Func<int, int> random)
        {
            _knowledge = knowledge;
            _rules = rules;
            _memory = memory;
            _random = random;
        }

        public ItemDescriptionRules Rules => _rules;

        private struct Fact
        {
            public string FacetId;
            public KnowledgeLevel Level;
            public string Phrase;
        }

        public string Describe(in ItemLore lore, ulong observerId, in PlayerContext observer)
        {
            if (lore == null || lore.facets == null || lore.facets.Length == 0) return string.Empty;

            var ordered = OrderBySalience(lore.facets);
            if (ordered.Count == 0) return string.Empty;

            string itemId = lore.itemId ?? string.Empty;
            var facts = new List<Fact>(2);
            int limit = Math.Max(1, _rules.maxFacets);
            for (int rank = 0; rank < ordered.Count && facts.Count < limit; rank++)
            {
                var facet = ordered[rank];
                var level = StepDown(facet, _knowledge.Get(observerId, itemId, facet.id, rank, observer));
                if (level == KnowledgeLevel.Unknown) continue;

                var phrases = LoreVocabulary.GetPhrases(facet, level);
                int variant = _memory.Variant(observerId, itemId, facet.id, level, phrases.Length, _random);
                if (variant < 0) continue;

                facts.Add(new Fact { FacetId = facet.id, Level = level, Phrase = phrases[variant] });
            }
            if (facts.Count == 0) return string.Empty;

            var sentences = new List<string>(PhraseComposer.MaxSentences);
            string display = PhraseComposer.DisplayName(lore);
            int doubtTier = _rules.DoubtTier(observer.Doubt);

            var first = facts[0];
            if (first.Level == KnowledgeLevel.Wonder)
            {
                AddSentence(sentences, display);
                AddSentence(sentences, first.Phrase);
            }
            else
            {
                string fact = Decorate(first, observerId, itemId, doubtTier == ItemDescriptionRules.DoubtHint);
                AddSentence(sentences, PhraseComposer.Titled(display, fact));
            }

            for (int i = 1; i < facts.Count && sentences.Count < FactSentences; i++)
            {
                var next = facts[i];
                if (next.Level == KnowledgeLevel.Wonder)
                {
                    AddSentence(sentences, next.Phrase);
                    continue;
                }
                string connector = Choose(_rules.connectors, observerId, itemId, string.Empty, FolkloreSlot.Connector);
                string text = Decorate(next, observerId, itemId, false);
                AddSentence(sentences, string.IsNullOrEmpty(connector) ? text : connector.Trim() + " " + text);
            }

            if (sentences.Count < PhraseComposer.MaxSentences)
            {
                string tail = Tail(lore, ordered, observerId, observer, doubtTier, sentences);
                if (!string.IsNullOrEmpty(tail)) AddSentence(sentences, tail);
            }

            return string.Join(" ", sentences);
        }

        private string Decorate(Fact fact, ulong observerId, string itemId, bool allowHedge)
        {
            switch (fact.Level)
            {
                case KnowledgeLevel.Rumor:
                    if (PhraseComposer.StartsWithSaidTo(fact.Phrase)) return fact.Phrase;
                    return PhraseComposer.WithPrefix(Choose(_rules.rumorSources, observerId, itemId, fact.FacetId, FolkloreSlot.RumorSource), fact.Phrase);
                case KnowledgeLevel.Known:
                case KnowledgeLevel.Partial:
                    return allowHedge
                        ? PhraseComposer.WithPrefix(Choose(_rules.hedges, observerId, itemId, string.Empty, FolkloreSlot.Hedge), fact.Phrase)
                        : fact.Phrase;
                default:
                    return fact.Phrase;
            }
        }

        private string Tail(ItemLore lore, List<Facet> ordered, ulong observerId, in PlayerContext observer, int doubtTier, List<string> used)
        {
            string itemId = lore.itemId ?? string.Empty;
            switch (doubtTier)
            {
                case ItemDescriptionRules.DoubtDry:
                case ItemDescriptionRules.DoubtHint:
                    return ImpressionSentence(lore, observer.Lens);
                case ItemDescriptionRules.DoubtQuestions:
                {
                    var top = ordered[0];
                    var wonders = LoreVocabulary.GetPhrases(top, KnowledgeLevel.Wonder);
                    int variant = _memory.Variant(observerId, itemId, top.id, KnowledgeLevel.Wonder, wonders.Length, _random);
                    if (variant >= 0 && !IsUsed(used, wonders[variant])) return wonders[variant];
                    string generic = Choose(_rules.purposeQuestions, observerId, itemId, string.Empty, FolkloreSlot.Purpose);
                    return IsUsed(used, generic) ? null : generic;
                }
                default:
                {
                    string question = Choose(_rules.existentialQuestions, observerId, itemId, string.Empty, FolkloreSlot.Existential);
                    return IsUsed(used, question) ? null : question;
                }
            }
        }

        private string ImpressionSentence(ItemLore lore, string lens)
        {
            if (lore.impressions == null || string.IsNullOrEmpty(lens)) return null;
            for (int i = 0; i < lore.impressions.Length; i++)
            {
                var impression = lore.impressions[i];
                if (impression == null || string.IsNullOrWhiteSpace(impression.text)) continue;
                if (!string.Equals(impression.lens, lens, StringComparison.OrdinalIgnoreCase)) continue;
                return PhraseComposer.Titled(_rules.LensLabelFor(lens), impression.text);
            }
            return null;
        }

        private string Choose(string[] pool, ulong observerId, string itemId, string facetId, FolkloreSlot slot)
        {
            if (pool == null || pool.Length == 0) return string.Empty;
            int index = _memory.Choice(observerId, itemId, facetId, slot, pool.Length, _random);
            return index < 0 ? string.Empty : pool[index] ?? string.Empty;
        }

        private static void AddSentence(List<string> sentences, string raw)
        {
            string sentence = PhraseComposer.Finish(raw);
            if (sentence.Length == 0 || IsUsed(sentences, sentence)) return;
            sentences.Add(sentence);
        }

        private static bool IsUsed(List<string> sentences, string candidate)
        {
            if (string.IsNullOrEmpty(candidate)) return true;
            string finished = PhraseComposer.Finish(candidate);
            for (int i = 0; i < sentences.Count; i++)
                if (string.Equals(sentences[i], finished, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static KnowledgeLevel StepDown(Facet facet, KnowledgeLevel wanted)
        {
            if (wanted == KnowledgeLevel.Unknown) return KnowledgeLevel.Unknown;

            int start = Array.IndexOf(StepDownOrder, wanted);
            for (int i = start; i < StepDownOrder.Length; i++)
            {
                if (HasPhrase(LoreVocabulary.GetPhrases(facet, StepDownOrder[i]))) return StepDownOrder[i];
            }
            return KnowledgeLevel.Unknown;
        }

        private static bool HasPhrase(string[] phrases)
        {
            for (int i = 0; i < phrases.Length; i++)
                if (!string.IsNullOrWhiteSpace(phrases[i])) return true;
            return false;
        }

        private static List<Facet> OrderBySalience(Facet[] facets)
        {
            var list = new List<Facet>(facets.Length);
            for (int i = 0; i < facets.Length; i++)
            {
                if (facets[i] == null) continue;
                int at = list.Count;
                while (at > 0 && list[at - 1].salience < facets[i].salience) at--;
                list.Insert(at, facets[i]);
            }
            return list;
        }
    }
}
