using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;

using TheRavine.Base;

[Category("Core")]
public class UiElementsTests : RussianUiTests
{
    private sealed class FakeStore : IIntStore
    {
        public readonly Dictionary<string, int> Values = new();

        public int Load(string key, int fallback) => Values.TryGetValue(key, out int packed) ? packed : fallback;

        public void Save(string key, int packed) => Values[key] = packed;
    }

    [Test]
    public void AutosaveListReflectsTheSavedChoiceWithoutWritingOnRefresh()
    {
        var root = new VisualElement();
        int writes = 0;
        var labels = new[] { "worlds.disabled", "worlds.s_2", "worlds.s", "worlds.min_3", "worlds.min_2", "worlds.min" };
        var show = SettingsCarousel.Choice(root, "worlds.autosave", labels.Length,
            i => Loc.Get(labels[i]), _ => writes++);
        var options = root.Q<VisualElement>(className: "menu-options");
        var field = root.Q<Button>(className: "menu-setting");
        Assert.AreEqual(DisplayStyle.None, options.style.display.value);
        Assert.AreEqual(labels.Length, options.childCount);
        for (int i = 0; i < labels.Length; i++)
        {
            show(i);
            StringAssert.StartsWith(Loc.Get(labels[i]), field.text);
            for (int j = 0; j < labels.Length; j++)
                Assert.AreEqual(i == j, options[j].ClassListContains("button--selected"));
        }
        Assert.AreEqual(0, writes);
    }

    [Test]
    public void TabNamesMatchTheViewSettings()
    {
        foreach (var tab in WindowTab.All)
        {
            Assert.AreEqual(tab.Element == UiElement.Count ? "Вид" : ViewText.Name(tab.Element), tab.Name);
            Assert.IsFalse(tab.Name.EndsWith("."));
            StringAssert.DoesNotContain("!", tab.Name);
        }
    }

    [Test]
    public void ResumeUsesTheLastIdentityAndOnlyFallsBackForOlderInstalls()
    {
        const string last = "1234567890abcdef1234567890abcdef";
        var state = new WorldState { worldIdentity = last, lastSaveTime = 10 };
        Assert.IsFalse(WorldManagerUI.IsResumeCandidate(null, last, 0));
        Assert.IsTrue(WorldManagerUI.IsResumeCandidate(state, last, 20));
        Assert.IsFalse(WorldManagerUI.IsResumeCandidate(state, "", 0));
        state.lineGeneration = 1;
        Assert.IsTrue(WorldManagerUI.IsResumeCandidate(state, "", 9));
        Assert.IsFalse(WorldManagerUI.IsResumeCandidate(state, "", 11));
        state.worldIdentity = null;
        Assert.IsFalse(WorldManagerUI.IsResumeCandidate(state, last, 0));
        Assert.IsTrue(WorldManagerUI.IsResumeCandidate(state, "", 0));
        state.worldIdentity = "invalid";
        Assert.IsFalse(WorldManagerUI.IsResumeCandidate(state, "", 0));
    }

    [Test]
    public void StitchCycleRespectsWorldWinterAndThaw()
    {
        Assert.AreEqual(0, SlavicMotifs.SeasonIndex(0f, false));
        Assert.AreEqual(1, SlavicMotifs.SeasonIndex(0.25f, false));
        Assert.AreEqual(2, SlavicMotifs.SeasonIndex(0.5f, false));
        Assert.AreEqual(3, SlavicMotifs.SeasonIndex(0.75f, true));
        Assert.AreEqual(3, SlavicMotifs.SeasonIndex(0.6f, true));
        Assert.AreEqual(2, SlavicMotifs.SeasonIndex(0.6f, false));
        Assert.AreEqual(3, SlavicMotifs.SeasonIndex(0.8f, true));
        Assert.AreEqual(0, SlavicMotifs.SeasonIndex(0.8f, false));
    }

