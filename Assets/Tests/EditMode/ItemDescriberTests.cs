using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TheRavine.Lore;
using UnityEngine;
using UnityEngine.TestTools;

[Category("Core")]
public class ItemDescriberTests
{
    private static readonly string[] Starts = { "cut", "dragged", "pulled", "carried", "worn", "kept" };
    private static readonly string[] WonderStarts = { "Why", "How", "Where", "Who", "Which", "When" };

    private ItemDescriptionRules _rules;
    private int _next;

    [SetUp]
    public void SetUp()
    {
        _rules = new ItemDescriptionRules();
        _next = 0;
    }

    internal static Facet MakeFacet(string id, string kind, int salience, string tag)
    {
        var facet = new Facet { id = id, kind = kind, salience = salience };
        facet.known = new string[3];
        for (int i = 0; i < 3; i++) facet.known[i] = $"{Starts[i]} {tag} known";
        facet.partial = new string[4];
        facet.rumor = new string[4];
        facet.wrong = new WrongBelief[4];
        facet.wonder = new string[4];
        for (int i = 0; i < 4; i++)
        {
            facet.partial[i] = $"{Starts[i]} {tag} partial";
            facet.rumor[i] = $"{Starts[i]} {tag} rumor";
            facet.wrong[i] = new WrongBelief { text = $"{Starts[i]} {tag} wrong", confusedWith = string.Empty };
            facet.wonder[i] = $"{WonderStarts[i]} does {tag} wonder shape this thing?";
        }
        return facet;
    }

    internal static ItemLore MakeLore(string name = "rusted gear", string number = "sg", bool impressions = true)
    {
        var lore = new ItemLore
        {
            itemId = "rusted_gear",
            names = new ItemNames { name = name, number = number },
            facets = new[]
            {
                MakeFacet("look", "look", 2, "charlie"),
                MakeFacet("origin", "origin", 5, "alfa"),
                MakeFacet("use", "use", 4, "bravo")
            },
            impressions = impressions
                ? new[]
                {
                    new Impression { lens = "hungry", text = "smelling faintly of marrow" },
                    new Impression { lens = "wary", text = "a row of teeth waiting" },
                    new Impression { lens = "curious", text = "strangely warm under a paw" },
                    new Impression { lens = "handy", text = "good in the grip" },
                    new Impression { lens = "elder", text = "the shape the old ones kept" }
                }
                : null
        };
        return lore;
    }

    private static PlayerContext Observer(float expertise, float doubt, string lens = "curious")
    {
        return new PlayerContext
        {
            Name = "tester",
            ProfessionId = "none",
            Expertise = expertise,
            Doubt = doubt,
            KnownFacts = Array.Empty<string>(),
            Lens = lens
        };
    }

    private ItemDescriber Describer(IKnowledgeSource knowledge = null, ItemDescriptionRules rules = null, Func<int, int> random = null)
    {
        rules ??= _rules;
        return new ItemDescriber(knowledge ?? new ExpertiseKnowledgeSource(rules), rules, new FolkloreMemory(), random ?? (n => _next % n));
    }

    private string Describe(ItemLore lore, float expertise, float doubt, string lens = "curious", ItemDescriber describer = null, ulong observerId = 1)
    {
        describer ??= Describer();
        return describer.Describe(lore, observerId, Observer(expertise, doubt, lens));
    }

    private static List<string> Sentences(string text)
    {
        var list = new List<string>();
        foreach (string part in Regex.Split(text, @"(?<=[.?])\s+"))
            if (part.Length > 0) list.Add(part);
        return list;
    }

    private static IEnumerable<string> PhrasesOf(ItemLore lore, KnowledgeLevel level)
    {
        foreach (var facet in lore.facets)
            foreach (string phrase in LoreVocabulary.GetPhrases(facet, level))
                yield return phrase;
    }

    private sealed class FixedKnowledge : IKnowledgeSource
    {
        private readonly KnowledgeLevel _level;

        public FixedKnowledge(KnowledgeLevel level)
        {
            _level = level;
        }

        public KnowledgeLevel Get(ulong observerId, string itemId, string facetId, int facetRank, in PlayerContext observer) => _level;
    }

    [Test]
    public void ExpertDescriptionContainsOnlyKnownPhrases()
    {
        var lore = MakeLore(impressions: false);
        string text = Describe(lore, 0.9f, 0.9f);

        Assert.AreEqual("A rusted gear — cut alfa known. Also: cut bravo known.", text);
        foreach (var level in new[] { KnowledgeLevel.Partial, KnowledgeLevel.Rumor, KnowledgeLevel.Wrong, KnowledgeLevel.Wonder })
            foreach (string phrase in PhrasesOf(lore, level))
                Assert.IsFalse(text.Contains(phrase), phrase);
    }

    [Test]
    public void LaymanDescriptionNeverContainsAKnownPhrase()
    {
        var lore = MakeLore();
        foreach (float doubt in new[] { 0.1f, 0.3f, 0.6f, 0.9f })
        {
            string text = Describe(lore, 0.0f, doubt);
            foreach (string phrase in PhrasesOf(lore, KnowledgeLevel.Known))
                Assert.IsFalse(text.Contains(phrase), phrase);
            Assert.IsTrue(text.Contains("cut alfa wrong"));
        }
    }

    [Test]
    public void WonderPhraseStandsAloneAsItsOwnSentence()
    {
        string text = Describe(MakeLore(), 0.0f, 0.9f, "none");
        Assert.AreEqual("A rusted gear — cut alfa wrong. Why does bravo wonder shape this thing?", text);
    }

    [Test]
    public void SameObserverGetsTheSameTextAndAnotherMayDiffer()
    {
        var lore = MakeLore(impressions: false);
        var describer = Describer();

        _next = 0;
        string first = describer.Describe(lore, 1, Observer(0.9f, 0.9f));
        _next = 2;
        string again = describer.Describe(lore, 1, Observer(0.9f, 0.9f));
        string other = describer.Describe(lore, 2, Observer(0.9f, 0.9f));

        Assert.AreEqual(first, again);
        Assert.AreNotEqual(first, other);
    }

    [Test]
    public void AtMostThreeSentencesAndNoMarkupForEveryTier()
    {
        var lore = MakeLore();
        lore.names.name = "rusted <b>gear";
        lore.facets[1].known[0] = "cut {alfa} <i>known";
        foreach (float expertise in new[] { 0.0f, 0.3f, 0.6f, 0.9f })
        {
            foreach (float doubt in new[] { 0.1f, 0.3f, 0.6f, 0.9f })
            {
                string text = Describe(lore, expertise, doubt);
                Assert.IsNotEmpty(text);
                Assert.LessOrEqual(Sentences(text).Count, 3, text);
                foreach (char c in "<>{}") Assert.IsFalse(text.Contains(c.ToString()), text);
                foreach (string sentence in Sentences(text))
                {
                    Assert.IsTrue(sentence.EndsWith(".") || sentence.EndsWith("?"), sentence);
                    Assert.IsTrue(char.IsUpper(sentence[0]), sentence);
                }
                Assert.IsFalse(text.Contains("  "));
            }
        }
    }

