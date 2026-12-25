using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

public class CombatTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static StatsComponent NewStats(float energy)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        stats.En = energy;
        return stats;
    }

    [Test]
    public void WithoutAStanceABlowPassesWhole()
    {
        var stance = new CombatStance();
        BlowResult blow = stance.Meet(30f, 0d, 0f, in SimulationRules.Frame);
        Assert.AreEqual(BlowOutcome.Hit, blow.Outcome);
        Assert.AreEqual(30f, blow.Damage, 1e-4f);
        Assert.AreEqual(1f, blow.Factor, 1e-4f);
    }

    [Test]
    public void AGuardHalvesEveryBlowOfItsTimeAndThenFalls()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var stats = NewStats(100f);
        var stance = new CombatStance();
        Assert.IsTrue(stance.TryRaise(Stance.Guard, stats, 10d, in r, out float cost));
        Assert.AreEqual(100f - cost, stats.En, 1e-3f);
        for (int i = 0; i < 2; i++)
        {
            BlowResult blow = stance.Meet(30f, 10.1d, 0f, in r);
            Assert.AreEqual(BlowOutcome.Blocked, blow.Outcome);
            Assert.AreEqual(15f, blow.Damage, 1e-3f);
        }
        Assert.AreEqual(BlowOutcome.Hit, stance.Meet(30f, 10d + r.GuardSeconds, 0f, in r).Outcome);
    }

    [Test]
    public void ADodgeIsSpentOnOneBlowAndCanFail()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var lucky = new CombatStance();
        Assert.IsTrue(lucky.TryRaise(Stance.Dodge, NewStats(100f), 0d, in r, out _));
        BlowResult dodged = lucky.Meet(30f, 0.1d, 0f, in r);
        Assert.AreEqual(BlowOutcome.Dodged, dodged.Outcome);
        Assert.AreEqual(0f, dodged.Damage);
        Assert.AreEqual(BlowOutcome.Hit, lucky.Meet(30f, 0.1d, 0f, in r).Outcome);

        var caught = new CombatStance();
        Assert.IsTrue(caught.TryRaise(Stance.Dodge, NewStats(100f), 0d, in r, out _));
        BlowResult worse = caught.Meet(30f, 0.1d, 1f, in r);
        Assert.AreEqual(BlowOutcome.Caught, worse.Outcome);
        Assert.AreEqual(45f, worse.Damage, 1e-3f);
    }

    [Test]
    public void AStanceNeedsEnergyAndAPauseAndFallsWithAStrike()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var stance = new CombatStance();
        Assert.IsFalse(stance.TryRaise(Stance.Guard, NewStats(0f), 0d, in r, out _));

        var stats = NewStats(100f);
        Assert.IsTrue(stance.TryRaise(Stance.Guard, stats, 0d, in r, out _));
        Assert.IsFalse(stance.TryRaise(Stance.Dodge, stats, r.StanceCooldown * 0.5d, in r, out _));

        stance.Commit(r.StanceCooldown + 1d);
        Assert.AreEqual(Stance.None, stance.UpAt(0d));
        Assert.IsFalse(stance.TryRaise(Stance.Guard, stats, r.StanceCooldown + 0.5d, in r, out _));
        Assert.IsTrue(stance.TryRaise(Stance.Guard, stats, r.StanceCooldown + 1d, in r, out _));
    }

    [Test]
    public void TheTargetIsTakenByDirectionAndDistance()
    {
        float cos = PlayerFight.ArcCos(120f);
        var ahead = new float2(1f, 0f);
        Assert.Less(PlayerFight.Score(float2.zero, ahead, new float2(-3f, 0f), 10f, cos), 0f);
        Assert.Less(PlayerFight.Score(float2.zero, ahead, new float2(11f, 0f), 10f, cos), 0f);
        float near = PlayerFight.Score(float2.zero, ahead, new float2(3f, 0f), 10f, cos);
        float aside = PlayerFight.Score(float2.zero, ahead, new float2(3f, 3f), 10f, cos);
        float far = PlayerFight.Score(float2.zero, ahead, new float2(8f, 0f), 10f, cos);
        Assert.GreaterOrEqual(near, 0f);
        Assert.Less(near, aside);
        Assert.Less(aside, far);
    }

    [Test]
    public void OneClickStrikesAfterTheWindowAndTwoLungeAtOnce()
    {
        var clicks = new StrikeClicks();
        var aim = new float2(0f, 1f);
        Assert.IsFalse(clicks.Click(0d, 0.25f, aim));
        Assert.IsFalse(clicks.TryTake(0.1d, out _));
        Assert.IsTrue(clicks.TryTake(0.3d, out float2 taken));
        Assert.AreEqual(aim, taken);
        Assert.IsFalse(clicks.TryTake(0.4d, out _));

        Assert.IsFalse(clicks.Click(1d, 0.25f, aim));
        Assert.IsTrue(clicks.Click(1.2d, 0.25f, aim));
        Assert.IsFalse(clicks.TryTake(2d, out _));
    }

    [Test]
    public void ADashStrikesHarderAndAlliesAdd()
    {
        float plain = CombatLaw.Damage(30f, 1f, 1f, false, 1f, 0, _rules);
        Assert.AreEqual(30f, plain, 1e-3f);
        Assert.AreEqual(30f * _rules.DashStrikeMul, CombatLaw.Damage(30f, 1f, 1f, true, 1f, 0, _rules), 1e-3f);
        Assert.Greater(CombatLaw.Damage(30f, 1f, 1f, false, 1f, 2, _rules), plain);
    }
}
