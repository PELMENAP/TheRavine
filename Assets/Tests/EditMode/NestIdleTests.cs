using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class NestIdleTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static void Tick(NestState nest, float dt)
    {
        nest.BeginTick(dt);
        nest.EndTick(dt, 0);
    }

    [Test]
    public void ActiveFieldDecaysByTheChannelTimeConstant()
    {
        var nest = new NestState(float2.zero);
        try
        {
            float tau = _rules.ColonyChannelTau((int)ColonyChannel.Food);
            nest.Mark(ColonyChannel.Food, float2.zero, 4f);

            Tick(nest, 10f);

            Assert.AreEqual(4f * math.exp(-10f / tau), nest.FieldAt(ColonyChannel.Food, float2.zero), 1e-3f);
        }
        finally { nest.Dispose(); }
    }

    [Test]
    public void SettledFieldIsClearedAndNoFoodPeakRemains()
    {
        var nest = new NestState(float2.zero);
        try
        {
            nest.Mark(ColonyChannel.Trail, float2.zero, 5f);
            nest.Mark(ColonyChannel.Food, float2.zero, 1f);
            for (int i = 0; i < 80; i++) Tick(nest, 100f);

            Assert.AreEqual(0f, nest.FieldAt(ColonyChannel.Trail, float2.zero));
            Assert.AreEqual(0f, nest.FieldAt(ColonyChannel.Food, float2.zero));
            Assert.IsFalse(nest.HasFoodPeak);
        }
        finally { nest.Dispose(); }
    }

    [Test]
    public void AMarkWakesASettledNestAndDecayResumes()
    {
        var nest = new NestState(float2.zero);
        try
        {
            nest.Mark(ColonyChannel.Trail, float2.zero, 5f);
            for (int i = 0; i < 80; i++) Tick(nest, 100f);
            Assert.AreEqual(0f, nest.FieldAt(ColonyChannel.Trail, float2.zero));

            nest.Mark(ColonyChannel.Trail, float2.zero, 3f);
            Assert.AreEqual(3f, nest.FieldAt(ColonyChannel.Trail, float2.zero), 1e-5f);

            Tick(nest, 10f);
            float expected = 3f * math.exp(-10f / _rules.ColonyChannelTau((int)ColonyChannel.Trail));
            Assert.AreEqual(expected, nest.FieldAt(ColonyChannel.Trail, float2.zero), 1e-3f);
        }
        finally { nest.Dispose(); }
    }

    [Test]
    public void FoodPeakSurvivesWhileTheFieldIsActive()
    {
        var nest = new NestState(float2.zero);
        try
        {
            nest.Mark(ColonyChannel.Food, new float2(8f, 8f), 5f);

            Tick(nest, 1f);

            Assert.IsTrue(nest.HasFoodPeak);
        }
        finally { nest.Dispose(); }
    }

    [Test]
    [Category("Performance")]
    public void IdleNestTickAllocatesNothing()
    {
        var nest = new NestState(float2.zero);
        try
        {
            AllocationAssert.Zero(() => Tick(nest, 0.1f), 32, "NestState idle tick");
        }
        finally { nest.Dispose(); }
    }
}
