using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
public class ControlHintsViewTests : RussianUiTests
{
    private sealed class FakeStore : IIntStore
    {
        public readonly HashSet<string> Done = new();

        public int Load(string key, int fallback) => Done.Contains(key) ? 1 : fallback;

        public void Save(string key, int value)
        {
            Assert.AreEqual(1, value);
            Done.Add(key);
        }
    }

    [Test]
    public void TableRowsFollowTheEnumOrder()
    {
        Assert.AreEqual(System.Enum.GetValues(typeof(HintAction)).Length, KeyHints.Count);
        for (int i = 0; i < KeyHints.Count; i++) Assert.AreEqual(i, (int)KeyHints.All[i].Action);
    }

    [Test]
    public void EveryRowHasALabelAndKeyText()
    {
        for (int i = 0; i < KeyHints.Count; i++)
        {
            KeyHint hint = KeyHints.All[i];
            Assert.IsFalse(string.IsNullOrWhiteSpace(hint.Label), hint.Action.ToString());
            Assert.IsFalse(string.IsNullOrWhiteSpace(hint.Keys), hint.Action.ToString());
            Assert.IsFalse(string.IsNullOrWhiteSpace(hint.Source), hint.Action.ToString());
            Assert.IsFalse(string.IsNullOrWhiteSpace(ControlHintsView.KeyText(in hint, null)), hint.Action.ToString());
        }
    }

    [Test]
    public void TextFitsTheLengthCap()
    {
        for (int i = 0; i < KeyHints.Count; i++)
        {
            KeyHint hint = KeyHints.All[i];
            Assert.LessOrEqual(hint.Keys.Length, ControlHintsView.MaxKeys, hint.Action.ToString());
            Assert.LessOrEqual(hint.Label.Length, ControlHintsView.MaxLabel, hint.Action.ToString());
        }
    }

    [Test]
    public void ResolvedKeyTextIsCappedAndBlankFallsBack()
    {
        KeyHint hint = KeyHints.Of(HintAction.Move);

        Assert.AreEqual(ControlHintsView.MaxKeys, ControlHintsView.KeyText(in hint, new string('x', 200)).Length);
        Assert.AreEqual(hint.Keys, ControlHintsView.KeyText(in hint, "  "));
        Assert.AreEqual("Up/Down", ControlHintsView.KeyText(in hint, "Up/Down"));
    }

    [Test]
    public void MapRowsNameAnActionAndHardCodedRowsDoNot()
    {
        Assert.IsTrue(KeyHints.TryFromMapAction("Jump (Space)", out HintAction action));
        Assert.AreEqual(HintAction.Jump, action);
        Assert.IsFalse(KeyHints.TryFromMapAction("R", out _));
        Assert.IsFalse(KeyHints.Of(HintAction.BodyReadings).FromMap);
        Assert.IsTrue(KeyHints.Of(HintAction.Inventory).FromMap);
    }

    [Test]
    public void TheListIsClosedOnAFreshInstallAndTheKeyOfTheListIsNotKnown()
    {
        var state = new ControlHintsState(new FakeStore());

        Assert.IsFalse(state.Visible);
        Assert.IsFalse(state.ToggleKnown);
    }

    [Test]
    public void EveryGroupHasANameAndAtLeastOneRow()
    {
        for (var group = HintGroup.Body; group < HintGroup.Count; group++)
        {
            Assert.IsNotEmpty(KeyHints.GroupName(group));
            Assert.IsTrue(System.Array.Exists(KeyHints.All, hint => hint.Group == group), group.ToString());
        }
    }

    [Test]
    public void MarkingAnActionMakesItKnownOnce()
    {
        var state = new ControlHintsState(new FakeStore());

        Assert.IsTrue(state.Mark(HintAction.Court));

        Assert.IsTrue(state.IsDone(HintAction.Court));
        Assert.IsFalse(state.IsDone(HintAction.Jump));
        Assert.IsFalse(state.Mark(HintAction.Court));
    }

    [Test]
    public void ToggleOpensAndClosesTheListAndIsRememberedAsKnown()
    {
        var store = new FakeStore();
        var state = new ControlHintsState(store);

        state.Toggle();
        Assert.IsTrue(state.Visible);
        Assert.IsTrue(state.ToggleKnown);
        state.Toggle();
        Assert.IsFalse(state.Visible);
        Assert.IsTrue(state.ToggleKnown);

        var next = new ControlHintsState(store);
        Assert.IsTrue(next.ToggleKnown);
        Assert.IsFalse(next.Visible, "a new session starts with the list closed");
    }

    [Test]
    public void DoneSetRoundTripsThroughThePreferenceStore()
    {
        var store = new FakeStore();
        var first = new ControlHintsState(store);
        first.Mark(HintAction.Jump);
        first.Mark(HintAction.Deposit);

        CollectionAssert.AreEquivalent(new[] { KeyHints.PrefKeys[(int)HintAction.Jump], KeyHints.PrefKeys[(int)HintAction.Deposit] }, store.Done);

        var second = new ControlHintsState(store);
        Assert.IsTrue(second.IsDone(HintAction.Jump));
        Assert.IsTrue(second.IsDone(HintAction.Deposit));
        Assert.IsFalse(second.IsDone(HintAction.Move));
    }

    [Test]
    public void PreferenceKeysAreOnePerActionAndDistinct()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < KeyHints.Count; i++)
        {
            Assert.IsTrue(KeyHints.PrefKeys[i].StartsWith(KeyHints.PrefPrefix));
            Assert.IsTrue(seen.Add(KeyHints.PrefKeys[i]));
        }
    }

    [Test]
    public void TheHintRowForRestIsListedWithItsKeyAndFitsTheLabelCap()
    {
        ref readonly KeyHint hint = ref KeyHints.Of(HintAction.Rest);
        Assert.AreEqual("Z", hint.Keys);
        Assert.IsFalse(hint.FromMap);
        Assert.LessOrEqual(hint.Label.Length, ControlHintsView.MaxLabel);
        Assert.LessOrEqual(hint.Keys.Length, ControlHintsView.MaxKeys);

        var state = new ControlHintsState(null);
        Assert.IsFalse(state.IsDone(HintAction.Rest));
        Assert.IsTrue(state.Mark(HintAction.Rest));
        Assert.IsTrue(state.IsDone(HintAction.Rest));
    }
}
