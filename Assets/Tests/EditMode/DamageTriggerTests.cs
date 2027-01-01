using NUnit.Framework;
using TheRavine.EntityControl;

[Category("Core")]
public class DamageTriggerTests
{
    private const float Epsilon = 0.5f;
    private const float Cooldown = 0.6f;

    [Test]
    public void FirstSampleOnlySetsTheBaseline()
    {
        var trigger = new DamageTrigger();
        Assert.IsFalse(trigger.Observe(50f, 0.0, Epsilon, Cooldown));
        Assert.IsTrue(trigger.Observe(40f, 0.1, Epsilon, Cooldown));
    }

    [Test]
    public void DropWithinEpsilonIsIgnored()
    {
        var trigger = new DamageTrigger();
        trigger.Observe(50f, 0.0, Epsilon, Cooldown);
        Assert.IsFalse(trigger.Observe(49.7f, 1.0, Epsilon, Cooldown));
    }

    [Test]
    public void SlowBurnAddsUpUntilItPassesEpsilon()
    {
        var trigger = new DamageTrigger();
        trigger.Observe(50f, 0.0, Epsilon, Cooldown);
        int fired = 0;
        float health = 50f;
        for (int i = 1; i <= 100; i++)
        {
            health -= 0.1f;
            if (trigger.Observe(health, i * 0.02, Epsilon, Cooldown)) fired++;
        }
        Assert.GreaterOrEqual(fired, 1);
        Assert.LessOrEqual(fired, 4);
    }

    [Test]
    public void CooldownLimitsContinuousDamage()
    {
        var trigger = new DamageTrigger();
        trigger.Observe(100f, 0.0, Epsilon, Cooldown);
        Assert.IsTrue(trigger.Observe(90f, 1.0, Epsilon, Cooldown));
        Assert.IsFalse(trigger.Observe(80f, 1.2, Epsilon, Cooldown));
        Assert.IsFalse(trigger.Observe(70f, 1.5, Epsilon, Cooldown));
        Assert.IsTrue(trigger.Observe(60f, 1.7, Epsilon, Cooldown));
    }

    [Test]
    public void HealingRaisesTheBaselineWithoutFiring()
    {
        var trigger = new DamageTrigger();
        trigger.Observe(50f, 0.0, Epsilon, Cooldown);
        Assert.IsFalse(trigger.Observe(80f, 1.0, Epsilon, Cooldown));
        Assert.IsFalse(trigger.Observe(79.8f, 2.0, Epsilon, Cooldown));
        Assert.IsTrue(trigger.Observe(70f, 3.0, Epsilon, Cooldown));
    }

    [Test]
    public void NonFiniteHealthIsIgnored()
    {
        var trigger = new DamageTrigger();
        trigger.Observe(50f, 0.0, Epsilon, Cooldown);
        Assert.IsFalse(trigger.Observe(float.NaN, 1.0, Epsilon, Cooldown));
        Assert.IsTrue(trigger.Observe(40f, 2.0, Epsilon, Cooldown));
    }
}
