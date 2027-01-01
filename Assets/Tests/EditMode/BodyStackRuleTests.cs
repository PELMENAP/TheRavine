using NUnit.Framework;
using TheRavine.EntityControl;

[Category("Balance")]
public class BodyStackRuleTests
{
    private BodyStackSettings _settings;
    private BodyStackState _state;

    [SetUp]
    public void SetUp()
    {
        _settings = BodyStackSettings.Default;
        _state = default;
    }

    private static BodyReading Reading(float health, float energy)
    {
        var reading = new BodyReading { Status = BodyReadStatus.Ok, Health = health, Energy = energy };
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

    private BodyStackOutput Eval(BodyReading reading, double now) => BodyStackRule.Evaluate(reading, ref _state, now, in _settings);

    [Test]
    public void FullBodyAtRestShowsNothing()
    {
        for (int i = 0; i < 40; i++) Assert.IsTrue(Eval(Reading(1f, 1f), i * 0.25).IsEmpty);
    }

    [Test]
    public void HealthBelowThresholdAppearsWithItsNumber()
    {
        Eval(Reading(1f, 1f), 0.0);

        BodyStackOutput output = Eval(Reading(0.6f, 1f), 0.25);

        Assert.IsTrue(output.Has(BodyStackRow.Health));
        Assert.IsFalse(output.Has(BodyStackRow.Energy));
        Assert.IsFalse(output.Has(BodyStackRow.Thermal));
        Assert.AreEqual(0.6f, output.Health, 1e-5f);
    }

    [Test]
    public void LowHealthStaysVisibleWhileItStaysLow()
    {
        Eval(Reading(0.6f, 1f), 0.0);

        for (int i = 1; i <= 80; i++) Assert.IsTrue(Eval(Reading(0.6f, 1f), i * 0.25).Has(BodyStackRow.Health));
    }

    [Test]
    public void EnergyVanishesHoldSecondsAfterItIsBackAboveTheThreshold()
    {
        Eval(Reading(1f, 0.5f), 0.0);
        Assert.IsTrue(Eval(Reading(1f, 0.5f), 0.5).Has(BodyStackRow.Energy));

        Assert.IsTrue(Eval(Reading(1f, 1f), 1.0).Has(BodyStackRow.Energy));
        Assert.IsTrue(Eval(Reading(1f, 1f), 2.4).Has(BodyStackRow.Energy));
        Assert.IsTrue(Eval(Reading(1f, 1f), 2.6).IsEmpty);
        Assert.IsTrue(Eval(Reading(1f, 1f), 30.0).IsEmpty);
    }

    [Test]
    public void ValueOnTheThresholdDoesNotFlicker()
    {
        Eval(Reading(1f, 1f), 0.0);
        Assert.IsTrue(Eval(Reading(0.94f, 1f), 0.25).Has(BodyStackRow.Health));

        for (int i = 2; i < 60; i++)
        {
            float health = i % 2 == 0 ? 0.951f : 0.949f;
            Assert.IsTrue(Eval(Reading(health, 1f), i * 0.25).Has(BodyStackRow.Health), "tick " + i);
        }
    }

    [Test]
    public void HysteresisReleasesOnlyAboveThresholdPlusMargin()
    {
        Eval(Reading(0.94f, 1f), 0.0);
        Eval(Reading(0.96f, 1f), 10.0);

        Assert.IsTrue(Eval(Reading(0.96f, 1f), 20.0).Has(BodyStackRow.Health));
        Assert.IsTrue(Eval(Reading(0.99f, 1f), 30.0).Has(BodyStackRow.Health));
        Assert.IsTrue(Eval(Reading(0.99f, 1f), 40.0).IsEmpty);
    }

    [Test]
    public void StartingAboveTheThresholdButInsideTheMarginShowsNothing()
    {
        for (int i = 0; i < 20; i++) Assert.IsTrue(Eval(Reading(0.96f, 1f), i * 0.25).IsEmpty);
    }

    [Test]
    public void ChangeWithoutCrossingAThresholdShowsThenHolds()
    {
        Eval(Reading(1f, 1f), 0.0);

        Assert.IsTrue(Eval(Reading(1f, 0.95f), 1.0).Has(BodyStackRow.Energy));
        Assert.IsTrue(Eval(Reading(1f, 0.95f), 2.4).Has(BodyStackRow.Energy));
        Assert.IsTrue(Eval(Reading(1f, 0.95f), 2.6).IsEmpty);
    }

    [Test]
    public void SlowDriftAccumulatesIntoAChange()
    {
        Eval(Reading(1f, 1f), 0.0);

        Assert.IsTrue(Eval(Reading(1f, 0.996f), 0.25).IsEmpty);
        Assert.IsTrue(Eval(Reading(1f, 0.992f), 0.5).IsEmpty);
        Assert.IsTrue(Eval(Reading(1f, 0.988f), 0.75).Has(BodyStackRow.Energy));
    }

    [Test]
    public void HealthChangeWithoutCrossingAThresholdAlsoHolds()
    {
        Eval(Reading(1f, 1f), 0.0);

        Assert.IsTrue(Eval(Reading(0.97f, 1f), 1.0).Has(BodyStackRow.Health));
        Assert.IsTrue(Eval(Reading(0.97f, 1f), 2.4).Has(BodyStackRow.Health));
        Assert.IsTrue(Eval(Reading(0.97f, 1f), 2.6).IsEmpty);
    }

    [Test]
    public void NotOkStatusReturnsAnEmptySetAndForgetsTheState()
    {
        Eval(Reading(0.4f, 0.4f), 0.0);

        foreach (BodyReadStatus status in new[] { BodyReadStatus.NotReady, BodyReadStatus.RemoteOwner, BodyReadStatus.Dead })
        {
            BodyReading reading = Reading(0.4f, 0.4f);
            reading.Status = status;
            Assert.IsTrue(Eval(reading, 1.0).IsEmpty, status.ToString());
        }
        Assert.IsTrue(BodyStackRule.Evaluate(null, ref _state, 1.0, in _settings).IsEmpty);
        Assert.IsTrue(Eval(Reading(1f, 1f), 2.0).IsEmpty);
    }

    [Test]
    public void ThermalAppearsExactlyWhenTheColdCueDoes()
    {
        bool[] flags = { false, true };
        foreach (bool drainMet in flags)
        foreach (bool warm in flags)
        foreach (bool hungerMet in flags)
        {
            BodyReading reading = Reading(1f, 1f);
            Add(reading, ReasonKind.ColdDrain, drainMet ? 1f : 1.4f, 1f, drainMet);
            Add(reading, ReasonKind.WarmthHere, warm ? 2f : 0f, 0f, warm);
            Add(reading, ReasonKind.Hunger, hungerMet ? 0.8f : 0.1f, 0.3f, hungerMet);
            _state = default;

            BodyStackOutput output = Eval(reading, 0.0);

            bool cold = (AmbientCue.Select(reading, 0.35f) & AmbientCues.Cold) != 0;
            Assert.AreEqual(cold, output.Has(BodyStackRow.Thermal), $"drainMet {drainMet} warm {warm} hungerMet {hungerMet}");
        }
    }

    [Test]
    public void ThermalNumberIsTheColdDrainRowAndTheLineIsClamped()
    {
        BodyReading reading = Reading(1f, 1f);
        Add(reading, ReasonKind.ColdDrain, 1.5f, 1f, false);

        BodyStackOutput output = Eval(reading, 0.0);

        Assert.AreEqual(1.5f, output.Thermal, 1e-5f);
        Assert.AreEqual(0.5f, output.ThermalLine, 1e-5f);

        Add(reading, ReasonKind.ColdDrain, 40f, 1f, false);
        Assert.AreEqual(1f, Eval(reading, 0.25).ThermalLine, 1e-5f);
    }

    [Test]
    public void ThermalVanishesTheMomentTheColdCueDoes()
    {
        BodyReading cold = Reading(1f, 1f);
        Add(cold, ReasonKind.ColdDrain, 1.4f, 1f, false);
        Assert.IsTrue(Eval(cold, 0.0).Has(BodyStackRow.Thermal));

        Assert.IsTrue(Eval(Reading(1f, 1f), 0.25).IsEmpty);
    }

    [Test]
    public void NonFiniteVitalsAreTreatedAsZero()
    {
        BodyStackOutput output = Eval(Reading(float.NaN, float.PositiveInfinity), 0.0);

        Assert.IsTrue(output.Has(BodyStackRow.Health));
        Assert.IsTrue(output.Has(BodyStackRow.Energy));
        Assert.AreEqual(0f, output.Health);
        Assert.AreEqual(0f, output.Energy);
    }

    [Test]
    public void StaminaScalarVanishesAtRestAndHoldsAfterChange()
    {
        BodyScalarState scalar = default;
        for (int i = 0; i < 10; i++)
            Assert.IsFalse(BodyStackRule.EvaluateScalar(1f, _settings.StaminaBelow, ref scalar, i * 0.1, in _settings, out _));

        Assert.IsTrue(BodyStackRule.EvaluateScalar(0.75f, _settings.StaminaBelow, ref scalar, 1.0, in _settings, out float value));
        Assert.AreEqual(0.75f, value, 1e-5f);
        Assert.IsTrue(BodyStackRule.EvaluateScalar(1f, _settings.StaminaBelow, ref scalar, 2.0, in _settings, out _));
        Assert.IsFalse(BodyStackRule.EvaluateScalar(1f, _settings.StaminaBelow, ref scalar, 4.0, in _settings, out _));
    }
}
