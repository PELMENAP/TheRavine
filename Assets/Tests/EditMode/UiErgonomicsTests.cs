using System;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Inventory;

[Category("Core")]
public class UiErgonomicsTests
{
    [Test]
    public void OneEscapeCannotDismissBothWindowAndConsole()
    {
        object console = new(), window = new();
        object previous = UiFocus.ConsoleOwner;
        try
        {
            UiFocus.ConsoleOwner = console;
            UiFocus.Set(console, true);
            Assert.IsFalse(UiFocus.CanOpenWindow(false));
            Assert.IsTrue(UiFocus.CanOpenWindow(true));
            UiFocus.Set(window, true);
            Assert.IsFalse(UiFocus.ClaimEscape(console, 100));
            Assert.IsTrue(UiFocus.ClaimEscape(window, 100));
            UiFocus.Set(window, false);
            Assert.IsFalse(UiFocus.ClaimEscape(console, 100));
            Assert.IsTrue(UiFocus.ClaimEscape(console, 101));
        }
        finally
        {
            UiFocus.Set(window, false);
            UiFocus.Set(console, false);
            UiFocus.ConsoleOwner = previous;
        }
    }

    [Test]
    public void CancelLoadingAndReleaseSceneOwnersInEitherOrder()
    {
        object inventory = new(), loading = new();
        try
        {
            UiFocus.Set(inventory, true);
            UiFocus.Set(inventory, true);
            Assert.IsFalse(HudMessage.MayShow(HudMessage.Priority.Hint, inventory));
            Assert.IsTrue(HudMessage.MayShow(HudMessage.Priority.ActionResult, inventory));
            UiFocus.Set(loading, true);
            Assert.IsFalse(HudMessage.MayShow(HudMessage.Priority.ActionResult, inventory));
            UiFocus.Set(loading, false);
            Assert.IsTrue(UiFocus.Owns(inventory));
            UiFocus.Set(loading, true);
            UiFocus.Set(inventory, false);
            Assert.IsTrue(UiFocus.Owns(loading));
        }
        finally
        {
            UiFocus.Set(inventory, false);
            UiFocus.Set(loading, false);
        }
        Assert.IsTrue(UiFocus.Free);
    }

    [Test]
    public void F2DoesNotDependOnAnEnabledTab()
    {
        Assert.IsFalse(Array.Exists(WindowTab.All, t => t.Action == HintAction.View));
        Assert.IsTrue(WindowTab.IsOnFor(HintAction.View));
    }

    [TestCase("if x", "    ")]
    [TestCase("    while x", "        ")]
    [TestCase("    & if кириллица", "    ")]
    [TestCase("    end", "")]
    [TestCase("    endif", "    ")]
    public void RiveIndentationUsesTokens(string source, string expected)
    {
        Assert.AreEqual(expected, RiveEditing.Indentation(source));
    }

    [TestCase(0, 1, true)]
    [TestCase(1, 2, true)]
    [TestCase(2, 3, true)]
    [TestCase(3, 0, true)]
    [TestCase(-1, 0, false)]
    [TestCase(1, 1, false)]
    [TestCase(0, 2, false)]
    [TestCase(3, -1, false)]
    public void OnlyAdjacentSeasonsTurn(int from, int to, bool turn)
    {
        Assert.AreEqual(turn, SlavicMotifs.NextQuarter(from, to));
    }

    [Test]
    public void ThreeUnitsIncludeFeesAndOnlyCrossingLiquidity()
    {
        Assert.IsTrue(MarketView.Estimate(OrderSide.Buy, 3, 100, 0.02f, out long cost, out long fee));
        Assert.AreEqual(306, cost);
        Assert.AreEqual(6, fee);
        Assert.IsTrue(MarketView.Estimate(OrderSide.Sell, 3, 100, 0.02f, out long revenue, out _));
        Assert.AreEqual(294, revenue);
        var asks = new[] { new DepthLevel { Price = 100, Quantity = 2 }, new DepthLevel { Price = 101, Quantity = 4 } };
        Assert.AreEqual(2, MarketView.VisibleVolume(OrderSide.Buy, 100, asks));
        Assert.AreEqual(0, MarketView.VisibleVolume(OrderSide.Buy, 99, asks));
        Assert.AreEqual(0, MarketView.VisibleVolume(OrderSide.Sell, 100, Array.Empty<DepthLevel>()));
        Assert.IsFalse(MarketView.Estimate(OrderSide.Buy, 3, long.MaxValue, 0, out _, out _));
        Assert.IsFalse(MarketView.Estimate(OrderSide.Buy, 1, long.MaxValue, 0.01f, out _, out _));
        Assert.IsFalse(MarketView.Estimate(OrderSide.Sell, 0, 1, 0, out _, out _));
    }

    [Test]
    public void WeightedAverageIsNotALastTrade()
    {
        Assert.AreEqual(0, MarketView.LastTrade(Array.Empty<PriceBucket>()));
        Assert.AreEqual(0, MarketView.LastTrade(new[] { new PriceBucket { Price = 4, Min = 2, Max = 6, Volume = 2 } }));
        Assert.AreEqual(4, MarketView.LastTrade(new[] { new PriceBucket { Price = 4, Min = 4, Max = 4, Volume = 1 } }));
    }

    [Test]
    public void DismissRequestedClearsSubscribedFocusOwners()
    {
        object window = new(), console = new(), pause = new();
        void CloseWindow() => UiFocus.Set(window, false);
        void CloseConsole() => UiFocus.Set(console, false);
        UiFocus.DismissRequested += CloseWindow;
        UiFocus.DismissRequested += CloseConsole;
        try
        {
            UiFocus.Set(window, true);
            UiFocus.Set(console, true);
            Assert.IsFalse(UiFocus.Free);
            UiFocus.RequestDismiss();
            Assert.IsTrue(UiFocus.Free);

            UiFocus.Set(pause, true);
            UiFocus.RequestDismiss();
            Assert.IsTrue(UiFocus.Owns(pause));
        }
        finally
        {
            UiFocus.DismissRequested -= CloseWindow;
            UiFocus.DismissRequested -= CloseConsole;
            UiFocus.Set(window, false);
            UiFocus.Set(console, false);
            UiFocus.Set(pause, false);
        }
    }
}
