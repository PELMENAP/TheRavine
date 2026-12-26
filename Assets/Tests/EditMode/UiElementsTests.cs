using System.Collections.Generic;
using NUnit.Framework;

using TheRavine.Base;
using TheRavine.EntityControl;

public class UiElementsTests
{
    private sealed class FakeStore : IIntStore
    {
        public readonly Dictionary<string, int> Values = new();

        public int Load(string key, int fallback) => Values.TryGetValue(key, out int packed) ? packed : fallback;

        public void Save(string key, int packed) => Values[key] = packed;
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
}
