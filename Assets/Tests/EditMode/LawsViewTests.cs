using System;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.AI.Codex;
using TheRavine.UI.Hints;
using TheRavine.UI.Laws;

[Category("Core")]
public class LawsViewTests : RussianUiTests
{
    [Test]
    public void TabIsAlwaysPresentAfterColonyAndPreferencesAreAppended()
    {
        int board = Array.FindIndex(WindowTab.All, t => t.Action == HintAction.Board);
        var tab = WindowTab.All[board + 1];
        Assert.AreEqual(HintAction.Laws, tab.Action);
        Assert.AreEqual(UiElement.LawsWindow, tab.Element);
        Assert.IsNull(tab.Exists);
        Assert.AreEqual((int)UiElement.SprintStamina + 1, (int)tab.Element);
        Assert.AreEqual((int)HintAction.Slot + 1, (int)tab.Action);
        Assert.AreEqual("O", LawsKey.Keys[0]);
        Assert.AreEqual(LawsKey.Name, KeyHints.Of(tab.Action).Keys);
        var state = new UiElementState(null);
        state.Choose(tab.Element, state.Look(tab.Element).Toggled());
        Assert.IsFalse(state.IsOn(tab.Element));
        state.Reset();
        Assert.IsTrue(state.IsOn(tab.Element));
    }

    [Test]
    public void AxesHaveDistinctSymbolsNamesAndExplanations()
    {
        string previous = Loc.Current;
        try
        {
            foreach (string language in Loc.Available)
            {
                Loc.Set(language);
                var symbols = new System.Collections.Generic.HashSet<char>();
                for (int k = 0; k < CodexReading.Axes; k++)
                {
                    Assert.IsTrue(Loc.Contains("laws.axis." + (VarianceAxis)k));
                    Assert.IsTrue(Loc.Contains("laws.help." + (VarianceAxis)k));
                    Assert.IsTrue(symbols.Add(LawsView.Caption(k)[0]));
                }
                for (var code = CodexError.NotAuthority; code < CodexError.Count; code++)
                    Assert.IsTrue(Loc.Contains("laws.error." + code));
            }
        }
        finally { Loc.Set(previous); }
    }

    [TestCase("1,25", 1.25f)]
    [TestCase("+0.2", 0.2f)]
    [TestCase("−2,5", -2.5f)]
    public void FractionalInput(string input, float expected)
    {
        Assert.IsTrue(LawsView.Number(input, out float value));
        Assert.AreEqual(expected, value);
    }

    [TestCase("NaN")]
    [TestCase("Infinity")]
    [TestCase("1e99")]
    [TestCase("1,000.00")]
    [TestCase("")]
    public void InvalidInput(string input) => Assert.IsFalse(LawsView.Number(input, out _));

    [Test]
    public void OnlyTheReviewedActCanBeTakenOnce()
    {
        int colony = CodexAuthor.ForColony(2);
        LawPayment Support() => new(LobbyAction.Support, 7, -1, colony, 1.5f, 4, null);
        var request = Support();
        Assert.IsTrue(request.Take(LobbyAction.Support, 7, -1, colony, 1.5f, 4, null));
        Assert.IsFalse(request.Take(LobbyAction.Support, 7, -1, colony, 1.5f, 4, null));
        Assert.IsFalse(Support().Take(LobbyAction.Support, 8, -1, colony, 1.5f, 4, null));
        Assert.IsFalse(Support().Take(LobbyAction.Oppose, 7, -1, colony, 1.5f, 4, null));
        Assert.IsFalse(Support().Take(LobbyAction.Support, 7, -1, colony + 1, 1.5f, 4, null));
        Assert.IsFalse(Support().Take(LobbyAction.Support, 7, -2, colony, 1.5f, 4, null));
        Assert.IsFalse(Support().Take(LobbyAction.Support, 7, -1, colony, 2, 4, null));
        Assert.IsFalse(Support().Take(LobbyAction.Support, 7, -1, colony, 1.5f, 5, null));
        var delta = new float[CodexReading.Axes];
        delta[0] = 0.1f;
        var proposal = new LawPayment(LobbyAction.Propose, 0, -1, 0, 5, 0, delta);
        delta[0] = -0.1f;
        Assert.IsFalse(proposal.Take(LobbyAction.Propose, 0, -1, 0, 5, 0, delta));
    }
}