    [Test]
    public void ItemWithoutUsableFacetsReturnsEmpty()
    {
        var empty = MakeLore();
        empty.facets = Array.Empty<Facet>();
        Assert.AreEqual(string.Empty, Describe(empty, 0.9f, 0.9f));

        var none = MakeLore();
        none.facets = null;
        Assert.AreEqual(string.Empty, Describe(none, 0.9f, 0.9f));

        var hollow = MakeLore();
        foreach (var facet in hollow.facets)
        {
            facet.known = Array.Empty<string>();
            facet.partial = Array.Empty<string>();
            facet.rumor = Array.Empty<string>();
            facet.wrong = Array.Empty<WrongBelief>();
            facet.wonder = Array.Empty<string>();
        }
        Assert.AreEqual(string.Empty, Describe(hollow, 0.9f, 0.9f));
    }

    [Test]
    public void TiersFollowTheOldThresholds()
    {
        Assert.AreEqual(3, _rules.ExpertiseTier(0.8f));
        Assert.AreEqual(2, _rules.ExpertiseTier(0.79f));
        Assert.AreEqual(2, _rules.ExpertiseTier(0.5f));
        Assert.AreEqual(1, _rules.ExpertiseTier(0.49f));
        Assert.AreEqual(1, _rules.ExpertiseTier(0.2f));
        Assert.AreEqual(0, _rules.ExpertiseTier(0.19f));
        Assert.AreEqual(3, _rules.DoubtTier(0.8f));
        Assert.AreEqual(2, _rules.DoubtTier(0.5f));
        Assert.AreEqual(1, _rules.DoubtTier(0.2f));
        Assert.AreEqual(0, _rules.DoubtTier(0.0f));
    }

    [Test]
    public void KnowledgePlanFollowsTheExpertiseTier()
    {
        var source = new ExpertiseKnowledgeSource(_rules);
        var expert = Observer(0.9f, 0f);
        var familiar = Observer(0.6f, 0f);
        var heard = Observer(0.3f, 0f);
        var layman = Observer(0.0f, 0f);

        Assert.AreEqual(KnowledgeLevel.Known, source.Get(1, "x", "a", 1, expert));
        Assert.AreEqual(KnowledgeLevel.Known, source.Get(1, "x", "a", 0, familiar));
        Assert.AreEqual(KnowledgeLevel.Partial, source.Get(1, "x", "a", 1, familiar));
        Assert.AreEqual(KnowledgeLevel.Rumor, source.Get(1, "x", "a", 0, heard));
        Assert.AreEqual(KnowledgeLevel.Wrong, source.Get(1, "x", "a", 1, heard));
        Assert.AreEqual(KnowledgeLevel.Wrong, source.Get(1, "x", "a", 0, layman));
        Assert.AreEqual(KnowledgeLevel.Wonder, source.Get(1, "x", "a", 1, layman));
    }

    [Test]
    public void DryDoubtEndsWithTheImpressionAndNeverHedges()
    {
        string text = Describe(MakeLore(), 0.9f, 0.9f);
        Assert.AreEqual("A rusted gear — cut alfa known. Also: cut bravo known. To a curious paw — strangely warm under a paw.", text);
        Assert.IsFalse(text.Contains("maybe"));
    }

    [Test]
    public void HintDoubtHedgesKnownAndAddsTheImpression()
    {
        string text = Describe(MakeLore(), 0.9f, 0.6f);
        Assert.AreEqual("A rusted gear — maybe cut alfa known. Also: cut bravo known. To a curious paw — strangely warm under a paw.", text);
    }

    [Test]
    public void HintDoubtHedgesPartialToo()
    {
        string text = Describe(MakeLore(), 0.6f, 0.6f);
        Assert.IsTrue(text.StartsWith("A rusted gear — maybe cut alfa known."), text);
        Assert.IsTrue(text.Contains("Also: cut bravo partial."), text);
    }

    [Test]
    public void QuestionDoubtEndsWithThePurposeQuestionFromTheTopFacet()
    {
        string text = Describe(MakeLore(), 0.9f, 0.3f);
        Assert.AreEqual("A rusted gear — cut alfa known. Also: cut bravo known. Why does alfa wonder shape this thing?", text);
    }

    [Test]
    public void QuestionDoubtFallsBackToAGenericPurposeQuestion()
    {
        var lore = MakeLore();
        lore.facets[1].wonder = Array.Empty<string>();
        string text = Describe(lore, 0.9f, 0.3f);
        Assert.IsTrue(text.EndsWith("What is this thing even for?"), text);
    }

    [Test]
    public void LowDoubtEndsWithAnExistentialQuestion()
    {
        string text = Describe(MakeLore(), 0.9f, 0.1f);
        Assert.IsTrue(text.EndsWith("Why does a thing like this exist at all?"), text);
    }

    [Test]
    public void EmptyLevelStepsDownInOrder()
    {
        var lore = MakeLore(impressions: false);
        lore.facets[1].known = Array.Empty<string>();
        Assert.IsTrue(Describe(lore, 0.9f, 0.9f).StartsWith("A rusted gear — cut alfa partial."));

        lore.facets[1].partial = Array.Empty<string>();
        Assert.IsTrue(Describe(lore, 0.9f, 0.9f).StartsWith("A rusted gear — in nest-memory, cut alfa rumor."));

        lore.facets[1].rumor = Array.Empty<string>();
        Assert.IsTrue(Describe(lore, 0.9f, 0.9f).StartsWith("A rusted gear — cut alfa wrong."));
    }

    [Test]
    public void FacetWithNothingIsSkippedAndTheNextOneIsUsed()
    {
        var lore = MakeLore(impressions: false);
        var top = lore.facets[1];
        top.known = top.partial = top.rumor = top.wonder = Array.Empty<string>();
        top.wrong = Array.Empty<WrongBelief>();

        string text = Describe(lore, 0.9f, 0.9f);
        Assert.AreEqual("A rusted gear — cut bravo known. Also: cut charlie known.", text);
    }

    [Test]
    public void WonderOnlyFacetGivesTheNameThenTheQuestion()
    {
        var lore = MakeLore(impressions: false);
        lore.facets = new[] { lore.facets[1] };
        var facet = lore.facets[0];
        facet.known = facet.partial = facet.rumor = Array.Empty<string>();
        facet.wrong = Array.Empty<WrongBelief>();

        string text = Describe(lore, 0.9f, 0.9f);
        Assert.AreEqual("A rusted gear. Why does alfa wonder shape this thing?", text);
    }

    [Test]
    public void ArticleFollowsNumberAndFirstLetter()
    {
        Assert.IsTrue(Describe(MakeLore("old lamp"), 0.9f, 0.9f).StartsWith("An old lamp — "));
        Assert.IsTrue(Describe(MakeLore("rusted gear"), 0.9f, 0.9f).StartsWith("A rusted gear — "));
        Assert.IsTrue(Describe(MakeLore("bone boots", "pl"), 0.9f, 0.9f).StartsWith("Bone boots — "));
        Assert.IsTrue(Describe(MakeLore("salt", "mass"), 0.9f, 0.9f).StartsWith("Salt — "));
    }

    [Test]
    public void RumorGetsASourceButNeverAHedge()
    {
        string text = Describe(MakeLore(), 0.3f, 0.6f);
        Assert.IsTrue(text.StartsWith("A rusted gear — in nest-memory, cut alfa rumor."), text);
        Assert.IsFalse(text.Contains("maybe"));
        Assert.AreEqual(1, Regex.Matches(text, "in nest-memory,").Count);
    }

