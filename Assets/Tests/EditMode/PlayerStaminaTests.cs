using NUnit.Framework;

using TheRavine.EntityControl;

[Category("Core")]
public class PlayerStaminaTests
{
    private const float Dt = 0.02f;

    private sealed class Store : IEnergyStore
    {
        public float En { get; set; } = 100f;
        public float MaxEnergy => 100f;
    }

    private static PlayerStamina Make(out EnergyComponent energy)
    {
        energy = new EnergyComponent(new Store());
        return new PlayerStamina(energy, 1f, 0.3f, 0.2f, 0.15f, 1f, 0.2f);
    }

    [Test]
    public void AHeldSprintRunsOnEveryStepUntilTheStaminaIsSpent()
    {
        var stamina = Make(out var energy);
        for (int i = 0; i < 50; i++) Assert.IsTrue(stamina.Step(Dt, true, true), $"step {i}");
        Assert.Less(stamina.Ratio, 1f);
        Assert.Less(energy.Energy.CurrentValue, 100f, "the sprint costs energy");
    }

    [Test]
    public void ASpentBodyWaitsForTheRecoveryDelayBeforeItSprintsAgain()
    {
        var stamina = Make(out _);
        int guard = 0;
        while (stamina.Step(Dt, true, true)) Assert.Less(++guard, 10000);
        Assert.AreEqual(0f, stamina.Ratio);

        for (int i = 0; i < 40; i++) Assert.IsFalse(stamina.Step(Dt, true, true), "still inside the delay");
        for (int i = 0; i < 100; i++) stamina.Step(Dt, false, true);
        Assert.Greater(stamina.Ratio, 0f);
        Assert.IsTrue(stamina.Step(Dt, true, true));
    }
}
