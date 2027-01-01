using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.EntitySystem.Critters;

[Category("Core")]
public class LifeDeferredTests
{
    private SimulationRules _rules;
    private CritterParams _p;
    private CritterTestEnvironment _env;
    private EnergyLedger _ledger;
    private CritterSystem _system;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _p.FoundersPerChunk = 6;
        _p.ReseedRate = 0.2f;
        _p.ReseedMaxPerChunk = 30;
        _env = new CritterTestEnvironment { Food = 2000f };
        _ledger = new EnergyLedger();
        _system = new CritterSystem(_env, _ledger, _rules.CritterSpecies, _p.Capacity, 4) { Deferred = true };
    }

    [TearDown]
    public void TearDown()
    {
        _system?.Dispose();
        TestRules.Release(_rules);
    }

    private void Sample() => _ledger.Sample(0f, 0f, _env.Food, _env.Corpses, _env.Soil, 0f, 0f, _system.EnergyStock);

    [Test]
    public void StepOnlySchedulesAndCompletePendingClosesTheTick()
    {
        _system.Step(0.25f, in _p);
        int ticks = _system.TickCount;
        _system.Step(0.25f, in _p);
        Assert.IsTrue(_system.IsPending, "the chain of the second tick is still open");
        Assert.AreEqual(ticks + 1, _system.TickCount, "the first tick was closed by the second Step");

        _system.CompletePending();
        Assert.IsFalse(_system.IsPending);
        Assert.AreEqual(ticks + 2, _system.TickCount);
        _system.CompletePending();
        Assert.AreEqual(ticks + 2, _system.TickCount, "a second call books nothing");
    }

    [Test]
    public void LedgerIdentityHoldsAfterEveryCompletedTickOver50DeferredTicks()
    {
        _system.Step(0.25f, in _p);
        _system.CompletePending();
        Sample();

        for (int tick = 0; tick < 50; tick++)
        {
            _env.Food += 20f;
            _ledger.Flows.FoodSpawn += 20f;
            _system.Step(0.25f, in _p);
            _system.CompletePending();
            Sample();

            float tolerance = 0.05f + 1e-5f * _ledger.Stock;
            Assert.LessOrEqual(math.abs(_ledger.Residual), tolerance, $"energy residual at tick {tick}");
            Assert.LessOrEqual(math.abs(_ledger.SoilResidual), tolerance, $"soil residual at tick {tick}");
        }
    }

    [Test]
    public void SkippedCompletionDoesNotBookATickTwiceOrDropIt()
    {
        _system.Step(0.25f, in _p);
        _system.CompletePending();
        Sample();

        for (int tick = 0; tick < 20; tick++)
        {
            _env.Food += 20f;
            _ledger.Flows.FoodSpawn += 20f;
            _system.Step(0.25f, in _p);
        }
        _system.CompletePending();
        Sample();
        Assert.LessOrEqual(math.abs(_ledger.Residual), 0.05f + 1e-5f * _ledger.Stock);
    }

    [Test]
    public void StrikeBetweenTwoTicksSeesACompletedStore()
    {
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _env.Food = 0f;
        var at = new float2(30f, 30f);
        CritterLifecycleTests.AddCritter(_system, 0, at, 20f);
        _system.Step(0.25f, in _p);
        Assert.IsTrue(_system.IsPending);

        bool hit = _system.TryStrike(at, 100f, 1000f, 0f, in _p, out float energy);
        Assert.IsFalse(_system.IsPending, "the strike closed the tick first");
        Assert.IsTrue(hit);
        Assert.Greater(energy, 0f);
        Assert.Less(energy, 20f, "the energy is the one after the tick's metabolism");
    }

    [Test]
    public void FindNearestClosesThePendingTickAndDisposeBooksIt()
    {
        CritterLifecycleTests.AddCritter(_system, 0, new float2(30f, 30f), 20f);
        _system.Step(0.25f, in _p);
        Assert.IsTrue(_system.TryFindNearest(new float2(30f, 30f), 50f, out _, out _, out _));
        Assert.IsFalse(_system.IsPending);

        _system.Step(0.25f, in _p);
        Assert.IsTrue(_system.IsPending);
        int ticks = _system.TickCount;
        _system.Dispose();
        Assert.AreEqual(ticks + 1, _system.TickCount, "Dispose closed the open tick");
        _system = null;
    }

    [TestCase(false)]
    [TestCase(true)]
    [Category("Performance")]
    public void DeferredTickAllocatesNothingAndClosesOncePerStep(bool levers)
    {
        if (levers)
        {
            _p.FoodSearchTicks = 2;
            _p.ThinkTicks = 2;
            _p.TreadSample = 4;
            _p.FarTicks = 4;
            _p.FarDistance = 100f;
        }
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.MaxPopulation = 12000;
        _system.Dispose();
        _env = new CritterTestEnvironment { Food = 1e6f };
        _system = new CritterSystem(_env, _ledger, _rules.CritterSpecies, 16384, 4) { Deferred = true };
        if (levers) _system.Observers = new FixedObservers(new float2(1000f, 1000f));
        var rng = new Unity.Mathematics.Random(7);
        for (int i = 0; i < 10000; i++)
            CritterLifecycleTests.AddCritter(_system, i % 3, rng.NextFloat2(new float2(2f), new float2(120f)), 25f);

        var local = _p;
        int ticks = _system.TickCount;
        _system.Step(0.25f, in local);
        _system.CompletePending();
        Assert.AreEqual(ticks + 1, _system.TickCount);

        AllocationAssert.Zero(() =>
        {
            _system.Step(0.25f, in local);
            _system.CompletePending();
        }, 100, "deferred CritterSystem tick with 10 000 critters");
    }
}
