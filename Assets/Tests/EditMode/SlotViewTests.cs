using System;
using System.Collections.Generic;
using NUnit.Framework;

[Category("Core")]
public class SlotViewTests : RussianUiTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    [Test]
    public void EveryChoiceOfLinesIsLegal()
    {
        SlotSet set = _rules.Slot;
        foreach (int lines in SlotView.LineChoices) Assert.IsTrue(SlotLaw.IsLegal(lines, 1, in set), lines.ToString());
        Assert.AreEqual(SlotLaw.MaxLines, SlotView.LineChoices[^1]);
    }

    [Test]
    public void TheReasonNamesWhatIsInTheWay()
    {
        long cost = SlotLaw.Cost(5, 2);
        Assert.AreEqual(10, cost);
        Assert.IsEmpty(SlotView.Reason(cost, 10, 10, false));
        Assert.AreEqual("Автомат занят", SlotView.Reason(cost, 10, 10, true));
        Assert.AreEqual("Не хватает денег", SlotView.Reason(cost, 9, 10, false));
        Assert.AreEqual("Предел ставки 5", SlotView.Reason(cost, 10, 5, false));
        Assert.AreEqual("Не хватает денег", SlotView.Reason(cost, 0, 0, false));
    }

    [Test]
    public void PaysAreMultipliedByTheCoinsOfALine()
    {
        SlotSymbol dearest = _rules.Slot.Symbols[5];
        Assert.AreEqual(dearest.pay3, SlotView.Pay(in dearest, 3, 1));
        Assert.AreEqual(dearest.pay4 * 7L, SlotView.Pay(in dearest, 4, 7));
        Assert.AreEqual(dearest.pay5 * 50L, SlotView.Pay(in dearest, 5, 50));
        Assert.AreEqual(0, SlotView.Pay(in dearest, 2, 50));
    }

    [Test]
    public void TheOutcomeStandsBesideWhatWasPutIn()
    {
        Assert.AreEqual("Без выигрыша, ставка 5", SlotView.Outcome(0, 5, 0));
        Assert.AreEqual("Выигрыш 3, ставка 5", SlotView.Outcome(3, 5, 0));
        Assert.AreEqual("Выигрыш 40, ставка 5, бесплатных игр · 5", SlotView.Outcome(40, 5, 5));
        Assert.AreEqual("Без выигрыша, ставка 5, бесплатных игр · 1", SlotView.Outcome(0, 5, 1));
        Assert.AreEqual("Бесплатная игра 2 из 5", SlotView.FreeGame(2, 5));
    }

    [Test]
    public void EveryRefusalHasItsOwnText()
    {
        var seen = new HashSet<string>();
        foreach (CasinoResult result in Enum.GetValues(typeof(CasinoResult)))
        {
            string text = SlotView.Refusal(result);
            Assert.AreEqual(result == CasinoResult.Ok, text.Length == 0, result.ToString());
            Assert.IsTrue(seen.Add(text), result.ToString());
        }
    }

    [Test]
    public void AnAnswerTellsTheHouseOnlyWhenTheServerReachedIt()
    {
        foreach (CasinoResult result in Enum.GetValues(typeof(CasinoResult)))
            Assert.AreEqual(result is CasinoResult.Ok or CasinoResult.BadRequest or CasinoResult.NoMoney or CasinoResult.HouseShort,
                SlotView.TellsHouse(result), result.ToString());
    }

    [Test]
    public void TheHouseIsTheVaultOrAColony()
    {
        Assert.AreEqual("Казна", SlotView.House(0));
        Assert.AreEqual("Колония " + ColonyPhenotype.Code(3), SlotView.House(3));
    }

    [Test]
    public void TheReturnComesFromTheLaw()
    {
        SlotSet set = _rules.Slot;
        Assert.AreEqual("Средний возврат из 100 монет · 94", SlotView.ReturnText(in set));

        var symbols = (SlotSymbol[])set.Symbols.Clone();
        for (int s = 0; s < symbols.Length; s++) symbols[s].pay3 = symbols[s].pay4 = symbols[s].pay5 = 0;
        var poor = new SlotSet(symbols, set.FreeGames, set.TopWin, set.MaxCoins);
        Assert.AreEqual("Средний возврат из 100 монет · 0", SlotView.ReturnText(in poor));
    }

    [Test]
    public void OnlyASymbolWithoutPaysExplainsItself()
    {
        SlotSet set = _rules.Slot;
        foreach (SlotSymbol symbol in set.Symbols)
            Assert.AreEqual(symbol.role == SlotRole.Plain, SlotView.RoleText(symbol.role, in set).Length == 0);
        StringAssert.Contains(set.FreeGames.ToString(), SlotView.RoleText(SlotRole.Scatter, in set));
    }
}