    [Test]
    public void RumorSourceIsSkippedForSaidTo()
    {
        var lore = MakeLore();
        lore.facets[1].rumor[0] = "said to outlast the deepest roots";
        string text = Describe(lore, 0.3f, 0.6f);
        Assert.IsTrue(text.StartsWith("A rusted gear — said to outlast the deepest roots."), text);
        Assert.IsFalse(text.Contains("in nest-memory,"));
    }

    [Test]
    public void RumorAsTheSecondFactGetsASourceToo()
    {
        var describer = Describer(new FixedKnowledge(KnowledgeLevel.Rumor));
        string text = Describe(MakeLore(impressions: false), 0.9f, 0.9f, describer: describer);
        Assert.AreEqual("A rusted gear — in nest-memory, cut alfa rumor. Also: in nest-memory, cut bravo rumor.", text);
    }

    [Test]
    public void ImpressionUsesTheObserversLens()
    {
        var lore = MakeLore();
        Assert.IsTrue(Describe(lore, 0.9f, 0.9f, "elder").EndsWith("To an elder — the shape the old ones kept."));
        Assert.IsTrue(Describe(lore, 0.9f, 0.9f, "hungry").EndsWith("To a hungry belly — smelling faintly of marrow."));
    }

    [Test]
    public void NoImpressionMeansNoTail()
    {
        string noImpressions = Describe(MakeLore(impressions: false), 0.9f, 0.9f);
        Assert.IsFalse(noImpressions.Contains("To a"));

        var partial = MakeLore();
        partial.impressions = new[] { new Impression { lens = "wary", text = "a row of teeth waiting" } };
        Assert.IsFalse(Describe(partial, 0.9f, 0.9f, "curious").Contains("To a"));
        Assert.IsFalse(Describe(partial, 0.9f, 0.9f, null).Contains("To a"));
    }

    [Test]
    public void MissingLensLabelFallsBackToANeutralLabel()
    {
        var rules = new ItemDescriptionRules { lensLabels = Array.Empty<LensLabel>() };
        var describer = Describer(null, rules);
        string text = describer.Describe(MakeLore(), 1, Observer(0.9f, 0.9f, "curious"));
        Assert.IsTrue(text.EndsWith("To one who looks — strangely warm under a paw."), text);

        Assert.DoesNotThrow(() => new ItemDescriptionRules { lensLabels = null }.LensLabelFor("curious"));
    }

    [Test]
    public void ReadsTheTextAsDataWhenTheItemNameIsHostile()
    {
        var lore = MakeLore();
        lore.names.name = "  rusted\n  gear  <size=900>";
        string text = Describe(lore, 0.9f, 0.9f);
        Assert.IsFalse(text.Contains("<"));
        Assert.IsFalse(text.Contains("\n"));
        Assert.IsTrue(text.StartsWith("A rusted gear size=900 — "), text);
    }

    private sealed class InMemorySource : IItemLoreSource
    {
        public readonly Dictionary<string, string> Files = new();
        public readonly Dictionary<string, string> Groups = new();
        public readonly Dictionary<string, int> Loads = new();
        public string IndexJson;

        public bool TryLoad(string itemId, out string json)
        {
            Loads[itemId] = Loads.TryGetValue(itemId, out int count) ? count + 1 : 1;
            return Files.TryGetValue(itemId, out json);
        }

        public bool TryLoadGroup(string groupId, out string json)
        {
            string key = "group:" + groupId;
            Loads[key] = Loads.TryGetValue(key, out int count) ? count + 1 : 1;
            return Groups.TryGetValue(groupId, out json);
        }

        public bool TryLoadIndex(out string json)
        {
            json = IndexJson;
            return json != null;
        }

        public int TotalLoads
        {
            get
            {
                int total = 0;
                foreach (var pair in Loads) total += pair.Value;
                return total;
            }
        }
    }

    private static string JsonFor(string id)
    {
        var lore = MakeLore();
        lore.itemId = id;
        return JsonUtility.ToJson(lore);
    }

    [Test]
    public void RepositoryParsesValidJson()
    {
        var source = new InMemorySource();
        source.Files["rusted_gear"] = JsonFor("rusted_gear");
        var repository = new ItemLoreRepository(source, 4);

        Assert.IsTrue(repository.TryGet("rusted_gear", out var lore));
        Assert.AreEqual("rusted_gear", lore.itemId);
        Assert.AreEqual("rusted gear", lore.names.name);
        Assert.AreEqual(3, lore.facets.Length);
        Assert.AreEqual(5, lore.impressions.Length);
    }

    [Test]
    public void RepositoryReturnsFalseForMissingId()
    {
        var repository = new ItemLoreRepository(new InMemorySource(), 4);
        Assert.IsFalse(repository.TryGet("nothing_here", out var lore));
        Assert.IsNull(lore);
    }

    [Test]
    public void RepositoryRejectsInvalidJsonWithoutThrowing()
    {
        var source = new InMemorySource();
        source.Files["broken"] = "{ not json at all";
        var repository = new ItemLoreRepository(source, 4);

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] broken rejected"));
        Assert.IsFalse(repository.TryGet("broken", out var lore));
        Assert.IsNull(lore);
    }

    [Test]
    public void RepositoryRejectsDataThatFailsValidation()
    {
        var source = new InMemorySource();
        var lore = MakeLore();
        lore.itemId = "gone_wrong";
        lore.facets = Array.Empty<Facet>();
        source.Files["gone_wrong"] = JsonUtility.ToJson(lore);
        var repository = new ItemLoreRepository(source, 4);

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] gone_wrong rejected: .*no facets"));
        Assert.IsFalse(repository.TryGet("gone_wrong", out _));
        Assert.IsFalse(repository.TryGet("gone_wrong", out _));
        Assert.AreEqual(1, source.Loads["gone_wrong"]);
    }

    [Test]
    public void RepositoryRejectsAFileWhoseIdDiffersFromItsName()
    {
        var source = new InMemorySource();
        source.Files["other_name"] = JsonFor("rusted_gear");
        var repository = new ItemLoreRepository(source, 4);

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] other_name rejected"));
        Assert.IsFalse(repository.TryGet("other_name", out _));
    }

    [Test]
    public void RepositoryRemembersMissingItems()
    {
        var source = new InMemorySource();
        var repository = new ItemLoreRepository(source, 4);

        Assert.IsFalse(repository.TryGet("absent", out _));
        Assert.IsFalse(repository.TryGet("absent", out _));
        Assert.IsFalse(repository.TryGet("absent", out _));
        Assert.AreEqual(1, source.Loads["absent"]);
    }

    [Test]
    public void RepositoryEvictsTheOldestWhenFull()
    {
        var source = new InMemorySource();
        foreach (string id in new[] { "a", "b", "c" }) source.Files[id] = JsonFor(id);
        var repository = new ItemLoreRepository(source, 2);

        Assert.IsTrue(repository.TryGet("a", out _));
        Assert.IsTrue(repository.TryGet("b", out _));
        Assert.IsTrue(repository.TryGet("a", out _));
        Assert.IsTrue(repository.TryGet("c", out _));
        Assert.AreEqual(2, repository.CachedCount);

        Assert.IsTrue(repository.TryGet("a", out _));
        Assert.AreEqual(1, source.Loads["a"]);
        Assert.IsTrue(repository.TryGet("b", out _));
        Assert.AreEqual(2, source.Loads["b"]);
    }

    [Test]
    public void RepositoryNeverAsksTheSourceForAnUnsafeId()
    {
        var source = new InMemorySource();
        var repository = new ItemLoreRepository(source, 4);

        foreach (string id in new[] { "../secret", "a/b", "a\\b", "", null, "with space", "dot.dot" })
            Assert.IsFalse(repository.TryGet(id, out _), id ?? "null");

        Assert.AreEqual(0, source.TotalLoads);
        Assert.IsFalse(new ResourcesLoreSource().TryLoad("../secret", out _));
    }
}

