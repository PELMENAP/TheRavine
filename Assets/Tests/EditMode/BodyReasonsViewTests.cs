using System.Collections.Generic;
using NUnit.Framework;

using TheRavine.EntityControl;

[Category("Core")]
public class BodyReasonsViewTests : RussianUiTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static IEnumerable<string> FixedTexts()
    {
        for (int i = 0; i < CreatureReasons.Capacity; i++)
        {
            var kind = (ReasonKind)i;
            yield return BodyReasonsView.Label(kind);
            yield return BodyReasonsView.Source(kind);
        }
        for (int code = 0; code < (int)CourtResult.Count; code++) yield return BodyReasonsView.CourtResultText((byte)code);
        yield return BodyReasonsView.CourtResultText(CourtGate.NoReply);
        yield return BodyReasonsView.CourtResultText(200);
        yield return BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.None);
        yield return BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.Born);
        yield return BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.NotAttempted);
        yield return BodyReasonsView.BirthText((byte)CourtResult.Queued, 200);
        yield return BodyReasonsView.BirthText((byte)CourtResult.NoColony, BirthOutcome.None);
        for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++)
            yield return BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.Failed((ColonyStats.BirthFailure)i));
        for (int s = 0; s <= (int)BodyReadStatus.Dead; s++) yield return BodyReasonsView.StatusText((BodyReadStatus)s);
        yield return BodyReasonsView.Title;
    }

    [Test]
    public void EveryFixedTextIsShortPlainAndFreeOfMarkupAndExclamations()
    {
        foreach (string text in FixedTexts())
        {
            Assert.IsNotNull(text);
            Assert.LessOrEqual(text.Length, BodyReasonsView.MaxText, text);
            Assert.IsFalse(text.Contains("!"), text);
            Assert.IsFalse(text.Contains("<") || text.Contains(">"), text);
            Assert.IsFalse(text.EndsWith("."), text);
        }
    }

    [Test]
    public void EveryLabelIsNamedAndTheNamesAreDistinct()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < CreatureReasons.Capacity; i++)
        {
            string label = BodyReasonsView.Label((ReasonKind)i);
            Assert.AreNotEqual("-", label, ((ReasonKind)i).ToString());
            Assert.IsTrue(seen.Add(label), label);
        }
    }

    [Test]
    public void OneFormatPerQuantity()
    {
        Assert.AreEqual("62%", BodyReasonsView.Format(ReasonQuantity.Fraction, 0.62f));
        Assert.AreEqual("0%", BodyReasonsView.Format(ReasonQuantity.Fraction, 0f));
        Assert.AreEqual("x1.50", BodyReasonsView.Format(ReasonQuantity.Factor, 1.5f));
        Assert.AreEqual("x1.00", BodyReasonsView.Format(ReasonQuantity.Factor, 1f));
        Assert.AreEqual("2.5", BodyReasonsView.Format(ReasonQuantity.Warmth, 2.5f));
        Assert.AreEqual("30 с", BodyReasonsView.Format(ReasonQuantity.Seconds, 30f));
        Assert.AreEqual("да", BodyReasonsView.Format(ReasonQuantity.Flag, 1f));
        Assert.AreEqual("нет", BodyReasonsView.Format(ReasonQuantity.Flag, 0f));
        Assert.AreEqual(BodyReasonsView.Format(ReasonQuantity.Fraction, 0.62f), BodyReasonsView.Percent(0.62f));
    }

    [Test]
    public void ExtremeAndNonFiniteValuesStayWithinTheLengthCap()
    {
        float[] values = { float.MaxValue, float.MinValue, float.PositiveInfinity, float.NegativeInfinity, float.NaN, 1e12f, -1e12f };
        for (int q = 0; q <= (int)ReasonQuantity.Seconds; q++)
            foreach (float value in values)
            {
                string text = BodyReasonsView.Format((ReasonQuantity)q, value);
                Assert.LessOrEqual(text.Length, BodyReasonsView.MaxText, q + " " + value);
                Assert.IsNotEmpty(text);
            }
        Assert.AreEqual("-", BodyReasonsView.Format(ReasonQuantity.Fraction, float.NaN));
    }

    [Test]
    public void RowsReadTheSameInEveryCultureAndKeyEqualsDisplay()
    {
        var previous = System.Threading.Thread.CurrentThread.CurrentCulture;
        try
        {
            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");
            Assert.AreEqual("x1.50", BodyReasonsView.Format(ReasonQuantity.Factor, 1.5f));
            Assert.AreEqual("2.5", BodyReasonsView.Format(ReasonQuantity.Warmth, 2.5f));
        }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = previous; }

        Assert.AreEqual(BodyReasonsView.Key(ReasonQuantity.Fraction, 0.621f), BodyReasonsView.Key(ReasonQuantity.Fraction, 0.624f));
        Assert.AreNotEqual(BodyReasonsView.Key(ReasonQuantity.Fraction, 0.62f), BodyReasonsView.Key(ReasonQuantity.Fraction, 0.64f));
        Assert.AreEqual(BodyReasonsView.Key(ReasonQuantity.Warmth, 2.51f), BodyReasonsView.Key(ReasonQuantity.Warmth, 2.54f));
        Assert.AreEqual(1, BodyReasonsView.Key(ReasonQuantity.Flag, 1f));
        Assert.AreEqual(0, BodyReasonsView.Key(ReasonQuantity.Flag, 0f));
    }

    [Test]
    public void EveryReasonHasARowExceptWarmthWhichIsAVitalsLine()
    {
        for (int i = 0; i < CreatureReasons.Capacity; i++)
        {
            var kind = (ReasonKind)i;
            Assert.AreEqual(kind != ReasonKind.WarmthHere, BodyReasonsView.HasRow(kind), kind.ToString());
        }
    }

    [Test]
    public void OnlyAnUnmetConditionIsRefusedAndOnlyConditionsShowAState()
    {
        for (int i = 0; i < CreatureReasons.Capacity; i++)
        {
            var kind = (ReasonKind)i;
            var met = new Reason { Kind = kind, Value = 1f, Threshold = 1f, Met = true };
            var unmet = new Reason { Kind = kind, Value = 0f, Threshold = 1f, Met = false };
            Assert.IsFalse(BodyReasonsView.Refused(in met), kind.ToString());
            Assert.AreEqual(BodyReasonsView.IsCondition(kind), BodyReasonsView.Refused(in unmet), kind.ToString());
            Assert.AreEqual(BodyReasonsView.IsCondition(kind) ? "да" : string.Empty, BodyReasonsView.State(in met));
            Assert.AreEqual(BodyReasonsView.IsCondition(kind) ? "нет" : string.Empty, BodyReasonsView.State(in unmet));
        }
        Assert.IsFalse(BodyReasonsView.IsCondition(ReasonKind.ColdDrain));
        Assert.IsFalse(BodyReasonsView.IsCondition(ReasonKind.ReliefNest));
        Assert.IsTrue(BodyReasonsView.IsCondition(ReasonKind.Hunger));
        Assert.IsTrue(BodyReasonsView.IsCondition(ReasonKind.CourtResidence));
    }

    [Test]
    public void LimitsNameTheRelationAndHideWhereThereIsNoLine()
    {
        var factor = new Reason { Kind = ReasonKind.ColdSeason, Value = 1.3f, Threshold = 1f, Met = false };
        var hunger = new Reason { Kind = ReasonKind.Hunger, Value = 0.3f, Threshold = 0.4f, Met = false };
        var ability = new Reason { Kind = ReasonKind.CourtAbility, Value = 0.3f, Threshold = 1f, Met = false };
        var flag = new Reason { Kind = ReasonKind.CourtSlot, Value = 0f, Threshold = 1f, Met = false };
        var relief = new Reason { Kind = ReasonKind.ReliefNest, Value = 1f, Threshold = 1f, Met = true };
        var warmth = new Reason { Kind = ReasonKind.WarmthHere, Value = 2f, Threshold = 0f, Met = true };
        Assert.AreEqual("<= x1.00", BodyReasonsView.Limit(in factor));
        Assert.AreEqual(">= 40%", BodyReasonsView.Limit(in hunger));
        Assert.AreEqual(">= 100%", BodyReasonsView.Limit(in ability));
        Assert.AreEqual("= да", BodyReasonsView.Limit(in flag));
        Assert.AreEqual(string.Empty, BodyReasonsView.Limit(in relief));
        Assert.AreEqual(string.Empty, BodyReasonsView.Limit(in warmth));
    }

    [Test]
    public void CourtAndBirthTextsComeFromTheServerCodesOnly()
    {
        Assert.AreEqual("принято", BodyReasonsView.CourtResultText((byte)CourtResult.Queued));
        Assert.AreEqual("нет свободных мест", BodyReasonsView.CourtResultText((byte)CourtResult.NoFreeSlot));
        Assert.AreEqual("мало энергии или здоровья", BodyReasonsView.CourtResultText((byte)CourtResult.CannotReproduce));
        Assert.AreEqual("пока нет", BodyReasonsView.CourtResultText(CourtGate.NoReply));
        Assert.AreEqual("неизвестный код", BodyReasonsView.CourtResultText(200));

        Assert.AreEqual("-", BodyReasonsView.BirthText((byte)CourtResult.NoFreeSlot, BirthOutcome.None));
        Assert.AreEqual("ожидание", BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.None));
        Assert.AreEqual("рождение", BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.Born));
        Assert.AreEqual("попыток не было", BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.NotAttempted));
        Assert.AreEqual("резерв родителя", BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.Failed(ColonyStats.BirthFailure.ParentReserve)));
        Assert.AreEqual("нет согласной пары", BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.Failed(ColonyStats.BirthFailure.NoConsent)));
        Assert.AreEqual("неизвестный код", BodyReasonsView.BirthText((byte)CourtResult.Queued, 200));

        var texts = new HashSet<string>();
        for (int i = 0; i < (int)ColonyStats.BirthFailure.Count; i++)
        {
            string text = BodyReasonsView.BirthText((byte)CourtResult.Queued, BirthOutcome.Failed((ColonyStats.BirthFailure)i));
            Assert.AreNotEqual("неизвестный код", text);
            Assert.IsTrue(texts.Add(text), text);
        }
    }

    [Test]
    public void OnlyAnAvailableBodyHasNoStatusLine()
    {
        Assert.AreEqual(string.Empty, BodyReasonsView.StatusText(BodyReadStatus.Ok));
        for (int s = (int)BodyReadStatus.NotReady; s <= (int)BodyReadStatus.Dead; s++)
            StringAssert.StartsWith("Тело недоступно", BodyReasonsView.StatusText((BodyReadStatus)s));
    }

    [Test]
    public void RowsFilledFromRealReasonsAllFormatWithinTheCap()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var rows = new Reason[CreatureReasons.Capacity];
        var cold = new ColdInput { WellFed = 0.4f, Fever = 0.3f, Warmth = 3.7f, Night = true, Winter = true };
        var court = new CourtInput { HasColony = false, EnergyFraction = 0.35f, Energy = 35f, MaxEnergy = 100f, Health = 90f, MaxHealth = 100f,
            EnergyCost = 10f, HealthCost = 5f, Reserve = 0.05f, ResidenceSeconds = 12.5f, TransferEnabled = true };
        int n = CreatureReasons.Fill(rows, in cold, 0.35f, in court, in r);
        Assert.AreEqual(CreatureReasons.Capacity, n);
        for (int i = 0; i < n; i++)
        {
            Assert.LessOrEqual(BodyReasonsView.Value(in rows[i]).Length, BodyReasonsView.MaxText);
            Assert.LessOrEqual(BodyReasonsView.Limit(in rows[i]).Length, BodyReasonsView.MaxText);
            Assert.IsNotEmpty(BodyReasonsView.Value(in rows[i]));
        }
    }

    [Test]
    public void TryReadClearsAgeSpeedAndColonyWhenTheStatusIsNotOk()
    {
        var reading = new BodyReading { Status = BodyReadStatus.Ok, AgeFraction = 0.6f, SpeedMul = 0.8f, ColonyId = 5 };

        BodyReadStatus status = new PlayerEntity().TryRead(reading);

        Assert.AreNotEqual(BodyReadStatus.Ok, status);
        Assert.AreEqual(status, reading.Status);
        Assert.AreEqual(0f, reading.AgeFraction);
        Assert.AreEqual(0f, reading.SpeedMul);
        Assert.AreEqual(-1, reading.ColonyId);
    }

    [Test]
    public void ColonyTextIsTwoDigitsOrNone()
    {
        Assert.AreEqual("02", BodyReasonsView.ColonyText(2));
        Assert.AreEqual("Нет", BodyReasonsView.ColonyText(-1));
        Assert.AreEqual(-1, new BodyReading().ColonyId);
    }
}
