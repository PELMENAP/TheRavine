using System;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class DealPanelViewTests
{
    private static readonly DealVerb[] Actions = new DealVerb[DealPanelView.MaxActions];

    private static DealRow Row(DealRowKind kind, DealFlags flags = DealFlags.CanAct)
        => new() { Kind = kind, Flags = flags, Id = 7, Party = 2, Subject = (int)CargoKind.Food, Value = 40f, Amount = 100, Back = 20 };

    [Test]
    public void AConfirmationSendsWhatTheRowOffers()
    {
        var offer = Row(DealRowKind.LessonOffer);
        Assert.AreEqual(1, DealPanelView.Actions(in offer, Actions));
        var request = DealPanelView.Request(Actions[0], in offer, 0);
        Assert.AreEqual(DealVerb.BuyLesson, request.Verb);
        Assert.AreEqual(2, request.Target);

        var caravan = Row(DealRowKind.Caravan);
        Assert.AreEqual(2, DealPanelView.Actions(in caravan, Actions));
        Assert.AreEqual(DealVerb.SponsorGuard, Actions[0]);
        Assert.AreEqual(DealVerb.RaidCaravan, Actions[1]);
        caravan.Subject = (int)CargoKind.Stone;
        Assert.AreEqual(1, DealPanelView.Actions(in caravan, Actions));

        var quote = Row(DealRowKind.CaravanQuote);
        request = DealPanelView.Request(DealVerb.OrderCaravan, in quote, 3);
        Assert.AreEqual(3, request.Target);
        Assert.AreEqual(2L, request.Amount);
        Assert.AreEqual(40f, request.Value);

        var borrower = Row(DealRowKind.Borrower);
        Assert.IsTrue(DealPanelView.TryChoice(in borrower, out _, out long min, out long max, out long start));
        Assert.AreEqual(20, min);
        Assert.AreEqual(100, max);
        Assert.AreEqual(20, start);
        Assert.AreEqual(50L, DealPanelView.Request(DealVerb.Lend, in borrower, 50).Amount);
    }

    [Test]
    public void ARowThatCannotBeConfirmedOffersNothing()
    {
        var borrower = Row(DealRowKind.Borrower, DealFlags.None);
        Assert.AreEqual(0, DealPanelView.Actions(in borrower, Actions));
        Assert.IsFalse(DealPanelView.TryChoice(in borrower, out _, out _, out _, out _));
        var loan = Row(DealRowKind.Loan, DealFlags.Own);
        Assert.AreEqual(0, DealPanelView.Actions(in loan, Actions));
        var bounty = Row(DealRowKind.Bounty, DealFlags.None);
        Assert.AreEqual(0, DealPanelView.Actions(in bounty, Actions));
        var news = Row(DealRowKind.NewsOffer, DealFlags.Own);
        Assert.AreEqual(0, DealPanelView.Actions(in news, Actions));
    }

    [Test]
    public void OwnDealsAreToldApart_AndEveryRowStatesItsTerms()
    {
        var lesson = Row(DealRowKind.Lesson, DealFlags.None);
        var open = Row(DealRowKind.NewsOffer);
        Assert.IsTrue(DealPanelView.IsOwn(in lesson));
        Assert.IsFalse(DealPanelView.IsOwn(in open));
        Assert.IsTrue(DealPanelView.Same(in open, in open));
        Assert.IsFalse(DealPanelView.Same(in open, in lesson));

        for (var kind = DealRowKind.Bounty; kind < DealRowKind.Count; kind++)
        {
            var row = Row(kind);
            Assert.IsNotEmpty(DealPanelView.Title(in row), kind.ToString());
            Assert.IsNotEmpty(DealPanelView.Terms(in row), kind.ToString());
        }
        Assert.IsNotEmpty(DealPanelView.Empty(true));
        Assert.IsNotEmpty(DealPanelView.Empty(false));
    }

    [Test]
    public void EveryRefusalHasItsText()
    {
        foreach (DealResult result in Enum.GetValues(typeof(DealResult)))
        {
            if (result == DealResult.Count) continue;
            Assert.IsNotEmpty(DealPanelView.Answer(result));
            if (result > DealResult.NotReady)
                Assert.AreNotEqual(DealPanelView.Answer(DealResult.NotReady), DealPanelView.Answer(result), result.ToString());
        }
    }

    [Test]
    public void AnEmptyListCrossesTheWire()
    {
        var packet = new DealPacket();
        for (var tab = DealTab.Bounties; tab < DealTab.Count; tab++)
        {
            packet.Reset(tab, 5);
            Assert.IsTrue(DealPacket.TryDecode(packet.Encode(), out var read));
            Assert.AreEqual(tab, read.Tab);
            Assert.AreEqual(0, read.Count);
        }
    }
}
