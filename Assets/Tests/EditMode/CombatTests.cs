using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

[Category("Core")]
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
        Assert.IsFalse(clicks.Release(0d, 0.25f, aim, out _, out _));
        Assert.IsFalse(clicks.TryTake(0.1d, out _, out _));
        Assert.IsTrue(clicks.TryTake(0.3d, out float2 taken, out _));
        Assert.AreEqual(aim, taken);
        Assert.IsFalse(clicks.TryTake(0.4d, out _, out _));

        Assert.IsFalse(clicks.Release(1d, 0.25f, aim, out _, out _));
        Assert.IsTrue(clicks.Release(1.2d, 0.25f, aim, out FightAct act, out _));
        Assert.AreEqual(FightAct.Lunge, act);
        Assert.IsFalse(clicks.TryTake(2d, out _, out _));
    }

    [Test]
    public void AHeldPressStrikesAtItsReleaseWithItsTime()
    {
        var clicks = new StrikeClicks();
        clicks.Press(1d);
        Assert.AreEqual(0.5f, clicks.HeldAt(1.5d), 1e-4f);
        Assert.IsTrue(clicks.Release(1.7d, 0.25f, new float2(0f, 1f), out FightAct act, out float held));
        Assert.AreEqual(FightAct.Strike, act);
        Assert.AreEqual(0.7f, held, 1e-4f);
        Assert.IsFalse(clicks.TryTake(3d, out _, out _));
    }

    [Test]
    public void TheSecondPressIsHeldAsALungeAndTheFirstWaitsForIt()
    {
        var clicks = new StrikeClicks();
        var aim = new float2(0f, 1f);
        clicks.Press(0d);
        Assert.IsFalse(clicks.Release(0.1d, 0.25f, aim, out _, out _));
        clicks.Press(0.2d);
        Assert.IsTrue(clicks.IsSecond);
        Assert.IsFalse(clicks.TryTake(0.8d, out _, out _));
        Assert.IsTrue(clicks.Release(0.9d, 0.25f, aim, out FightAct act, out float held));
        Assert.AreEqual(FightAct.Lunge, act);
        Assert.AreEqual(0.7f, held, 1e-4f);
    }

    [Test]
    public void ATurnOfTheViewDropsTheHoldButNotTheClickBeforeIt()
    {
        var clicks = new StrikeClicks();
        clicks.Press(0d);
        clicks.Drop();
        Assert.IsFalse(clicks.TryTake(1d, out _, out _));

        clicks.Press(2d);
        clicks.Release(2.1d, 0.25f, new float2(0f, 1f), out _, out _);
        clicks.Press(2.2d);
        clicks.Drop();
        Assert.IsTrue(clicks.TryTake(2.5d, out _, out _));
    }

    [Test]
    public void ABlowLetGoTooEarlyFallsWhenTheBodyIsReady()
    {
        var aim = new float2(0f, 1f);
        var blow = new WaitingBlow();
        blow.Set(100d, FightAct.Strike, aim, 0.6f, null);
        Assert.IsTrue(blow.TryTake(100d));
        Assert.IsFalse(blow.TryTake(100d));

        blow.Ready(100d, 2f);
        blow.Set(100.5d, FightAct.Lunge, aim, 0.3f, null);
        Assert.IsFalse(blow.TryTake(101.9d));
        Assert.AreEqual(0.1d, blow.Left(101.9d), 1e-6d);
        Assert.IsTrue(blow.TryTake(102d));
        Assert.AreEqual(FightAct.Lunge, blow.Act);
        Assert.AreEqual(0.3f, blow.Held);

        Assert.IsTrue(blow.Return(102d, 0.2f));
        Assert.IsFalse(blow.TryTake(102.1d));
        Assert.IsTrue(blow.TryTake(102.25d));

        blow.Set(103d, FightAct.Strike, aim, 0f, null);
        Assert.IsFalse(blow.TryTake(103d + WaitingBlow.Patience + 0.1d));
        Assert.IsFalse(blow.Return(104d, 1f));

        blow.Set(105d, FightAct.Strike, aim, 0f, null);
        blow.Clear();
        Assert.IsFalse(blow.TryTake(105d));
    }

    [Test]
    public void AClickOnACreatureAboveTheGroundIsNearItsMiddle()
    {
        // A camera behind the player, a creature between them: the ground under the pointer is beyond the player.
        var camera = new float3(0f, 20f, -20f);
        var middle = new float3(0f, 4f, -3f);
        float3 ray = math.normalizesafe(middle - camera);
        Assert.AreEqual(0f, PlayerFight.OffRay(camera, ray, middle), 1e-3f);
        float3 ground = camera + ray * (camera.y / -ray.y);
        Assert.Greater(ground.z, 0f);
        Assert.Greater(PlayerFight.OffRay(camera, ray, middle + new float3(5f, 0f, 0f)), 3f);
    }

    [Test]
    public void EveryCurveHasOnePeakAwayFromBothEnds()
    {
        for (int k = 0; k < 4; k++)
        {
            ChargeCurve curve = _rules.ChargeOf((k & 1) != 0, (k & 2) != 0);
            Assert.AreEqual(1f, curve.Share(curve.peak), 1e-4f, curve.shape.ToString());
            Assert.Less(curve.Share(0f), 0.5f, curve.shape.ToString());
            Assert.Less(curve.Share(1f), 0.5f, curve.shape.ToString());
            for (int i = 0; i <= 200; i++)
            {
                float x = i / 200f;
                float share = curve.Share(x);
                Assert.GreaterOrEqual(share, 0f);
                if (math.abs(x - curve.peak) > 0.01f) Assert.Less(share, 1f, curve.shape + " at " + x);
            }
            Assert.IsFalse(float.IsNaN(curve.ShareAfter(float.NaN)));
        }
    }

    [Test]
    public void TheHoldMakesABlowWeakerOrStronger()
    {
        ChargeCurve curve = _rules.ChargeOf(false, false);
        float quick = CombatLaw.ChargeMul(0f, false, false, _rules);
        float best = CombatLaw.ChargeMul(curve.seconds * curve.peak, false, false, _rules);
        float late = CombatLaw.ChargeMul(curve.seconds * 5f, false, false, _rules);
        Assert.AreEqual(_rules.ChargeMinMul, quick, 1e-3f);
        Assert.AreEqual(_rules.ChargeMaxMul, best, 1e-3f);
        Assert.Less(late, best);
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
