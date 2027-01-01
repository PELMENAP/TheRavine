using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

using TheRavine.EntityControl;

[Category("Balance")]
public class WillPriceTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
    }

    [TearDown]
    public void TearDown()
    {
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    private static StatsComponent Stats(float energy)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        stats.En = energy;
        return stats;
    }

    [Test]
    public void StressRaisesTheForceAndTheForceStaysUnderOne()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(0.7f, CreatureCore.WillForce(0.7f, 0f, in r), 1e-5f);
        Assert.AreEqual(0.7f * (1f + r.WillStressForce * 0.5f), CreatureCore.WillForce(0.7f, 0.5f, in r), 1e-5f);
        Assert.AreEqual(1f, CreatureCore.WillForce(0.95f, 1f, in r));
        Assert.AreEqual(0f, CreatureCore.WillForce(0f, 1f, in r));
    }

    [Test]
    public void TheTableGivesEveryReflexItsForce()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(0.7f, InstinctBits.Slot(in r.WillForce, InstinctBits.Panic), 1e-5f);
        foreach (uint bit in new[] { InstinctBits.Carry, InstinctBits.Sick, InstinctBits.Seek, InstinctBits.Eat })
            Assert.AreEqual(0.4f, InstinctBits.Slot(in r.WillForce, bit), 1e-5f, $"{bit}");
        foreach (uint bit in new[] { InstinctBits.Night, InstinctBits.Leash, InstinctBits.Nursery, InstinctBits.Tether, InstinctBits.Pack })
            Assert.AreEqual(0.25f, InstinctBits.Slot(in r.WillForce, bit), 1e-5f, $"{bit}");
        foreach (uint bit in new[] { InstinctBits.Troph, InstinctBits.Recruit })
            Assert.AreEqual(0.2f, InstinctBits.Slot(in r.WillForce, bit), 1e-5f, $"{bit}");
    }

    [Test]
    public void ThePriceGrowsWithForceAndTime()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var stats = Stats(50f);
        float spent = CreatureCore.PayWill(stats, 0.7f, 2f, in r, out float stress);
        Assert.AreEqual(r.WillEnergyPerSecond * 0.7f * 2f, spent, 1e-4f);
        Assert.AreEqual(50f - spent, stats.En, 1e-4f);
        Assert.AreEqual(r.WillStressPerSecond * 0.7f * 2f, stress, 1e-5f);

        Assert.AreEqual(0f, CreatureCore.PayWill(stats, 0f, 2f, in r, out stress));
        Assert.AreEqual(0f, stress);
    }

    [Test]
    public void AStarvingBodyCannotPayAndThePriceNeverStarvesIt()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.IsFalse(CreatureCore.WillCanPay(r.StarvationThreshold, in r));
        Assert.IsTrue(CreatureCore.WillCanPay(r.StarvationThreshold + 0.01f, in r));

        var starving = Stats(r.StarvationThreshold);
        Assert.AreEqual(0f, CreatureCore.PayWill(starving, 1f, 1f, in r, out float stress));
        Assert.AreEqual(0f, stress);
        Assert.AreEqual(r.StarvationThreshold, starving.En);

        var last = Stats(r.StarvationThreshold + 0.1f);
        CreatureCore.PayWill(last, 1f, 10f, in r, out _);
        Assert.AreEqual(r.StarvationThreshold, last.En, 1e-4f);
    }

    [Test]
    public void ThePriceIsAnOutflowOfTheLedger()
    {
        var flows = new EnergyFlows { Will = 2f };
        Assert.AreEqual(2f, flows.Outflow);
        var sum = new EnergyFlows();
        sum.Add(in flows);
        sum.Add(in flows);
        Assert.AreEqual(4f, sum.Will);
    }

    private static PlayerBody Panicked(in GeneticParameters genes, float hp, out StatsComponent stats)
    {
        stats = Stats(60f);
        var body = new PlayerBody();
        body.Configure(in genes, 100f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        stats.Hp = hp;
        return body;
    }

    [Test]
    public void AnAgentAndAPlayerInOneStatePayOnePrice()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var genes = GeneticParameters.Neutral;
        genes.PanicHp = 0.5f;
        const float dt = 0.5f, effect = 0.4f;

        var body = Panicked(in genes, 20f, out var player);
        body.ReportHazard(new float2(5f, 0f), in r);
        body.StepWill(float2.zero, dt, 0f, effect, in r, out _);
        float paid = body.StepWill(float2.zero, dt, 0f, effect, in r, out float playerStress);
        Assert.IsTrue(body.InPanic);
        Assert.Greater(paid, 0f);

        using var job = new WillJobBench(InstinctRules.Capture(), InstinctGenes.From(in genes));
        job.Input.HpFraction = 0.2f;
        job.Input.HasThreat = 1;
        job.Input.StressEffect = effect;
        job.State = new InstinctState { Latches = InstinctBits.Panic | InstinctBits.Threat, Held = InstinctBits.Panic, Will = 1f, HeldPlan = 1 };
        var output = job.Step(10f);
        var agent = Stats(60f);
        float agentPaid = CreatureCore.PayWill(agent, output.HeldForce, dt, in r, out float agentStress);

        Assert.AreEqual(agentPaid, paid, 1e-4f);
        Assert.AreEqual(agentStress, playerStress, 1e-6f);
        Assert.AreEqual(agent.En, player.En, 1e-4f);
    }

    [Test]
    public void ThePlayerPaysNothingWalkingAwayOrWithoutAThreatOrCalm()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var genes = GeneticParameters.Neutral;
        genes.PanicHp = 0.5f;

        var fleeing = Panicked(in genes, 20f, out _);
        fleeing.ReportHazard(new float2(5f, 0f), in r);
        fleeing.StepWill(float2.zero, 0.5f, 0f, 0f, in r, out _);
        Assert.AreEqual(0f, fleeing.StepWill(new float2(-1f, 0f), 0.5f, 0f, 0f, in r, out _), "moved away");
        Assert.Greater(fleeing.StepWill(new float2(0f, 0f), 0.5f, 0f, 0f, in r, out _), 0f, "came back to it");

        var safe = Panicked(in genes, 20f, out _);
        safe.StepWill(float2.zero, 0.5f, 0f, 0f, in r, out _);
        Assert.AreEqual(0f, safe.StepWill(float2.zero, 0.5f, 0f, 0f, in r, out _), "no threat");

        var calm = Panicked(in genes, 100f, out _);
        calm.ReportHazard(new float2(5f, 0f), in r);
        calm.StepWill(float2.zero, 0.5f, 0f, 0f, in r, out _);
        Assert.AreEqual(0f, calm.StepWill(float2.zero, 0.5f, 0f, 0f, in r, out _), "no panic");
    }

    [Test]
    public void TheLogCarriesTheWillColumns()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            var stats = registry.Add(float2.zero, null, 8).Stats;
            stats.WillContests[InstinctBits.GroupOf(InstinctBits.Panic)] = 5;
            stats.WillHeld[InstinctBits.GroupOf(InstinctBits.Eat)] = 2;
            stats.WillEnergy = 3d;
            stats.WillHeldDeaths = 1;
            stats.WillPanicSurvived = 3;
            stats.WillPanicDied = 1;
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].TrimEnd('\r').Split(',');
            var row = lines[1].TrimEnd('\r').Split(',');
            Assert.AreEqual(header.Length, row.Length);
            Assert.AreEqual("5", row[Array.IndexOf(header, "will_contests_flight")]);
            Assert.AreEqual("0", row[Array.IndexOf(header, "will_contests_food")]);
            Assert.AreEqual("2", row[Array.IndexOf(header, "will_held_food")]);
            Assert.AreEqual(3f, float.Parse(row[Array.IndexOf(header, "will_energy")], System.Globalization.CultureInfo.InvariantCulture), 1e-3f);
            Assert.AreEqual("1", row[Array.IndexOf(header, "will_held_deaths")]);
            Assert.AreEqual(0.75f, float.Parse(row[Array.IndexOf(header, "will_survived_share")], System.Globalization.CultureInfo.InvariantCulture), 1e-3f);
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }
}

