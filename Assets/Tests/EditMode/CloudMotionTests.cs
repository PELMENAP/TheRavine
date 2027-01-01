using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.Base;
using TheRavine.Generator;

[Category("Core")]
public class CloudMotionTests
{
    [Test]
    public void ADayLastsTimeScaleOverSpeedSimulatedSeconds()
    {
        const float speed = 5f;
        const int steps = 1200;
        float dt = DayConstants.TimeScale / speed / steps;
        float phase = 0.25f;
        for (int i = 0; i < steps; i++) phase = DayConstants.NextPhase(phase, dt, speed);
        Assert.AreEqual(0.25f, phase, 1e-4f);
    }

    [Test]
    public void PhaseWrapsAtOne()
    {
        float phase = DayConstants.NextPhase(0.999f, DayConstants.TimeScale * 0.002f, 1f);
        Assert.AreEqual(0.001f, phase, 1e-5f);
    }

    [Test]
    public void ADoubledTimeScaleDoublesThePhaseStep()
    {
        float single = DayConstants.NextPhase(0f, 0.02f, 5f);
        float twice = DayConstants.NextPhase(0f, 0.04f, 5f);
        Assert.AreEqual(single * 2f, twice, 1e-7f);
    }

    [Test]
    public void DayScaleFollowsTheDayRate()
    {
        Assert.AreEqual(1f, WeatherMath.CloudDayScale(0f), 1e-6f);
        Assert.AreEqual(1f, WeatherMath.CloudDayScale(1f / DayConstants.TimeScale), 1e-5f);
        float2 wind = new float2(0.1f, 0.05f);
        float2 slow = WeatherMath.CloudTarget(wind, 40f, 1f / DayConstants.TimeScale);
        float2 fast = WeatherMath.CloudTarget(wind, 40f, 5f / DayConstants.TimeScale);
        Assert.AreEqual(slow.x * 5f, fast.x, 1e-4f);
        Assert.AreEqual(slow.y * 5f, fast.y, 1e-4f);
    }

    [Test]
    public void ACellAndTheCloudOffsetTravelTheSameDistance()
    {
        var motion = new CloudMotion();
        float2 start = new float2(100f, -50f);
        float2 cell = start;
        for (int i = 0; i < 400; i++)
        {
            float2 target = i < 200 ? new float2(5f, 0f) : new float2(-3f, 8f);
            cell += motion.Advance(target, 20f, 0.5f);
        }
        Assert.AreEqual(cell.x - start.x, (float)motion.Offset.x, 1e-2f);
        Assert.AreEqual(cell.y - start.y, (float)motion.Offset.y, 1e-2f);
        Assert.Greater(math.length((float2)motion.Offset), 100f);
    }

    [Test]
    public void TheOffsetIsContinuousAcrossAChangeOfDayRate()
    {
        var motion = new CloudMotion();
        float2 wind = new float2(0.12f, 0f);
        float2 slow = WeatherMath.CloudTarget(wind, 40f, 1f / DayConstants.TimeScale);
        float2 fast = WeatherMath.CloudTarget(wind, 40f, 5f / DayConstants.TimeScale);
        for (int i = 0; i < 100; i++) motion.Advance(slow, 20f, 0.5f);

        for (int i = 0; i < 100; i++)
        {
            double2 extrapolated = motion.At(0.5f);
            motion.Advance(fast, 20f, 0.5f);
            Assert.AreEqual(0d, math.distance(extrapolated, motion.Offset), 1e-4);
        }
        Assert.Greater(motion.Velocity.x, slow.x);
        Assert.LessOrEqual(motion.Velocity.x, fast.x);
    }

    [Test]
    public void ACellBetweenStepsIsExtrapolatedAlongTheSharedVelocity()
    {
        float2 at = WeatherMath.Extrapolate(new float2(10f, 20f), new float2(4f, -2f), 0.25f);
        Assert.AreEqual(11f, at.x, 1e-6f);
        Assert.AreEqual(19.5f, at.y, 1e-6f);
        Assert.AreEqual(new float2(10f, 20f), WeatherMath.Extrapolate(new float2(10f, 20f), new float2(4f, -2f), 0f));
    }

    [Test]
    public void TheLargestStormCellFitsTheWeatherMapWindow()
    {
        var rules = new WeatherRules();
        float largest = rules.radiusMax * rules.rainCloudSize;
        Assert.LessOrEqual(largest * 2f, rules.mapSide * rules.texelSize);
    }
}
