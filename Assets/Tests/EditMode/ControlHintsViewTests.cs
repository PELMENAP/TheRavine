using System.Collections.Generic;
using NUnit.Framework;

public class ControlHintsViewTests
{
    private const double Window = 60.0;

    private sealed class FakeStore : IHintStore
    {
        public readonly HashSet<string> Done = new();

        public bool IsDone(string key) => Done.Contains(key);

        public void SetDone(string key) => Done.Add(key);
    }

    private static bool Shows(int mask, HintAction action) => (mask & (1 << (int)action)) != 0;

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
    public void EveryHintShowsOnAFreshInstall()
    {
        var state = new ControlHintsState(new FakeStore());

        Assert.AreEqual(KeyHints.AllMask, state.VisibleMask(0, Window));
        Assert.AreEqual(KeyHints.AllMask, state.VisibleMask(Window + 1, Window));
    }

    [Test]
    public void MarkingAnActionRemovesItsRowInAndAfterTheFirstWindow()
    {
        var state = new ControlHintsState(new FakeStore());

        Assert.IsTrue(state.Mark(HintAction.Court));

        Assert.IsFalse(Shows(state.VisibleMask(10, Window), HintAction.Court));
        Assert.IsFalse(Shows(state.VisibleMask(Window + 1, Window), HintAction.Court));
        Assert.IsTrue(Shows(state.VisibleMask(10, Window), HintAction.Jump));
        Assert.IsTrue(state.IsDone(HintAction.Court));
        Assert.IsFalse(state.Mark(HintAction.Court));
    }

    [Test]
    public void ToggleHidesAndRestoresTheWholeStrip()
    {
        var state = new ControlHintsState(new FakeStore());
        Assert.IsTrue(state.Visible);

        state.Toggle();
        Assert.IsFalse(state.Visible);
        Assert.AreEqual(0, state.VisibleMask(0, Window));
        Assert.AreEqual(0, state.VisibleMask(Window + 1, Window));

        state.Toggle();
        Assert.IsTrue(state.Visible);
        Assert.AreEqual(KeyHints.AllMask, state.VisibleMask(0, Window));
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
        Assert.AreEqual(KeyHints.AllMask & ~(1 << (int)HintAction.Jump) & ~(1 << (int)HintAction.Deposit), second.VisibleMask(Window + 1, Window));
    }

    [Test]
    public void ActionsDoneEarlierStillShowInTheFirstWindowOfANewSession()
    {
        var store = new FakeStore();
        new ControlHintsState(store).Mark(HintAction.Jump);

        var next = new ControlHintsState(store);

        Assert.IsTrue(Shows(next.VisibleMask(1, Window), HintAction.Jump));
        Assert.IsFalse(Shows(next.VisibleMask(Window + 1, Window), HintAction.Jump));
        next.Mark(HintAction.Jump);
        Assert.IsFalse(Shows(next.VisibleMask(1, Window), HintAction.Jump));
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
    public void DimStartsWhenTheFirstWindowEnds()
    {
        Assert.IsTrue(ControlHintsView.InFirstWindow(0, Window));
        Assert.IsTrue(ControlHintsView.InFirstWindow(Window - 0.1, Window));
        Assert.IsFalse(ControlHintsView.InFirstWindow(Window, Window));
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