// One row of the instinct job with a plan running and a brain that may answer.
public sealed class WillJobBench : IDisposable
{
    private NativeArray<InstinctInput>  _inputs  = new(1, Allocator.Persistent);
    private NativeArray<InstinctGenes>  _genes   = new(1, Allocator.Persistent);
    private NativeArray<InstinctState>  _states  = new(1, Allocator.Persistent);
    private NativeArray<InstinctOutput> _outputs = new(1, Allocator.Persistent);
    private readonly InstinctRules _rules;

    public InstinctInput Input;

    public WillJobBench(in InstinctRules rules, in InstinctGenes genes)
    {
        _rules    = rules;
        _genes[0] = genes;
        Input = new InstinctInput
        {
            HpFraction = 1f, EnergyFraction = 1f, FoodDistance = -1f, ParentDistance = -1f, NestDistance = -1f, PackDistance = -1f,
            Age = 1e6f, Dt = 1f, PlanActive = 1, PlanKind = (byte)PlanKind.Patrol, PlanSerial = 1,
            RunningAction = InstinctBits.NoReflex, Will = 1, CanPay = 1,
        };
    }

    public InstinctState State
    {
        get => _states[0];
        set => _states[0] = value;
    }

    public InstinctOutput Step(float now)
    {
        Input.Now  = now;
        _inputs[0] = Input;
        new InstinctJob { Offset = 0, R = _rules, Inputs = _inputs, Genes = _genes, States = _states, Outputs = _outputs }.Execute(0);
        return _outputs[0];
    }