[Category("Core")]
public class ItemLoreValidatorTests
{
    private static List<string> _errors;
    private static List<string> _warnings;

    [SetUp]
    public void SetUp()
    {
        _errors = new List<string>();
        _warnings = new List<string>();
    }

    private static bool Run(ItemLore lore)
    {
        _errors.Clear();
        _warnings.Clear();
        return ItemLoreValidator.Validate(lore, _errors, _warnings);
    }

    private static void ExpectError(ItemLore lore, string reason)
    {
        Assert.IsFalse(Run(lore), "expected an error: " + reason);
        Assert.IsTrue(_errors.Exists(e => e.Contains(reason)), $"no error with '{reason}' in: {string.Join(" // ", _errors)}");
    }

    private static void ExpectClean(ItemLore lore)
    {
        Assert.IsTrue(Run(lore), string.Join(" // ", _errors));
    }

    private static void ExpectWarning(ItemLore lore, string reason)
    {
        Assert.IsTrue(Run(lore), "warnings must not block: " + string.Join(" // ", _errors));
        Assert.IsTrue(_warnings.Exists(w => w.Contains(reason)), $"no warning with '{reason}' in: {string.Join(" // ", _warnings)}");
    }

    private static ItemLore Valid() => ItemDescriberTests.MakeLore();

    private static Facet First(ItemLore lore) => lore.facets[0];

    [Test]
    public void ValidObjectPassesWithNoErrorsAndNoWarnings()
    {
        Assert.IsTrue(Run(Valid()), string.Join(" // ", _errors));
        Assert.IsEmpty(_errors);
        Assert.IsEmpty(_warnings);
    }

    [Test]
    public void ObjectWithoutImpressionsPasses()
    {
        var lore = Valid();
        lore.impressions = null;
        ExpectClean(lore);
        lore.impressions = Array.Empty<Impression>();
        ExpectClean(lore);
    }

    [Test]
    public void MissingItemIdFails()
    {
        var lore = Valid();
        lore.itemId = "";
        ExpectError(lore, "missing itemId");
    }

    [Test]
    public void ItemIdThatIsNotAPlainIdFails()
    {
        var lore = Valid();
        lore.itemId = "../gear";
        ExpectError(lore, "not a plain id");
    }

    [Test]
    public void BadNumberFails()
    {
        var lore = Valid();
        lore.names.number = "plural";
        ExpectError(lore, "number must be sg, pl or mass");
    }

    [Test]
    public void MissingNameFails()
    {
        var lore = Valid();
        lore.names.name = " ";
        ExpectError(lore, "missing name");
    }

    [Test]
    public void BadKindFails()
    {
        var lore = Valid();
        First(lore).kind = "smell";
        ExpectError(lore, "kind must be");
    }

    [Test]
    public void SalienceOutsideOneToFiveFails()
    {
        var lore = Valid();
        First(lore).salience = 0;
        ExpectError(lore, "salience must be 1 to 5");
        First(lore).salience = 6;
        ExpectError(lore, "salience must be 1 to 5");
    }

    [Test]
    public void DuplicateFacetIdFails()
    {
        var lore = Valid();
        lore.facets[1].id = lore.facets[0].id;
        ExpectError(lore, "duplicate facet id");
    }

    [Test]
    public void SharedKindIsAllowed()
    {
        var lore = Valid();
        lore.facets[1].kind = lore.facets[0].kind;
        ExpectClean(lore);
    }

    [Test]
    public void NoFacetsFails()
    {
        var lore = Valid();
        lore.facets = Array.Empty<Facet>();
        ExpectError(lore, "no facets");
    }

    [Test]
    public void PhraseLongerThanNinetyFails()
    {
        var lore = Valid();
        First(lore).known[0] = new string('a', 91);
        ExpectError(lore, "longer than 90");

        First(lore).known[0] = new string('a', 90);
        ExpectClean(lore);
    }

    [Test]
    public void ForbiddenCharactersFail()
    {
        foreach (char c in "<>{}[]")
        {
            var lore = Valid();
            First(lore).partial[0] = "cut a" + c + "b";
            ExpectError(lore, "forbidden character");
        }
    }

    [Test]
    public void DigitFails()
    {
        var lore = Valid();
        First(lore).rumor[0] = "cut by hand seven" + "7";
        ExpectError(lore, "contains a digit");
    }

    [Test]
    public void QuotationMarkFails()
    {
        var lore = Valid();
        First(lore).wrong[0].text = "called \"old\" by the nest";
        ExpectError(lore, "quotation mark");
    }

    [Test]
    public void ApostropheIsAllowed()
    {
        var lore = Valid();
        First(lore).known[0] = "slipped under a sleeper's head";
        ExpectClean(lore);
    }

    [Test]
    public void LineBreakFails()
    {
        var lore = Valid();
        First(lore).known[0] = "cut by hand\nand kept";
        ExpectError(lore, "line break");
    }

    [Test]
    public void KnownMustHaveThreeOrNone()
    {
        var lore = Valid();
        First(lore).known = new[] { "cut a", "dragged b" };
        ExpectError(lore, "needs exactly 3");

        First(lore).known = Array.Empty<string>();
        ExpectClean(lore);
    }

    [Test]
    public void PartialAndRumorNeedFourToSixOrNone()
    {
        var lore = Valid();
        First(lore).partial = new[] { "cut a", "dragged b", "pulled c" };
        ExpectError(lore, "needs 4 to 6");

        lore = Valid();
        First(lore).rumor = new[] { "cut a", "dragged b", "pulled c", "carried d", "worn e", "kept f", "held g" };
        ExpectError(lore, "needs 4 to 6");

        lore = Valid();
        First(lore).partial = Array.Empty<string>();
        First(lore).rumor = Array.Empty<string>();
        ExpectClean(lore);
    }

    [Test]
    public void WrongAndWonderNeedFourToSixAndNeverEmpty()
    {
        var lore = Valid();
        First(lore).wrong = new[] { new WrongBelief { text = "cut a", confusedWith = "" } };
        ExpectError(lore, "needs 4 to 6");

        lore = Valid();
        First(lore).wonder = new[] { "Why?", "How?", "Who?" };
        ExpectError(lore, "needs 4 to 6");

        lore = Valid();
        First(lore).wrong = Array.Empty<WrongBelief>();
        ExpectError(lore, "must not be empty");

        lore = Valid();
        First(lore).wonder = Array.Empty<string>();
        ExpectError(lore, "must not be empty");
    }

    [Test]
    public void ImpressionsNeedExactlyFive()
    {
        var lore = Valid();
        lore.impressions = new[] { lore.impressions[0], lore.impressions[1], lore.impressions[2], lore.impressions[3] };
        ExpectError(lore, "exactly 5");
    }

    [Test]
    public void ImpressionLensMustBeKnownAndUnique()
    {
        var lore = Valid();
        lore.impressions[4].lens = "hungry";
        ExpectError(lore, "lens repeated");

        lore = Valid();
        lore.impressions[4].lens = "sleepy";
        ExpectError(lore, "unknown lens");
    }

    [Test]
    public void ImpressionsFollowTheFragmentRules()
    {
        var lore = Valid();
        lore.impressions[0].text = "It smells of marrow";
        ExpectError(lore, "starts with a capital letter");
        Assert.IsTrue(_errors.Exists(e => e.StartsWith("impressions | impressions |")));

        lore = Valid();
        lore.impressions[1].text = "a row of teeth.";
        ExpectError(lore, "terminal punctuation");
    }

    [Test]
    public void WonderNeedsCapitalAndQuestionMark()
    {
        var lore = Valid();
        First(lore).wonder[0] = "why is this thing so pale?";
        ExpectError(lore, "wonder must start with a capital letter");

        lore = Valid();
        First(lore).wonder[0] = "Why is this thing so pale.";
        ExpectError(lore, "wonder must end with ?");
    }

    [Test]
    public void FragmentCannotStartWithCapitalOrEndWithPunctuation()
    {
        var lore = Valid();
        First(lore).known[0] = "Cut by hand";
        ExpectError(lore, "starts with a capital letter");

        foreach (string end in new[] { ".", "!", "?" })
        {
            lore = Valid();
            First(lore).partial[0] = "cut by hand" + end;
            ExpectError(lore, "terminal punctuation");
        }
    }

    [Test]
    public void ItAndTheyFailEverywhereIncludingWonder()
    {
        var lore = Valid();
        First(lore).known[0] = "cut so it fits";
        ExpectError(lore, "the word it");

        lore = Valid();
        First(lore).wonder[0] = "Why is it so pale?";
        ExpectError(lore, "the word it");

        lore = Valid();
        First(lore).rumor[0] = "kept where they sleep";
        ExpectError(lore, "the word they");

        lore = Valid();
        First(lore).wonder[0] = "Do they know this thing?";
        ExpectError(lore, "the word they");
    }

    [Test]
    public void ItsFailsInWonderButIsAllowedInFragments()
    {
        var lore = Valid();
        First(lore).wonder[0] = "Why is its edge so pale?";
        ExpectError(lore, "wonder contains the word its");

        lore = Valid();
        First(lore).known[0] = "braided with its own roots";
        ExpectClean(lore);
    }

    [Test]
    public void TheirAndThemAreAllowedInFragments()
    {
        var lore = Valid();
        First(lore).known[0] = "set beside them";
        First(lore).partial[0] = "kept in their den";
        ExpectClean(lore);
    }

    [Test]
    public void ThisTheseThoseFailInFragmentsButThisIsAllowedInWonder()
    {
        foreach (string word in new[] { "this", "these", "those" })
        {
            var lore = Valid();
            First(lore).partial[0] = "kept near " + word + " roots";
            ExpectError(lore, "fragment contains the word " + word);
        }
        ExpectClean(Valid());
    }

    [Test]
    public void FragmentCannotStartWithAnAuxiliary()
    {
        foreach (string word in new[] { "is", "are", "was", "were", "has", "have", "had" })
        {
            var lore = Valid();
            First(lore).rumor[0] = word + " kept near roots";
            ExpectError(lore, "fragment starts with " + word);
        }
    }

    [Test]
    public void LowercaseHeadNounFails()
    {
        var lore = Valid();
        First(lore).known[0] = "a worn gear of old machines";
        ExpectError(lore, "head noun");

        lore = Valid();
        First(lore).wrong[0].text = "a gear-toothed charm";
        ExpectError(lore, "head noun");
    }

    [Test]
    public void FullNameFailsEvenCapitalised()
    {
        var lore = Valid();
        First(lore).partial[0] = "older than any Rusted Gear";
        ExpectError(lore, "name of the item");

        lore = Valid();
        First(lore).partial[0] = "older than any rusted gear";
        ExpectError(lore, "name of the item");
    }

    [Test]
    public void CapitalisedWorldTermWithTheHeadNounPasses()
    {
        var lore = Valid();
        First(lore).known[0] = "turned again through the Gear Tongue";
        ExpectClean(lore);
    }

    [Test]
    public void HeadNounInWonderIsNotChecked()
    {
        var lore = Valid();
        First(lore).wonder[0] = "Why does this thing have teeth like a gear?";
        ExpectClean(lore);
    }

    [Test]
    public void QuantityWordsFail()
    {
        foreach (string word in new[] { "twice", "double", "half", "triple", "thrice", "times" })
        {
            var lore = Valid();
            First(lore).known[0] = "cut " + word + " by hand";
            ExpectError(lore, "quantity word " + word);
        }
    }

    [Test]
    public void WrongEqualToKnownFails()
    {
        var lore = Valid();
        First(lore).wrong[0].text = First(lore).known[0];
        ExpectError(lore, "wrong text equals a known text");
    }

    [Test]
    public void OnlyOneNonEmptyConfusedWithIsAllowed()
    {
        var lore = Valid();
        First(lore).wrong[0].confusedWith = "bone_comb";
        ExpectClean(lore);

        lore.facets[1].wrong[0].confusedWith = "ash_pouch";
        ExpectError(lore, "more than one non-empty confusedWith");
    }

    [Test]
    public void ConfusedWithMustBeAPlainId()
    {
        var lore = Valid();
        First(lore).wrong[0].confusedWith = "bone comb!";
        ExpectError(lore, "confusedWith is not a plain id");
    }

    [Test]
    public void ErrorNamesTheFacetTheLevelAndThePhrase()
    {
        var lore = Valid();
        lore.facets[1].rumor[2] = "kept where they sleep";
        Assert.IsFalse(Run(lore));
        Assert.IsTrue(_errors.Exists(e => e.StartsWith("origin | rumor | kept where they sleep | ")), string.Join(" // ", _errors));
    }

    [Test]
    public void RumorOpenerWarns()
    {
        string[] openers =
        {
            "in nest-memory, older than roots",
            "by nest-memory, older than roots",
            "to believers, older than roots",
            "to doubters, older than roots",
            "among townsfolk, older than roots",
            "supposedly older than roots",
            "rumored older than roots",
            "they say older than roots"
        };
        foreach (string opener in openers)
        {
            var lore = Valid();
            First(lore).rumor[0] = opener;
            Run(lore);
            Assert.IsTrue(_warnings.Exists(w => w.Contains("source or hedge opener")), opener);
        }
    }

    [Test]
    public void RumorOpenerDoesNotBlockImportOfAnotherwiseValidLore()
    {
        var lore = Valid();
        First(lore).rumor[0] = "supposedly older than roots";
        ExpectWarning(lore, "source or hedge opener");
    }

    [Test]
    public void MoreThanOneSaidToWarns()
    {
        var lore = Valid();
        First(lore).rumor[0] = "said to outlast roots";
        First(lore).rumor[1] = "said to hum at night";
        ExpectWarning(lore, "more than one variant begins with said to");

        lore = Valid();
        First(lore).rumor[0] = "said to outlast roots";
        Run(lore);
        Assert.IsFalse(_warnings.Exists(w => w.Contains("said to")));
    }

    [Test]
    public void SameFirstWordWarns()
    {
        var lore = Valid();
        First(lore).partial[1] = First(lore).partial[0];
        ExpectWarning(lore, "start with the same word");
    }

    [Test]
    public void NumberWordWarns()
    {
        var lore = Valid();
        First(lore).known[0] = "cut from one piece of bone";
        ExpectWarning(lore, "number word one");

        lore = Valid();
        First(lore).known[0] = "carved before the First Erasure";
        Run(lore);
        Assert.IsFalse(_warnings.Exists(w => w.Contains("number word")), string.Join(" // ", _warnings));
    }

    [Test]
    public void WorldForbiddenWordWarnsInAnyCase()
    {
        var lore = Valid();
        First(lore).wrong[0].text = "dragged out of the swamp";
        ExpectWarning(lore, "swamp");

        lore = Valid();
        First(lore).partial[0] = "washed down a River bed";
        ExpectWarning(lore, "river");
    }

    [Test]
    public void ForbiddenWordListMirrorsThePrompt()
    {
        CollectionAssert.AreEquivalent(
            new[] { "river", "swamp", "autumn", "willow", "briar", "snake", "leather", "blade", "snare", "scout", "insect", "sap" },
            ItemLoreValidator.ForbiddenWorldWords);
    }

    [Test]
    public void NullLoreFailsWithoutThrowing()
    {
        Assert.DoesNotThrow(() => Run(null));
        Assert.IsNotEmpty(_errors);
    }

    [Test]
    public void VocabularyChecksKindsAndLenses()
    {
        foreach (string kind in new[] { "material", "use", "danger", "origin", "look" }) Assert.IsTrue(LoreVocabulary.IsKind(kind));
        foreach (string lens in new[] { "hungry", "wary", "curious", "handy", "elder" }) Assert.IsTrue(LoreVocabulary.IsLens(lens));
        Assert.IsFalse(LoreVocabulary.IsKind("Use"));
        Assert.IsFalse(LoreVocabulary.IsLens(null));
    }
}

[Category("Core")]
public class ItemDescriptionRegistryTests
{
    private sealed class StubInfo : IInventoryItemInfo
    {
        public bool isPlaceable => false;
        public string id { get; set; }
        public string title => id;
        public string description { get; set; }
        public int maxItemsInInventorySlot => 1;
        public Sprite spriteIcon => null;
        public Sprite infoSprite => null;
        public GameObject prefab => null;
    }

    private sealed class StubState : IInventoryItemState
    {
        public int amount { get; set; }
        public bool isEquipped { get; set; }
        public ItemQuality quality { get; set; }
    }

    private sealed class StubItem : IInventoryItem
    {
        public IInventoryItemInfo info { get; set; }
        public IInventoryItemState state { get; } = new StubState();
        public Type type => typeof(StubItem);
        public IInventoryItem Clone() => this;
    }

    private sealed class MemorySource : IItemLoreSource
    {
        public readonly Dictionary<string, string> Files = new();
        public int Loads;

        public bool TryLoad(string itemId, out string json)
        {
            Loads++;
            return Files.TryGetValue(itemId, out json);
        }

        public bool TryLoadGroup(string groupId, out string json)
        {
            json = null;
            return false;
        }

        public bool TryLoadIndex(out string json)
        {
            json = null;
            return false;
        }
    }

    private static StubItem Item(string id) => new StubItem { info = new StubInfo { id = id, description = "plain " + id } };

    private static PlayerContext Observer(float expertise, float doubt, string lens)
    {
        return new PlayerContext { Name = "t", ProfessionId = "p", Expertise = expertise, Doubt = doubt, KnownFacts = Array.Empty<string>(), Lens = lens };
    }

    private static ItemDescriptionRegistry Build(MemorySource source)
    {
        var rules = new ItemDescriptionRules();
        var describer = new ItemDescriber(new ExpertiseKnowledgeSource(rules), rules, new FolkloreMemory(), n => 0);
        return new ItemDescriptionRegistry().WithDescriber(describer, new ItemLoreRepository(source, 8));
    }

    private static MemorySource SourceWithGear()
    {
        var source = new MemorySource();
        var lore = ItemDescriberTests.MakeLore();
        source.Files["rusted_gear"] = JsonUtility.ToJson(lore);
        return source;
    }

    [Test]
    public void ItemWithLoreGetsTheProceduralText()
    {
        var registry = Build(SourceWithGear());
        string text = registry.Get(Item("rusted_gear"), 1, Observer(0.9f, 0.9f, "curious"));
        Assert.AreEqual("A rusted gear — cut alfa known. Also: cut bravo known. To a curious paw — strangely warm under a paw.", text);
    }

    [Test]
    public void ItemWithoutLoreGetsThePlainDescription()
    {
        var registry = Build(SourceWithGear());
        Assert.AreEqual("plain bone_comb", registry.Get(Item("bone_comb"), 1, Observer(0.9f, 0.9f, "curious")));
    }

    [Test]
    public void WithoutADescriberTheOldPathIsUsed()
    {
        var registry = new ItemDescriptionRegistry();
        Assert.AreEqual("plain rusted_gear", registry.Get(Item("rusted_gear"), 1, Observer(0.9f, 0.9f, "curious")));
        Assert.AreEqual("plain rusted_gear", registry.Get(Item("rusted_gear")));
        Assert.AreEqual(string.Empty, registry.Get(null, 1, Observer(0.9f, 0.9f, "curious")));
    }

    [Test]
    public void ObserversWithDifferentExpertiseOrLensGetSeparateEntries()
    {
        var registry = Build(SourceWithGear());
        var item = Item("rusted_gear");

        string expert = registry.Get(item, 1, Observer(0.9f, 0.9f, "curious"));
        string layman = registry.Get(item, 1, Observer(0.0f, 0.9f, "curious"));
        string elder = registry.Get(item, 1, Observer(0.9f, 0.9f, "elder"));

        Assert.AreNotEqual(expert, layman);
        Assert.AreNotEqual(expert, elder);
        Assert.AreEqual(expert, registry.Get(item, 1, Observer(0.95f, 0.85f, "curious")));
    }

    [Test]
    public void AFlawedUnitAddsItsLineAndASoundOneDoesNot()
    {
        var registry = Build(SourceWithGear()).WithQuality(quality => $"flaw {quality.Flaw}");
        var item = Item("bone_comb");
        Assert.AreEqual("plain bone_comb", registry.Get(item, 1, Observer(0.9f, 0.9f, "curious")));

        item.state.quality = new ItemQuality(30, 3);
        Assert.AreEqual("plain bone_comb\nflaw 30", registry.Get(item, 1, Observer(0.9f, 0.9f, "curious")));

        StubItem flawed = Item("rusted_gear"), sound = Item("rusted_gear");
        flawed.state.quality = new ItemQuality(30, 3);
        StringAssert.EndsWith("\nflaw 30", registry.Get(flawed, 1, Observer(0.9f, 0.9f, "curious")));
        StringAssert.DoesNotContain("flaw", registry.Get(sound, 1, Observer(0.9f, 0.9f, "curious")));
    }

    [Test]
    public void CachedTextDoesNotReloadTheLoreFile()
    {
        var source = SourceWithGear();
        var registry = Build(source);
        var item = Item("rusted_gear");

        registry.Get(item, 1, Observer(0.9f, 0.9f, "curious"));
        registry.Get(item, 1, Observer(0.9f, 0.9f, "curious"));
        registry.Get(item, 2, Observer(0.4f, 0.1f, "wary"));

        Assert.AreEqual(1, source.Loads);
    }
}

[Category("Regression")]
public class ItemLoreGroupTests
{
    private sealed class Source : IItemLoreSource
    {
        public readonly Dictionary<string, string> Files = new();
        public readonly Dictionary<string, string> Groups = new();
        public readonly Dictionary<string, int> GroupLoads = new();
        public string IndexJson;

        public bool TryLoad(string itemId, out string json) => Files.TryGetValue(itemId, out json);

        public bool TryLoadGroup(string groupId, out string json)
        {
            GroupLoads[groupId] = GroupLoads.TryGetValue(groupId, out int count) ? count + 1 : 1;
            return Groups.TryGetValue(groupId, out json);
        }

        public bool TryLoadIndex(out string json)
        {
            json = IndexJson;
            return json != null;
        }
    }

    private static LoreIndexEntry Entry(string id, string name, string species, string genus, string number = "sg")
    {
        return new LoreIndexEntry { itemId = id, name = name, number = number, species = species, genus = genus };
    }

    private static string IndexOf(params LoreIndexEntry[] entries) => JsonUtility.ToJson(new LoreIndex { items = entries });

    private static ItemLore GroupLore(string id, string name, Impression[] impressions, params Facet[] facets)
    {
        return new ItemLore { itemId = id, names = new ItemNames { name = name, number = "sg" }, facets = facets, impressions = impressions };
    }

    private static string Json(ItemLore lore) => JsonUtility.ToJson(lore);

    private static Impression[] Impressions(string tag)
    {
        return new[]
        {
            new Impression { lens = "hungry", text = tag + " hungry" },
            new Impression { lens = "wary", text = tag + " wary" },
            new Impression { lens = "curious", text = tag + " curious" },
            new Impression { lens = "handy", text = tag + " handy" },
            new Impression { lens = "elder", text = tag + " elder" }
        };
    }

    private static ItemLoreRepository Repository(Source source, int size = 16) => new ItemLoreRepository(source, size);

    [Test]
    public void ItemWithoutAFileGetsItsNameAndFactsFromTheGenus()
    {
        var source = new Source { IndexJson = IndexOf(Entry("wild_cap", "wild cap", "", "mushroom")) };
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", null, ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));

        Assert.IsTrue(Repository(source).TryGet("wild_cap", out var lore));
        Assert.AreEqual("wild_cap", lore.itemId);
        Assert.AreEqual("wild cap", lore.names.name);
        Assert.AreEqual(1, lore.facets.Length);
        Assert.AreEqual("mycelium", lore.facets[0].id);

        var rules = new ItemDescriptionRules();
        var describer = new ItemDescriber(new ExpertiseKnowledgeSource(rules), rules, new FolkloreMemory(), n => 0);
        var observer = new PlayerContext { Expertise = 0.9f, Doubt = 0.9f, Lens = "curious", KnownFacts = Array.Empty<string>() };
        Assert.AreEqual("A wild cap — cut delta known.", describer.Describe(lore, 1, observer));
    }

    [Test]
    public void OwnFacetHidesTheGroupFacetWithTheSameId()
    {
        var source = new Source { IndexJson = IndexOf(Entry("rusted_gear", "rusted gear", "", "thing")) };
        source.Files["rusted_gear"] = Json(ItemDescriberTests.MakeLore());
        source.Groups["thing"] = Json(GroupLore("thing", "thing", null,
            ItemDescriberTests.MakeFacet("look", "look", 5, "echo"),
            ItemDescriberTests.MakeFacet("extra", "origin", 1, "foxtrot")));

        Assert.IsTrue(Repository(source).TryGet("rusted_gear", out var lore));
        Assert.AreEqual(4, lore.facets.Length);
        var look = Array.Find(lore.facets, f => f.id == "look");
        Assert.AreEqual("cut charlie known", look.known[0]);
        Assert.IsNotNull(Array.Find(lore.facets, f => f.id == "extra"));
    }

    [Test]
    public void SpeciesBeatsGenusForTheSameFacetId()
    {
        var source = new Source { IndexJson = IndexOf(Entry("wild_cap", "wild cap", "bolete", "mushroom")) };
        source.Groups["bolete"] = Json(GroupLore("bolete", "bolete", null, ItemDescriberTests.MakeFacet("look", "look", 3, "golf")));
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", null,
            ItemDescriberTests.MakeFacet("look", "look", 3, "hotel"),
            ItemDescriberTests.MakeFacet("mycelium", "material", 2, "india")));

        Assert.IsTrue(Repository(source).TryGet("wild_cap", out var lore));
        Assert.AreEqual(2, lore.facets.Length);
        Assert.AreEqual("cut golf known", Array.Find(lore.facets, f => f.id == "look").known[0]);
        Assert.AreEqual("cut india known", Array.Find(lore.facets, f => f.id == "mycelium").known[0]);
    }

