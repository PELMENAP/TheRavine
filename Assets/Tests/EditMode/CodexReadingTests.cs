using System;
using NUnit.Framework;
using TheRavine.EntitySystem.AI.Codex;
using TheRavine.UI.Laws;
using UnityEngine;

[Category("Core")]
public class CodexReadingTests : RussianUiTests
{
    private sealed class Purse : ICodexPurse
    {
        public float Energy = 1000;
        public float Balance(int author) => Energy;
        public bool TryDebit(int author, float amount)
        {
            if (amount > Energy) return false;
            Energy -= amount;
            return true;
        }
    }

    private SimulationRules rules;
    private WorldCodexService service;
    private Purse purse;
    private const int Food = (int)VarianceAxis.FoodGrowth;
    private const int Burn = (int)VarianceAxis.Metabolism;

    [SetUp]
    public void Open()
    {
        rules = ScriptableObject.CreateInstance<SimulationRules>();
        purse = new Purse();
        service = new WorldCodexService(rules, null, purse);
    }

    [TearDown]
    public void Close() => UnityEngine.Object.DestroyImmediate(rules);

    private CodexReading Read() => CodexReading.Read(service, rules, 0);

    [Test]
    public void PreviewChecksSignedPercentagesWithoutAttemptingAProposal()
    {
        var view = Read();
        Assert.IsEmpty(view.Laws);
        CollectionAssert.AreEqual(new float[CodexReading.Axes], view.Theta);
        var delta = new float[CodexReading.Axes];
        Assert.AreEqual(CodexError.BadValue, LawsView.ParseDelta("-100", view, Food, out _));
        Assert.AreEqual(CodexError.OutOfBounds, LawsView.ParseDelta("90", view, Food, out _));
        Assert.AreEqual(CodexError.None, LawsView.ParseDelta("10", view, Food, out delta[Food]));
        Assert.AreEqual(0.1d, LawsView.Relative(delta[Food]), 1e-6);
        Assert.Greater(CodexMath.Cost(delta, view.Prices), view.Budget);
        Assert.AreEqual(CodexError.Inadmissible, service.Check(delta));
        Assert.AreEqual(CodexError.None, LawsView.ParseDelta("-5,5", view, (int)VarianceAxis.FoodValue, out delta[(int)VarianceAxis.FoodValue]));
        Assert.AreEqual(CodexError.None, service.Check(delta));
        Assert.AreEqual(0, service.ProposalsAttempted);
        Assert.AreEqual(1000f, purse.Energy);
        Assert.AreEqual(0, service.Version);
        Assert.AreNotEqual("0%", LawsView.Direction(1e-10f));
    }

    [Test]
    public void ConflictingRecordsShowPublishedValuesOnlyAndCannotRetargetAfterExpiry()
    {
        var delta = new float[CodexReading.Axes];
        delta[Burn] = 0.02f;
        Assert.IsTrue(service.TryPropose(1, delta, out int first, out _));
        delta[Burn] = -0.02f;
        Assert.IsTrue(service.TryPropose(2, delta, out int second, out _));
        Assert.IsTrue(service.TryInvest(2, second, 50.5f, out _));
        Assert.IsTrue(service.TryOppose(1, Burn, 1.5f, out _));
        Assert.AreEqual(1, Read().Effective[Burn]);
        service.Step(0);
        float balance = purse.Energy;
        var view = CodexReading.Decode(Read().Encode());
        Assert.AreEqual(2, view.Laws.Length);
        Assert.IsTrue(LawsView.Matches(view.Laws[0], "#" + first));
        Assert.IsTrue(LawsView.Matches(view.Laws[0], "обмен"));
        Assert.IsTrue(LawsView.Matches(view.Laws[0], "Существо #1"));
        Assert.AreEqual(service.Theta[Burn], view.Theta[Burn]);
        Assert.AreEqual(service.EffectiveMultiplier(Burn), view.Effective[Burn]);
        Assert.Less(view.Effective[Burn], 1f);
        Assert.AreEqual(service.Opposition[Burn], view.Opposition[Burn]);
        Assert.AreEqual(service.Laws[1].Support, view.Laws[1].Support);
        Assert.AreEqual(service.Prices[Burn], view.Prices[Burn]);
        Assert.AreEqual(balance, purse.Energy);
        float dt = Mathf.Log(service.Laws[0].Support * 2 / rules.CodexPruneSupport) / rules.CodexSupportDecay;
        service.Step(dt);
        var next = Read();
        Assert.AreEqual(-1, next.IndexOf(first));
        Assert.AreEqual(0, next.IndexOf(second));
        Assert.IsFalse(service.TryInvest(1, first, 3f, out var error));
        Assert.AreEqual(CodexError.NoSuchLaw, error);
        Assert.AreEqual(balance, purse.Energy);
    }

    [Test]
    public void OldReadsCannotCrossOpeningsAndPaymentsCannotCrossConnections()
    {
        var session = new CodexSession();
        session.Watch(true);
        uint opening = session.Opening;
        uint serial = session.Begin(LobbyAction.Support);
        Assert.IsTrue(session.Admit(serial));
        Assert.IsFalse(session.Admit(serial));
        session.Watch(false);
        session.Watch(true);
        Assert.IsFalse(session.Accepts(opening));
        Assert.AreEqual(0u, session.Begin(LobbyAction.Oppose));
        var paid = new LobbyResultEvent { LawId = 7 };
        Assert.IsFalse(session.Receive(0, paid));
        Assert.IsTrue(session.Receive(serial, paid));
        Assert.IsFalse(session.Receive(serial, paid));
        Assert.IsTrue(session.Take(out var result));
        Assert.AreEqual(0, result.LawId);
        Assert.IsFalse(session.Take(out _));
        uint lost = session.Begin(LobbyAction.Propose);
        session.Disconnect();
        session.Watch(true);
        Assert.IsFalse(session.Pending);
        uint fresh = session.Begin(LobbyAction.Propose);
        Assert.IsFalse(session.Receive(lost, paid));
        Assert.IsTrue(session.Receive(fresh, paid));
        Assert.IsTrue(session.Take(out result));
        Assert.AreEqual(7, result.LawId);
    }

    [Test]
    public void FullCodexRoundTripsAndBadPacketsAreRejected()
    {
        var delta = new float[CodexReading.Axes];
        delta[Burn] = 0.01f;
        for (int i = 0; i < rules.CodexMaxLaws; i++)
            Assert.IsTrue(service.TryPropose(1, delta, out _, out _));
        float balance = purse.Energy;
        Assert.IsFalse(service.TryPropose(1, delta, out _, out var error));
        Assert.AreEqual(CodexError.CodexFull, error);
        Assert.AreEqual(balance, purse.Energy);
        var view = Read();
        var bytes = view.Encode();
        Assert.AreEqual(view.Capacity, CodexReading.Decode(bytes).Laws.Length);
        Assert.IsNull(CodexReading.Decode(null));
        Assert.IsNull(CodexReading.Decode(new byte[100000]));
        Assert.IsNull(CodexReading.Decode(bytes[..^1]));
        Assert.IsNull(CodexReading.Decode(Array.Empty<byte>()));
        Array.Resize(ref bytes, bytes.Length + 1);
        Assert.IsNull(CodexReading.Decode(bytes));
        view.Laws[1].Id = view.Laws[0].Id;
        Assert.IsNull(CodexReading.Decode(view.Encode()));
        view.Effective[0] = float.NaN;
        Assert.IsNull(CodexReading.Decode(view.Encode()));
    }
}
