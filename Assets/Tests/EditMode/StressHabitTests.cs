using System.IO;
using NUnit.Framework;
using Unity.Collections;

[Category("Core")]
public class StressHabitTests
{
    private const int Seeds = 400;

    private NativeArray<InstinctInput>  _inputs;
    private NativeArray<InstinctGenes>  _genes;
    private NativeArray<InstinctState>  _states;
    private NativeArray<InstinctOutput> _outputs;
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
        _inputs  = new NativeArray<InstinctInput>(1, Allocator.Persistent);
        _genes   = new NativeArray<InstinctGenes>(1, Allocator.Persistent);
        _states  = new NativeArray<InstinctState>(1, Allocator.Persistent);
        _outputs = new NativeArray<InstinctOutput>(1, Allocator.Persistent);
        _genes[0] = new InstinctGenes { CarryFull = 1f, SatedFill = 0.5f, Home = 1f };
    }

    [TearDown]
    public void TearDown()
    {
        _inputs.Dispose();
        _genes.Dispose();
        _states.Dispose();
        _outputs.Dispose();
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    private int NightHomeReflexes(float habitMul, float effect)
    {
        var rules = new InstinctRules
        {
            EatRange = 1f, CarryFull = 1f, JuvenileTime = 1f, NightHomeRate = 0.1f, StressHabitMul = habitMul,
        };
        int fired = 0;
        for (int s = 0; s < Seeds; s++)
        {
            _states[0] = default;
            _inputs[0] = new InstinctInput
            {
                HpFraction = 1f, EnergyFraction = 1f, Stomach = 1f, FoodDistance = -1f, ParentDistance = -1f, NestDistance = 20f,
                PackDistance = -1f, Age = 100f, Now = 10f + s, Dt = 1f, Night = 1, StressEffect = effect,
                RunningAction = InstinctBits.NoReflex,
            };
            new InstinctJob { Offset = 0, R = rules, Inputs = _inputs, Genes = _genes, States = _states, Outputs = _outputs }.Execute(0);
            if ((_outputs[0].Mask & InstinctBits.Night) != 0) fired++;
        }
        return fired;
    }

    [Test]
    public void HabitMulIsNeutralWithoutStressOrRule()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(0f, r.StressHabitMul);
        Assert.AreEqual(1f, CreatureCore.StressHabitMul(1f, in r));
        Assert.AreEqual(1f, CreatureCore.StressHabitMul(0f, 1f));
        Assert.AreEqual(2f, CreatureCore.StressHabitMul(1f, 1f));
    }

    [Test]
    public void StressEffectRaisesUrgeReflexesAndZeroEffectChangesNothing()
    {
        int baseline = NightHomeReflexes(0f, 0f);
        Assert.Greater(baseline, 0, "без привычки рефлекс срабатывает");
        Assert.AreEqual(baseline, NightHomeReflexes(1f, 0f), "StressEffect 0 ничего не меняет");
        Assert.AreEqual(baseline, NightHomeReflexes(0f, 1f), "stressHabitMul 0 ничего не меняет");
        int shifted = NightHomeReflexes(1f, 1f);
        Assert.GreaterOrEqual(shifted, baseline);
        Assert.Greater(shifted, baseline, "при rate x2 срабатываний заметно больше");
    }

    private static string[] SampleRows(out string[] header)
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            registry.Add(new Unity.Mathematics.float2(0f, 0f), null, 8);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();
            var lines = writer.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries);
            header = lines[0].TrimEnd('\r').Split(',');
            return lines;
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }

    [Test]
    public void LogRowSplitsInstinctShareByStressAtCommandStart()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            var colony = registry.Add(new Unity.Mathematics.float2(0f, 0f), null, 8);
            colony.Stats.RecordCommandStress(true, CommandSource.Instinct);
            colony.Stats.RecordCommandStress(true, CommandSource.Brain);
            colony.Stats.RecordCommandStress(true, CommandSource.Plan);
            colony.Stats.RecordCommandStress(true, CommandSource.Instinct);
            colony.Stats.RecordCommandStress(false, CommandSource.Brain);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].TrimEnd('\r').Split(',');
            var row = lines[1].TrimEnd('\r').Split(',');
            Assert.AreEqual(header.Length, row.Length);
            Assert.AreEqual("0.5", row[System.Array.IndexOf(header, "instinct_share_stressed")]);
            Assert.AreEqual("0", row[System.Array.IndexOf(header, "instinct_share_calm")]);
            Assert.AreEqual(System.Array.IndexOf(header, "neurons_recycled") + 1, System.Array.IndexOf(header, "instinct_share_stressed"));
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }

    [Test]
    public void SharesAreEmptyWhenNoCommandOfTheGroupStarted()
    {
        var lines = SampleRows(out var header);
        var row = lines[1].TrimEnd('\r').Split(',');
        Assert.AreEqual(header.Length, row.Length);
        Assert.AreEqual("", row[System.Array.IndexOf(header, "instinct_share_stressed")]);
        Assert.AreEqual("", row[System.Array.IndexOf(header, "instinct_share_calm")]);
    }
}