    [Test]
    public void SeasonTintClearsWithoutChangingEntropy()
    {
        float entropy = WorldEntropy.Current;
        try
        {
            SlavicMotifs.SetSeasonProvider(() => -1f, () => 3);
            Assert.AreEqual(3, SlavicMotifs.CurrentSeason);
            var winter = SlavicMotifs.Palette.CurrentAccent();
            SlavicMotifs.SetSeasonProvider(() => 1f);
            Assert.AreNotEqual(winter, SlavicMotifs.Palette.CurrentAccent());
        }
        finally { SlavicMotifs.SetSeasonProvider(null); }
        Assert.AreEqual(-1, SlavicMotifs.CurrentSeason);
        Assert.AreEqual(entropy, WorldEntropy.Current);
        Assert.AreEqual(SlavicMotifs.Palette.EntropyAccent(entropy), SlavicMotifs.Palette.CurrentAccent());
    }

    [Test]
    public void EverythingIsOnInAFreshInstall()
    {
        var state = new UiElementState(new FakeStore());
        for (int i = 0; i < UiElementState.Count; i++) Assert.IsTrue(state.IsOn((UiElement)i), ((UiElement)i).ToString());
    }

    [Test]
    public void OneElementIsSwitchedWithoutTheOthersAndIsRemembered()
    {
        var store = new FakeStore();
        var state = new UiElementState(store);
        state.Choose(UiElement.BlockRecovery, state.Look(UiElement.BlockRecovery).Toggled().NextSize());

        var next = new UiElementState(store);
        for (int i = 0; i < UiElementState.Count; i++) Assert.AreEqual((UiElement)i != UiElement.BlockRecovery, next.IsOn((UiElement)i));
        Assert.Greater(next.Look(UiElement.BlockRecovery).Scale, 1f);
        Assert.AreEqual(1, store.Values.Count);
    }

    [Test]
    public void AWithheldElementIsOffAndKeepsTheChoice()
    {
        var store = new FakeStore();
        var state = new UiElementState(store);
        int revision = state.Revision;

        state.SetAvailable(UiElement.ExchangeWindow, false);
        Assert.IsFalse(state.IsOn(UiElement.ExchangeWindow));
        Assert.IsTrue(state.IsOn(UiElement.EventsWindow));
        Assert.Greater(state.Revision, revision);
        Assert.IsEmpty(store.Values);

        state.SetAvailable(UiElement.ExchangeWindow, true);
        Assert.IsTrue(state.IsOn(UiElement.ExchangeWindow));
    }

    [Test]
    public void EveryLookSurvivesTheStore()
    {
        for (int size = 0; size < 3; size++)
            for (int fade = 0; fade < 3; fade++)
                for (var place = UiPlace.Screen; place <= UiPlace.Both; place++)
                {
                    var look = new UiLook(size != 1, size, fade, place);
                    Assert.IsTrue(look.Equals(UiLook.Unpack(look.Pack())));
                }
        Assert.DoesNotThrow(() => _ = UiLook.Unpack(int.MaxValue).Scale);
    }

    [Test]
    public void ThePlaceGoesRoundAndDecidesWhereARecoveryShows()
    {
        var state = new UiElementState(null);
        Assert.IsTrue(state.IsOn(UiElement.DodgeRecovery, UiPlace.Screen));
        Assert.IsFalse(state.IsOn(UiElement.DodgeRecovery, UiPlace.Body));

        state.Choose(UiElement.DodgeRecovery, state.Look(UiElement.DodgeRecovery).NextPlace());
        Assert.IsFalse(state.IsOn(UiElement.DodgeRecovery, UiPlace.Screen));
        Assert.IsTrue(state.IsOn(UiElement.DodgeRecovery, UiPlace.Body));

        UiLook look = state.Look(UiElement.DodgeRecovery);
        Assert.IsTrue(look.Equals(look.NextPlace().NextPlace().NextPlace()));
    }

    [Test]
    public void EveryElementHasANameAndEveryWindowATab()
    {
        for (int i = 0; i < UiElementState.Count; i++)
        {
            var element = (UiElement)i;
            Assert.IsNotEmpty(ViewText.Name(element), element.ToString());
            bool window = ViewText.GroupOf(element) == ViewGroup.Windows;
            Assert.AreEqual(window, System.Array.Exists(WindowTab.All, tab => tab.Element == element), element.ToString());
        }
    }

