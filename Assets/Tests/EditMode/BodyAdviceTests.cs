using NUnit.Framework;

using TheRavine.EntityControl;

[Category("Core")]
public class BodyAdviceTests : RussianUiTests
{
    private static BodyReading Reading(params Reason[] rows)
    {
        var reading = new BodyReading { Status = BodyReadStatus.Ok, Count = rows.Length };
        rows.CopyTo(reading.Rows, 0);
        return reading;
    }

    private static Reason Row(ReasonKind kind, float value, float threshold, bool met)
        => new() { Kind = kind, Value = value, Threshold = threshold, Met = met };

    [Test]
    public void HungerSaysWhereItEnds()
    {
        AdviceLine fed = BodyAdvice.Food(Reading(Row(ReasonKind.Hunger, 0.8f, 0.4f, true)));
        Assert.IsFalse(fed.Alert);

        AdviceLine hungry = BodyAdvice.Food(Reading(Row(ReasonKind.Hunger, 0.3f, 0.4f, false)));
        Assert.IsTrue(hungry.Alert);
        StringAssert.Contains("30%", hungry.Advice);
        StringAssert.Contains("40%", hungry.Advice);
    }

    [Test]
    public void EnergyLossNamesOnlyTheCausesAtWork()
    {
        AdviceLine calm = BodyAdvice.Warmth(Reading(Row(ReasonKind.ColdDrain, 1f, 1f, true)));
        Assert.IsFalse(calm.Alert);

        AdviceLine night = BodyAdvice.Warmth(Reading(
            Row(ReasonKind.ColdNight, 1.5f, 1f, false), Row(ReasonKind.ColdFever, 1f, 1f, true), Row(ReasonKind.ColdDrain, 1.5f, 1f, false)));
        Assert.IsTrue(night.Alert);
        StringAssert.Contains("x1.50", night.Headline);
        StringAssert.Contains("На ночь", night.Advice);
        StringAssert.DoesNotContain("Жар", night.Advice);
    }

    [Test]
    public void CourtshipNamesTheFirstObstacle()
    {
        AdviceLine stranger = BodyAdvice.Court(Reading(
            Row(ReasonKind.CourtColony, 0f, 1f, false), Row(ReasonKind.CourtResidence, 12f, 30f, false)), "C");
        StringAssert.Contains("12 с из 30 с", stranger.Advice);

        AdviceLine waitingFull = BodyAdvice.Court(Reading(
            Row(ReasonKind.CourtColony, 0f, 1f, false), Row(ReasonKind.CourtSlot, 0f, 1f, false), Row(ReasonKind.CourtResidence, 60f, 60f, true)), "C");
        StringAssert.Contains("свободных мест", waitingFull.Advice);

        AdviceLine full = BodyAdvice.Court(Reading(
            Row(ReasonKind.CourtColony, 1f, 1f, true), Row(ReasonKind.CourtSlot, 0f, 1f, false), Row(ReasonKind.CourtAbility, 0f, 1f, false)), "C");
        StringAssert.Contains("свободных мест", full.Advice);

        AdviceLine ready = BodyAdvice.Court(Reading(Row(ReasonKind.CourtColony, 1f, 1f, true)), "C");
        StringAssert.StartsWith("C ", ready.Advice);
    }

    [Test]
    public void TheRequestLineIsEmptyBeforeTheFirstRequest()
    {
        var reading = Reading();
        Assert.IsEmpty(BodyAdvice.Request(reading));
        reading.CourtResult = (byte)CourtResult.NoFreeSlot;
        StringAssert.Contains("нет свободных мест", BodyAdvice.Request(reading));
    }
}
