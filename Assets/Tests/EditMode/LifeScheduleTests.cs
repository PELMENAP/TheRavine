using NUnit.Framework;
using TheRavine.EntitySystem.Critters;

[Category("Core")]
public class LifeScheduleTests
{
    private struct Run
    {
        public int EcologyTicks, CritterTicks, SharedFrames;
        public float CritterSeconds;
    }

    private static Run Simulate(bool staggered, float seconds, float fps)
    {
        const float ecologyInterval = 0.5f, critterInterval = 0.25f;
        var run = new Run();
        float lastEcology = 0f, lastCritter = 0f;
        int frames = (int)(seconds * fps);
        for (int f = 1; f <= frames; f++)
        {
            float now = f / fps;
            ColonyFood.Plan(now, lastEcology, ecologyInterval, now - lastCritter, critterInterval, out bool ecology, out bool critters);
            if (!staggered) critters = CritterSystem.TickDue(now - lastCritter, critterInterval);

            if (ecology && critters) run.SharedFrames++;
            if (ecology)
            {
                lastEcology = now;
                run.EcologyTicks++;
            }
            if (critters)
            {
                run.CritterSeconds += now - lastCritter;
                lastCritter = now;
                run.CritterTicks++;
            }
        }
        return run;
    }

    [Test]
    public void NoFrameCarriesBothTicksOverTenSecondsAt30Fps()
    {
        Assert.AreEqual(0, Simulate(true, 10f, 30f).SharedFrames);
        Assert.Greater(Simulate(false, 10f, 30f).SharedFrames, 0, "the unstaggered run does share frames");
    }

    [Test]
    public void StaggeringKeepsTheCritterTickCountAndSimulatedTime()
    {
        foreach (float fps in new[] { 30f, 60f, 144f })
        {
            var plain = Simulate(false, 10f, fps);
            var staggered = Simulate(true, 10f, fps);
            Assert.AreEqual(plain.EcologyTicks, staggered.EcologyTicks, $"ecology ticks at {fps} fps");
            Assert.LessOrEqual(System.Math.Abs(plain.CritterTicks - staggered.CritterTicks), 1, $"critter ticks at {fps} fps");
            Assert.LessOrEqual(System.Math.Abs(plain.CritterSeconds - staggered.CritterSeconds), 0.25f + 1f / fps + 1e-3f, $"critter seconds at {fps} fps");
        }
    }

    [Test]
    public void EcologyFrameIsDueByTheIntervalOnly()
    {
        Assert.IsFalse(ColonyFood.EcologyDue(0.49f, 0f, 0.5f));
        Assert.IsTrue(ColonyFood.EcologyDue(0.5f, 0f, 0.5f));
        ColonyFood.Plan(0.5f, 0f, 0.5f, 0.5f, 0.25f, out bool ecology, out bool critters);
        Assert.IsTrue(ecology);
        Assert.IsFalse(critters, "a due critter tick waits for the next frame");
        ColonyFood.Plan(0.55f, 0.5f, 0.5f, 0.55f, 0.25f, out ecology, out critters);
        Assert.IsFalse(ecology);
        Assert.IsTrue(critters, "it runs with dt from its own last tick");
    }
}