    [Test]
    public void ImpressionsComeFromTheNearestLayerForEachLens()
    {
        var own = ItemDescriberTests.MakeLore();
        own.impressions = null;
        var source = new Source { IndexJson = IndexOf(Entry("rusted_gear", "rusted gear", "bolete", "mushroom")) };
        source.Files["rusted_gear"] = Json(own);
        source.Groups["bolete"] = Json(GroupLore("bolete", "bolete", null, ItemDescriberTests.MakeFacet("extra", "origin", 1, "juliet")));
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", Impressions("genus"), ItemDescriberTests.MakeFacet("more", "origin", 1, "kilo")));

        Assert.IsTrue(Repository(source).TryGet("rusted_gear", out var lore));
        Assert.AreEqual(5, lore.impressions.Length);
        Assert.AreEqual("genus curious", Array.Find(lore.impressions, i => i.lens == "curious").text);
    }

    [Test]
    public void OwnImpressionsWinOverTheGroupOnes()
    {
        var source = new Source { IndexJson = IndexOf(Entry("rusted_gear", "rusted gear", "", "mushroom")) };
        source.Files["rusted_gear"] = Json(ItemDescriberTests.MakeLore());
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", Impressions("genus"), ItemDescriberTests.MakeFacet("more", "origin", 1, "kilo")));

        Assert.IsTrue(Repository(source).TryGet("rusted_gear", out var lore));
        Assert.AreEqual("strangely warm under a paw", Array.Find(lore.impressions, i => i.lens == "curious").text);
    }

