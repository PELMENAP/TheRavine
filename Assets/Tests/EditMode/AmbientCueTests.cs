using NUnit.Framework;
using TheRavine.EntityControl;

[Category("Core")]
public class AmbientCueTests : RussianUiTests
{
    private const float HurtBelow = 0.35f;

    private static BodyReading Clear()
    {
        var reading = new BodyReading { Status = BodyReadStatus.Ok, Health = 1f, Energy = 1f };
        Add(reading, ReasonKind.ColdDrain, 1f, 1f, true);
        Add(reading, ReasonKind.WarmthHere, 0f, 0f, false);
        Add(reading, ReasonKind.Hunger, 0.8f, 0.3f, true);
        return reading;
    }

    private static void Add(BodyReading reading, ReasonKind kind, float value, float threshold, bool met)
    {
        for (int i = 0; i < reading.Count; i++)
        {
            if (reading.Rows[i].Kind != kind) continue;
            reading.Rows[i] = new Reason { Kind = kind, Value = value, Threshold = threshold, Met = met };
            return;
        }
        reading.Rows[reading.Count++] = new Reason { Kind = kind, Value = value, Threshold = threshold, Met = met };
    }

    [Test]
    public void AllClearReturnsNone()
    {
        Assert.AreEqual(AmbientCues.None, AmbientCue.Select(Clear(), HurtBelow));
    }

    [Test]
    public void UnmetHungerReturnsHungry()
    {
        BodyReading reading = Clear();
        Add(reading, ReasonKind.Hunger, 0.1f, 0.3f, false);

        Assert.AreEqual(AmbientCues.Hungry, AmbientCue.Select(reading, HurtBelow));
    }

    [Test]
    public void DrainAboveOneWithoutWarmthReturnsCold()
    {
        BodyReading reading = Clear();
        Add(reading, ReasonKind.ColdDrain, 1.4f, 1f, false);

        Assert.AreEqual(AmbientCues.Cold, AmbientCue.Select(reading, HurtBelow));
    }

    [Test]
    public void WarmthHereSilencesTheColdCue()
    {
        BodyReading reading = Clear();
        Add(reading, ReasonKind.ColdDrain, 1.4f, 1f, false);
        Add(reading, ReasonKind.WarmthHere, 2f, 0f, true);

        Assert.AreEqual(AmbientCues.None, AmbientCue.Select(reading, HurtBelow));
    }

    [Test]
    public void HealthBelowTheLineReturnsHurtAndTheLineItselfDoesNot()
    {
        BodyReading reading = Clear();
        reading.Health = 0.34f;
        Assert.AreEqual(AmbientCues.Hurt, AmbientCue.Select(reading, HurtBelow));

        reading.Health = HurtBelow;
        Assert.AreEqual(AmbientCues.None, AmbientCue.Select(reading, HurtBelow));
    }

    [Test]
    public void SeveralDeficitsKeepAStablePriorityOrder()
    {
        BodyReading reading = Clear();
        Add(reading, ReasonKind.Hunger, 0.1f, 0.3f, false);
        Add(reading, ReasonKind.ColdDrain, 1.4f, 1f, false);
        reading.Health = 0.1f;

        AmbientCues cues = AmbientCue.Select(reading, HurtBelow);

        Assert.AreEqual(AmbientCues.Hungry | AmbientCues.Cold | AmbientCues.Hurt, cues);
        Assert.AreEqual("Голод, Холод, Рана", AmbientCue.Text(cues));
        Assert.AreEqual("Голод, Рана", AmbientCue.Text(AmbientCues.Hurt | AmbientCues.Hungry));
        Assert.AreEqual("Холод, Рана", AmbientCue.Text(AmbientCues.Hurt | AmbientCues.Cold));
    }

    [Test]
    public void SingleCuesHaveTheirOwnWord()
    {
        Assert.AreEqual(string.Empty, AmbientCue.Text(AmbientCues.None));
        Assert.AreEqual("Голод", AmbientCue.Text(AmbientCues.Hungry));
        Assert.AreEqual("Холод", AmbientCue.Text(AmbientCues.Cold));
        Assert.AreEqual("Рана", AmbientCue.Text(AmbientCues.Hurt));
    }

    [TestCase(BodyReadStatus.NotReady)]
    [TestCase(BodyReadStatus.Dead)]
    [TestCase(BodyReadStatus.RemoteOwner)]
    public void NoCueWhileTheBodyCannotBeRead(BodyReadStatus status)
    {
        BodyReading reading = Clear();
        Add(reading, ReasonKind.Hunger, 0.1f, 0.3f, false);
        reading.Health = 0f;
        reading.Status = status;

        Assert.AreEqual(AmbientCues.None, AmbientCue.Select(reading, HurtBelow));
    }

    [Test]
    public void SuffixNamesTheReadoutKey()
    {
        Assert.AreEqual("R — показатели тела", AmbientCue.Suffix("R"));
    }
}