    public void Answer(uint bit, bool held, float will, int plan, float until)
    {
        var state = _states[0];
        InstinctSystem.Answer(ref state, new InstinctAnswer { Bit = bit, Held = held, Will = will, PlanSerial = plan, Until = until });
        _states[0] = state;
    }

    public void Dispose()
    {
        _inputs.Dispose();
        _genes.Dispose();
        _states.Dispose();
        _outputs.Dispose();
    }
}

[Category("Core")]
public class WillContestTests
{
    private const float Cooldown = 2f;
    private const byte  Move     = (byte)EntityAction.MoveTo;
    private const byte  Escape   = (byte)DirectionKind.Escape;

    private SimulationRules _rules;
    private WillJobBench _job;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        var genes = new InstinctGenes { HungerOn = 0.3f, HungerOff = 0.6f, SatedFill = 0.9f, PanicHp = 0.3f, PanicDanger = 0.5f, CarryFull = 1f, Reinterrupt = 1f, Home = 1e6f };
        _job = new WillJobBench(InstinctRules.Capture(), in genes);
    }

    [TearDown]
    public void TearDown()
    {
        _job.Dispose();
        TestRules.Release(_rules);
    }

    private void Panic()
    {
        _job.Input.HpFraction = 0.1f;
        _job.Input.HasThreat  = 1;
    }

    private void Loaded()
    {
        _job.Input.Carrying     = 1f;
        _job.Input.NestDistance = 50f;
    }

    // The plan the brain gave with its answer.
    private void NewPlan(int serial)
    {
        _job.Input.PlanActive = 1;
        _job.Input.PlanSerial = serial;
    }

    [Test]
    public void ANewReflexAsksTheBrainFirst()
    {
        Panic();
        var o = _job.Step(10f);
        Assert.AreEqual(1, o.Contest);
        Assert.AreEqual(1, o.NeedsDecision);
        Assert.AreEqual(Move, o.Reflex);
        Assert.AreEqual(Escape, o.Direction);
        Assert.AreEqual(InstinctBits.Panic, o.Mask);
        Assert.AreEqual(0.7f, o.Force, 1e-4f);
        Assert.AreEqual(0f, o.HeldForce);
        Assert.AreEqual(0.7f, o.Demand[InstinctBits.GroupOf(InstinctBits.Panic)], 1e-4f);
    }

    [Test]
    public void AnObeyedReflexIsNotAskedAboutAgainUntilTheCooldownEnds()
    {
        Panic();
        _job.Step(10f);
        _job.Answer(InstinctBits.Panic, false, 0f, 1, 10f + Cooldown);

        var o = _job.Step(11f);
        Assert.AreEqual(0, o.Contest);
        Assert.AreEqual(Move, o.Reflex);
        Assert.AreEqual(0, o.NeedsDecision);

        o = _job.Step(12.5f);
        Assert.AreEqual(1, o.Contest);
    }

    [Test]
    public void AHeldReflexLetsThePlanRunAndCosts()
    {
        Panic();
        _job.Step(10f);
        _job.Answer(InstinctBits.Panic, true, 0.9f, 2, 10f + Cooldown);
        NewPlan(2);

        foreach (float now in new[] { 11f, 13f, 20f })
        {
            var o = _job.Step(now);
            Assert.AreEqual(InstinctBits.NoReflex, o.Reflex, $"{now}");
            Assert.AreEqual(0, o.Interrupt, $"{now}");
            Assert.AreEqual(0, o.NeedsDecision, $"{now}");
            Assert.AreEqual(InstinctBits.Panic, o.Held, $"{now}");
            Assert.AreEqual(0.7f, o.HeldForce, 1e-4f, $"{now}");
        }
    }

    [Test]
    public void TheAnswerEndsWithItsPlanAndItsCooldown()
    {
        Panic();
        _job.Step(10f);
        _job.Answer(InstinctBits.Panic, true, 0.9f, 2, 10f + Cooldown);
        NewPlan(3);

        var o = _job.Step(11f);
        Assert.AreEqual(InstinctBits.NoReflex, o.Reflex, "the answer still stands");
        Assert.AreEqual(0.7f, o.HeldForce, 1e-4f);

        o = _job.Step(12.5f);
        Assert.AreEqual(1, o.Contest);
    }

    [Test]
    public void AStrongerReflexBreaksThroughAndAWeakerOneIsHeldToo()
    {
        Loaded();
        var o = _job.Step(10f);
        Assert.AreEqual(1, o.Contest);
        Assert.AreEqual(InstinctBits.Carry, o.Mask);
        _job.Answer(InstinctBits.Carry, true, 0.5f, 2, 10f + Cooldown);
        NewPlan(2);

        _job.Input.Night = 1;
        o = _job.Step(11f);
        Assert.AreEqual(InstinctBits.NoReflex, o.Reflex);
        Assert.AreEqual(InstinctBits.Carry | InstinctBits.Night, o.Held);
        Assert.AreEqual(0.4f, o.HeldForce, 1e-4f);

        Panic();
        o = _job.Step(12f);
        Assert.AreEqual(1, o.Contest);
        Assert.AreEqual(InstinctBits.Panic, o.Mask);
    }

    [Test]
    public void ABodyThatCannotPayObeysAtOnce()
    {
        Panic();
        _job.Step(10f);
        _job.Answer(InstinctBits.Panic, true, 0.9f, 2, 10f + Cooldown);
        NewPlan(2);
        _job.Step(11f);

        _job.Input.CanPay = 0;
        var o = _job.Step(11.5f);
        Assert.AreEqual(Move, o.Reflex);
        Assert.AreEqual(Escape, o.Direction);
        Assert.AreEqual(0, o.Contest);
        Assert.AreEqual(0f, o.HeldForce);
        Assert.AreEqual(0u, _job.State.Held);
    }

    [Test]
    public void AHeldUrgePressesEveryTickWithoutADraw()
    {
        _job.Input.Night = 1;
        _job.Input.NestDistance = 50f;
        _job.Answer(InstinctBits.Night, true, 0.5f, 2, 10f + Cooldown);
        NewPlan(2);
        _job.Input.Dt = 0f;
        for (int i = 0; i < 20; i++)
        {
            var o = _job.Step(10f + i * 0.1f);
            Assert.AreEqual(InstinctBits.Night, o.Held, $"tick {i}");
            Assert.AreEqual(0.25f, o.HeldForce, 1e-4f);
        }
    }

    [Test]
    public void AContestedMealStartsFeedingOnlyWhenObeyed()
    {
        _job.Input.EnergyFraction = 0.1f;
        _job.Input.FoodDistance   = 0f;
        var o = _job.Step(10f);
        Assert.AreEqual(1, o.Contest);
        Assert.AreEqual(InstinctBits.Eat, o.Mask);
        Assert.AreEqual(0u, _job.State.Latches & InstinctBits.Feeding);

        _job.Answer(InstinctBits.Eat, false, 0f, 1, 10f + Cooldown);
        Assert.AreNotEqual(0u, _job.State.Latches & InstinctBits.Feeding);
    }

    // The same bodies step with a brain that may not answer and with fields left at zero, as before the will existed.
    [Test]
    public void WithoutTheWillEveryReflexIsObeyedAndNothingIsAddedToTheOutput()
    {
        _job.Input.Will = 0;
        _job.State = new InstinctState { Held = InstinctBits.Panic, Will = 1f, HeldPlan = 1 };
        Panic();
        for (int i = 0; i < 4; i++)
        {
            var o = _job.Step(10f + i);
            Assert.AreEqual(Move, o.Reflex);
            Assert.AreEqual(Escape, o.Direction);
            Assert.AreEqual(InstinctBits.Panic, o.Mask);
            Assert.AreEqual(0, o.NeedsDecision);
            Assert.AreEqual(0, o.Contest);
            Assert.AreEqual(0f, o.Force);
            Assert.AreEqual(0u, o.Held);
            Assert.AreEqual(0f, o.HeldForce);
            Assert.AreEqual(float4.zero, o.Demand);
        }
    }

    [Test]
    public void OneTickAsksAboutTheReflexThatWouldHaveStarted()
    {
        var random = new Unity.Mathematics.Random(7u);
        for (int i = 0; i < 2000; i++)
        {
            _job.Input = Any(ref random);
            float now = 10f + i;
            _job.State = default;
            _job.Input.Will = 0;
            var obeyed = _job.Step(now);
            _job.State = default;
            _job.Input.Will = 1;
            var asked = _job.Step(now);

            Assert.AreEqual(obeyed.Reflex, asked.Reflex, $"row {i}");
            Assert.AreEqual(obeyed.Direction, asked.Direction, $"row {i}");
            Assert.AreEqual(obeyed.Mask, asked.Mask, $"row {i}");
            Assert.AreEqual(obeyed.Interrupt, asked.Interrupt, $"row {i}");
            Assert.AreEqual(obeyed.Reflex != InstinctBits.NoReflex ? 1 : 0, asked.Contest, $"row {i}");
        }
    }

    private static InstinctInput Any(ref Unity.Mathematics.Random random) => new()
    {
        HpFraction = random.NextFloat(), EnergyFraction = random.NextFloat(), Stomach = random.NextFloat(),
        Carrying = random.NextBool() ? 0f : random.NextFloat(1.2f), LocalDanger = random.NextFloat(), Stress = random.NextFloat(),
        FoodDistance = random.NextFloat(-5f, 10f), ParentDistance = random.NextFloat(-5f, 50f), NestDistance = random.NextFloat(0f, 80f),
        PackDistance = random.NextFloat(-5f, 50f), Age = random.NextBool() ? 0f : 1e6f, Dt = 1f, CanPay = 1, PlanSerial = 1,
        Colonial = Flip(ref random), Sick = Flip(ref random), HungryKin = Flip(ref random), Recruited = Flip(ref random),
        Caste = (byte)random.NextInt(0, 4), AtNest = Flip(ref random), NestFood = Flip(ref random), Night = Flip(ref random),
        HasThreat = Flip(ref random), PlanActive = Flip(ref random), PlanKind = (byte)random.NextInt(0, PlanCatalog.Count),
        RunningAction = InstinctBits.NoReflex,
    };

    private static byte Flip(ref Unity.Mathematics.Random random) => random.NextBool() ? (byte)1 : (byte)0;
}