    [Test]
    public void ARecoveryRunsDownAndARefusalKeepsItsLength()
    {
        var clock = new RecoveryClock();
        Assert.IsFalse(clock.IsRunning(0d));

        clock.Set(10d, 2f, false);
        Assert.AreEqual(0.5f, clock.Share(11d), 1e-4f);
        clock.Set(11d, 1f, true);
        Assert.AreEqual(0.5f, clock.Share(11d), 1e-4f);
        Assert.IsFalse(clock.IsRunning(12d));

        clock.Set(12d, float.NaN, false);
        clock.Set(12d, 0f, false);
        Assert.IsFalse(clock.IsRunning(12d));
    }

    [Test]
    public void AStanceTellsTheWaitUntilTheNextOne()
    {
        SimulationRules rules = TestRules.Bind();
        try
        {
            ref readonly var r = ref SimulationRules.Frame;
            var stats = new StatsComponent();
            stats.FillComponent(100f, 100f);
            stats.En = 100f;
            var stance = new CombatStance();
            Assert.AreEqual(0f, stance.WaitAt(5d));
            Assert.IsTrue(stance.TryRaise(Stance.Guard, stats, 5d, in r, out _));
            Assert.AreEqual(r.StanceCooldown, stance.WaitAt(5d), 1e-4f);
        }
        finally
        {
            TestRules.Release(rules);
        }
    }

    [Test]
    public void ATopicWhoseWindowIsOffIsNotTaught()
    {
        var facts = new GuideFacts { Body = true, HasColony = true, AtNest = true };
        var state = new GuideState(null);
        state.Learn(GuideTopic.Move);
        state.Learn(GuideTopic.PickUp);
        GuideSettings settings = GuideSettings.Default;
        Assert.AreEqual(GuideLesson.Board, state.Step(in facts, 1d, in settings));
        facts.HiddenTopics = GuideRule.Bit(GuideTopic.Board);
        Assert.AreNotEqual(GuideLesson.Board, state.Step(in facts, 2d, in settings));
    }

    [Test]
    public void WorldPreviewAndMetaUseLocalizedCyclesWithoutRawSymbol()
    {
        var empty = WorldPreviewData.From(null, null);
        Assert.IsFalse(empty.HasData);

        var state = new WorldState { seed = 42, cycleCount = 7, lineGeneration = 2, entropy = 1.5f };
        var config = new WorldConfiguration { difficulty = DifficultyLevel.Hard, timeScale = 1.5f, generateRivers = true, featureEconomy = true };
        var preview = WorldPreviewData.From(state, config);
        Assert.IsTrue(preview.HasData);
        Assert.AreEqual(42, preview.Seed);
        Assert.AreEqual(1f, preview.Entropy, 1e-6f);
        Assert.AreEqual(WorldPreviewData.SampleRidge(42, 0.35f, 0f), WorldPreviewData.SampleRidge(42, 0.35f, 0f), 1e-6f);
        Assert.GreaterOrEqual(WorldPreviewData.SampleRidge(42, 0.5f, 0f), 0f);
        Assert.LessOrEqual(WorldPreviewData.SampleRidge(42, 0.5f, 0f), 1f);

        string meta = WorldItemUI.FormatMeta(state, config);
        StringAssert.DoesNotContain("↻", meta);
        StringAssert.Contains(Loc.Format("worlds.cycles", 7), meta);
        StringAssert.Contains(Loc.Get("worlds.rivers"), WorldPreviewData.FeaturesSummary(config));
        StringAssert.Contains(Loc.Get("worlds.features_none"), WorldPreviewData.FeaturesSummary(null));
    }

    [Test]
    public void EveryUiElementMapsToAHudGlyphRole()
    {
        for (int i = 0; i < UiElementState.Count; i++)
        {
            var element = (UiElement)i;
            var glyph = HudElementGlyphs.GlyphFor(element);
            Assert.IsTrue(System.Enum.IsDefined(typeof(HudGlyph), glyph), element.ToString());
        }
        Assert.AreNotEqual(HudElementGlyphs.GlyphFor(UiElement.HealthLine), HudElementGlyphs.GlyphFor(UiElement.ColdLine));
        Assert.AreNotEqual(HudElementGlyphs.GlyphFor(UiElement.StrikeRecovery), HudElementGlyphs.GlyphFor(UiElement.BlockRecovery));
        Assert.AreNotEqual(HudElementGlyphs.GlyphFor(UiElement.MusicSound), HudElementGlyphs.GlyphFor(UiElement.BodyWindow));
    }
}