    [Test]
    public void ItemWithNeitherFileNorIndexEntryIsMissing()
    {
        var source = new Source { IndexJson = IndexOf(Entry("other", "other", "", "mushroom")) };
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", null, ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));
        Assert.IsFalse(Repository(source).TryGet("wild_cap", out _));
    }

    [Test]
    public void ItemWhoseGroupsAreMissingAndHasNoFileIsMissing()
    {
        var source = new Source { IndexJson = IndexOf(Entry("wild_cap", "wild cap", "ghost", "phantom")) };
        Assert.IsFalse(Repository(source).TryGet("wild_cap", out _));
    }

    [Test]
    public void MissingGroupDoesNotHurtAnItemWithItsOwnFile()
    {
        var source = new Source { IndexJson = IndexOf(Entry("rusted_gear", "rusted gear", "ghost", "phantom")) };
        source.Files["rusted_gear"] = Json(ItemDescriberTests.MakeLore());

        Assert.IsTrue(Repository(source).TryGet("rusted_gear", out var lore));
        Assert.AreEqual(3, lore.facets.Length);
    }

    [Test]
    public void InvalidGroupIsIgnoredWithOneWarning()
    {
        var source = new Source { IndexJson = IndexOf(Entry("rusted_gear", "rusted gear", "", "bad")) };
        source.Files["rusted_gear"] = Json(ItemDescriberTests.MakeLore());
        source.Groups["bad"] = "{ nope";

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] group bad rejected"));
        Assert.IsTrue(Repository(source).TryGet("rusted_gear", out var lore));
        Assert.AreEqual(3, lore.facets.Length);
    }

    [Test]
    public void GroupWhoseIdDiffersFromItsFileNameIsIgnored()
    {
        var source = new Source { IndexJson = IndexOf(Entry("wild_cap", "wild cap", "", "mushroom")) };
        source.Groups["mushroom"] = Json(GroupLore("toadstools", "toadstool", null, ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] group mushroom rejected"));
        Assert.IsFalse(Repository(source).TryGet("wild_cap", out _));
    }

    [Test]
    public void IndexEntriesThatFailValidationAreSkippedWithOneWarning()
    {
        var source = new Source
        {
            IndexJson = IndexOf(
                Entry("broken_one", "broken one", "", "mushroom", "plural"),
                Entry("../escape", "escape", "", "mushroom"),
                Entry("wild_cap", "wild cap", "../up", "mushroom"),
                Entry("good_cap", "good cap", "", "mushroom"))
        };
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", null, ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));
        var repository = Repository(source);

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] index rejected"));
        Assert.IsFalse(repository.TryGet("broken_one", out _));
        Assert.IsFalse(repository.TryGet("wild_cap", out _));
        Assert.IsTrue(repository.TryGet("good_cap", out _));
    }

    [Test]
    public void BrokenIndexJsonLeavesOwnFilesWorking()
    {
        var source = new Source { IndexJson = "{ not json" };
        source.Files["rusted_gear"] = Json(ItemDescriberTests.MakeLore());

        LogAssert.Expect(LogType.Warning, new Regex(@"\[ItemLore\] index rejected"));
        Assert.IsTrue(Repository(source).TryGet("rusted_gear", out _));
    }

    [Test]
    public void SharedGroupIsLoadedOnce()
    {
        var source = new Source { IndexJson = IndexOf(Entry("cap_a", "cap a", "", "mushroom"), Entry("cap_b", "cap b", "", "mushroom")) };
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", null, ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));
        var repository = Repository(source);

        Assert.IsTrue(repository.TryGet("cap_a", out var a));
        Assert.IsTrue(repository.TryGet("cap_b", out var b));
        Assert.AreEqual(1, source.GroupLoads["mushroom"]);
        Assert.AreNotEqual(a.names.name, b.names.name);
        Assert.AreSame(a.facets[0], b.facets[0]);
    }

    [Test]
    public void RepositoryExposesEntriesAndGroups()
    {
        var source = new Source { IndexJson = IndexOf(Entry("wild_cap", "wild cap", "", "mushroom")) };
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", null, ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));
        var repository = Repository(source);

        Assert.IsTrue(repository.TryGetEntry("wild_cap", out var entry));
        Assert.AreEqual("mushroom", entry.genus);
        Assert.IsFalse(repository.TryGetEntry("nothing", out _));
        Assert.IsTrue(repository.TryGetGroup("mushroom", out _));
        Assert.IsFalse(repository.TryGetGroup("ghost", out _));
        Assert.IsFalse(repository.TryGetGroup("../x", out _));
    }

    [Test]
    public void IndexValidationNamesTheBadEntries()
    {
        var errors = new List<string>();
        var index = new LoreIndex
        {
            items = new[]
            {
                Entry("ok_item", "ok item", "bolete", "mushroom"),
                Entry("ok_item", "again", "", ""),
                Entry("bad id", "bad id", "", ""),
                Entry("odd_number", "odd number", "", "", "plural"),
                Entry("no_name", " ", "", ""),
                Entry("bad_species", "bad species", "a/b", ""),
                Entry("bad_genus", "bad genus", "", "x y"),
                Entry("digit_name", "name 7", "", "")
            }
        };

        Assert.IsFalse(ItemLoreValidator.ValidateIndex(index, errors));
        string all = string.Join(" // ", errors);
        StringAssert.Contains("ok_item | index | - | duplicate itemId", all);
        StringAssert.Contains("itemId is not a plain id", all);
        StringAssert.Contains("number must be sg, pl or mass", all);
        StringAssert.Contains("missing name", all);
        StringAssert.Contains("species is not a plain id", all);
        StringAssert.Contains("genus is not a plain id", all);
        StringAssert.Contains("forbidden character", all);
    }

    [Test]
    public void ValidIndexAndEmptyIndexAreJudgedCorrectly()
    {
        var errors = new List<string>();
        Assert.IsTrue(ItemLoreValidator.ValidateIndex(new LoreIndex { items = new[] { Entry("a", "a thing", "", "mushroom") } }, errors));
        Assert.IsFalse(ItemLoreValidator.ValidateIndex(new LoreIndex { items = Array.Empty<LoreIndexEntry>() }, errors));
        Assert.IsFalse(ItemLoreValidator.ValidateIndex(null, errors));
    }

    [Test]
    public void NameLeakCheckFindsAGroupPhraseWithTheMembersName()
    {
        var group = GroupLore("bolete", "bolete", null, ItemDescriberTests.MakeFacet("underside", "look", 3, "lima"));
        group.facets[0].known[0] = "pores under the cap of a birch bolete";
        group.facets[0].partial[0] = "a bolete of the dim woods";
        var merged = new ItemLore { itemId = "BirchBolete", names = new ItemNames { name = "birch bolete", number = "sg" }, facets = group.facets, impressions = null };

        var errors = new List<string>();
        ItemLoreValidator.CheckNameLeaks(merged, errors);
        Assert.AreEqual(3, errors.Count, string.Join(" // ", errors));
        StringAssert.Contains("underside | known |", errors[0]);
    }

    [Test]
    public void NameLeakCheckPassesACleanMerge()
    {
        var source = new Source { IndexJson = IndexOf(Entry("wild_cap", "wild cap", "", "mushroom")) };
        source.Groups["mushroom"] = Json(GroupLore("mushroom", "mushroom", Impressions("genus"), ItemDescriberTests.MakeFacet("mycelium", "material", 3, "delta")));
        Assert.IsTrue(Repository(source).TryGet("wild_cap", out var lore));

        var errors = new List<string>();
        ItemLoreValidator.CheckNameLeaks(lore, errors);
        Assert.IsEmpty(errors);
    }
}