[Category("Core")]
public class WillLearningTests
{
    private const int   LstmHidden = 32;
    private const float Dt         = 0.05f;
    private const int   WillOutput = SharedHierarchicalBrain.PlanCount + 1 + SharedHierarchicalBrain.WillAux;

    private SimulationRules _rules;
    private SharedHierarchicalBrain _brain;
    private EntityBrainContext _ctx;
    private float[] _input;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
        foreach (string field in new[] { "coordCuriosityWeight", "curiosityRarityWeight" })
            typeof(SimulationRules).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, 0f);
        SimulationRules.Bind(_rules);
        ContextSlabs.Reserve(8);
        _brain = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        _ctx   = _brain.CreateContext();
        _input = new float[InputVectorizer.VectorSize];
        for (int i = 0; i < _input.Length; i++) _input[i] = 0.1f * MathF.Sin(1f + i * 0.37f);
    }

    [TearDown]
    public void TearDown()
    {
        _brain.CompletePending();
        _ctx.Dispose();
        _brain.Dispose();
        ContextSlabs.DisposeAll();
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    private bool Decide(float time, bool asked, out BrainDecision decision)
    {
        _ctx.ReflexAsked = asked;
        _brain.BeginDecisionBatch();
        int slot = _brain.EnqueueDecision(_ctx, _input, time, Dt);
        _brain.RunDecisions();
        _brain.CompletePending();
        return _brain.TryGetDecision(slot, out decision);
    }

    private float[] OutputBiases()
    {
        using var br = new BinaryReader(new MemoryStream(_brain.ToSnapshot().Serialize()));
        br.BaseStream.Position = SharedBrainSnapshot.HeaderSize;
        br.ReadBytes(br.ReadInt32());
        using var cr = new BinaryReader(new MemoryStream(br.ReadBytes(br.ReadInt32())));
        var sizes = new int[cr.ReadInt32()];
        for (int i = 0; i < sizes.Length; i++) sizes[i] = cr.ReadInt32();
        int layers = sizes.Length - 1;
        for (int part = 0; part < 2; part++)
            for (int l = 0; l < layers; l++)
                for (int n = 0; n < sizes[l + 1]; n++) cr.ReadBytes(cr.ReadInt32() * sizeof(float));
        for (int l = 0; l < layers - 1; l++) cr.ReadBytes(cr.ReadInt32() * sizeof(float));
        var biases = new float[cr.ReadInt32()];
        for (int i = 0; i < biases.Length; i++) biases[i] = cr.ReadSingle();
        return biases;
    }

    [Test]
    public void AnUnaskedDecisionHasNoWillAndTeachesNone()
    {
        Assert.IsTrue(Decide(0f, false, out _));
        Assert.AreEqual(0f, _ctx.Will);
        Assert.AreEqual(0f, _ctx.CoordMLP.Decisions.Find(_ctx.CoordDecisionId).AuxNoise[SharedHierarchicalBrain.WillAux]);
    }

    [TestCase(-5f)]
    [TestCase(5f)]
    public void AfterAYieldOnlyTheWillLearns(float outcome)
    {
        Assert.IsTrue(Decide(0f, true, out var decision));
        int ticket = _brain.YieldToReflex(in decision, _ctx);
        Assert.AreEqual(decision.CoordDecisionId, ticket);
        Assert.IsFalse(_ctx.ExecWindow.IsRunning(0.1f));
        Assert.AreEqual(0f, _ctx.GoalEndTime);

        var item = _ctx.CoordMLP.Decisions.Find(ticket);
        Assert.IsTrue(item.ActionForced);
        item.AuxNoise[0] = 0f;
        item.AuxNoise[1] = 0f;
        item.AuxNoise[SharedHierarchicalBrain.WillAux] = 0.5f;

        float[] before = OutputBiases();
        _brain.CompleteTerminal(_ctx, outcome, 0f);
        _brain.BeginDecisionBatch();
        _brain.RunDecisions();
        _brain.ApplyPendingGradients();
        float[] after = OutputBiases();

        for (int p = 0; p < SharedHierarchicalBrain.PlanCount; p++) Assert.AreEqual(before[p], after[p], 1e-6f, $"plan {p}");
        Assert.AreEqual(Math.Sign(outcome), Math.Sign(after[WillOutput] - before[WillOutput]));
    }

    [Test]
    public void ACompletedYieldClosesTheDecisionOfTheCoordinator()
    {
        Assert.IsTrue(Decide(0f, true, out var decision));
        int ticket = _brain.YieldToReflex(in decision, _ctx);
        _brain.CompleteYield(ticket, 1f, _ctx, 1f);
        Assert.AreEqual(0, _ctx.CoordDecisionId);
        Assert.IsTrue(_ctx.CoordMLP.Decisions.Find(ticket).RewardApplied);
        Assert.IsTrue(Decide(2f, false, out _), "the next decision is free to be made");
    }

    // Holding brings the outcome, obeying brings nothing: only the consequence teaches, no term rewards the choice itself.
    [TestCase(1f)]
    [TestCase(-1f)]
    public void TheWillFollowsWhatHoldingBrings(float outcome)
    {
        const float force = 0.3f;
        float before = OutputBiases()[WillOutput];
        float t = 0f;
        for (int i = 0; i < 600; i++)
        {
            t += 1000f;
            if (!Decide(t, true, out var decision)) continue;
            if (_ctx.Will > force) _brain.CompleteDecision(in decision, outcome, _ctx, t + 1f, EntityCommandStatus.Completed);
            else _brain.CompleteYield(_brain.YieldToReflex(in decision, _ctx), 0f, _ctx, t + 1f);
            _ctx.GoalEndTime = 0f;
            _brain.ApplyPendingGradients();
        }
        Assert.AreEqual(Math.Sign(outcome), Math.Sign(OutputBiases()[WillOutput] - before));
    }

    [Test]
    [Category("Performance")]
    public void AWarmContestDoesNotAllocate()
    {
        float t = 0f;
        TestDelegate step = () =>
        {
            t += 1000f;
            if (Decide(t, true, out var decision))
                _brain.CompleteYield(_brain.YieldToReflex(in decision, _ctx), 0.5f, _ctx, t + 1f);
            _brain.ApplyPendingGradients();
        };
        for (int i = 0; i < 40; i++) step();
        AllocationAssert.Zero(step, 20, "YieldToReflex/CompleteYield");
    }
}
