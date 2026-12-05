using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

public class ColonyTaskBoardTests
{
    private SimulationRules _rules;
    private ColonyRegistry _registry;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
        _registry = new ColonyRegistry();
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private static PlayerBody NewBody(ColonyState colony)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var mortality = new MortalityComponent(stats);
        var body = new PlayerBody();
        var genes = GeneticParameters.Default;
        body.Configure(in genes, 0f, 0u, stats, mortality, null, SimulationRules.Active);
        body.SetColony(colony);
        return body;
    }

    [Test]
    public void PostMergePickCompleteBudgetAndExpiry()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var board = new ColonyTaskBoard(4);
        float2 a = new float2(10f, 10f);
        float2 farAway = new float2(100f, 10f);

        board.Post(TaskKind.BringFuel, a, 0d, in r);
        Assert.AreEqual(1, board.Count);
        board.Post(TaskKind.BringFuel, a + new float2(r.TaskMergeRadius * 0.5f, 0f), 5d, in r);
        Assert.AreEqual(1, board.Count, "a mark inside the merge radius refreshes the task");
        Assert.AreEqual(5d + r.TaskExpirySeconds, board.At(0).Expires, 1e-6);
        Assert.AreEqual(r.TaskBudget, board.At(0).Budget);
        board.Post(TaskKind.BringFood, a, 5d, in r);
        Assert.AreEqual(2, board.Count, "another kind never merges");
        board.Post(TaskKind.BringFuel, farAway, 5d, in r);
        Assert.AreEqual(3, board.Count);

        Assert.IsTrue(board.TryPickNearest(new float2(90f, 10f), 6d, out int nearest));
        Assert.AreEqual(farAway.x, board.At(nearest).Position.x);
        Assert.IsTrue(board.TryPickNearest(float2.zero, 6d, out nearest));
        Assert.AreEqual(a.x, board.At(nearest).Position.x);

        Assert.AreEqual(0f, board.Complete(TaskKind.BringFood, farAway, 6d, in r), "no food task near");
        Assert.AreEqual(0f, board.Complete(TaskKind.BringFuel, a + new float2(r.TaskRadius + 1f, 0f), 6d, in r), "outside the task radius");
        int tasks = board.Count;
        int completions = 0;
        float reward = 0f;
        while (board.Count == tasks)
        {
            float paid = board.Complete(TaskKind.BringFuel, a, 6d, in r);
            Assert.AreEqual(r.TaskReward, paid);
            reward += paid;
            completions++;
            Assert.LessOrEqual(completions, (int)math.ceil(r.TaskBudget), "the budget is finite");
        }
        Assert.AreEqual((int)math.ceil(r.TaskBudget), completions);
        Assert.AreEqual(completions * r.TaskReward, reward, 1e-5f);
        Assert.AreEqual(tasks - 1, board.Count, "an exhausted task is removed");

        Assert.IsFalse(board.TryPickNearest(float2.zero, 5d + r.TaskExpirySeconds, out _), "expired tasks are never picked");
        Assert.AreEqual(0f, board.Complete(TaskKind.BringFuel, farAway, 5d + r.TaskExpirySeconds, in r), "and never paid");
        board.Sweep(5d + r.TaskExpirySeconds);
        Assert.AreEqual(0, board.Count);
    }

    [Test]
    public void FullBoardReplacesTheTaskThatExpiresFirst()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var board = new ColonyTaskBoard(2);
        board.Post(TaskKind.BringFuel, new float2(0f, 0f), 0d, in r);
        board.Post(TaskKind.BringFuel, new float2(50f, 0f), 10d, in r);
        board.Post(TaskKind.BringFood, new float2(100f, 0f), 20d, in r);
        Assert.AreEqual(2, board.Count);
        for (int i = 0; i < board.Count; i++) Assert.AreNotEqual(0f, board.At(i).Position.x, "the oldest mark made room");
    }

    [Test]
    public void PostingHelperIsOneRuleForAgentAndBodyWithTheSameCooldown()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var agentColony = _registry.Add(new float2(0f, 0f), null, 8);
        var bodyColony = _registry.Add(new float2(5000f, 0f), null, 8);
        float2 agentAt = agentColony.Nest.Position + new float2(1f, 1f);
        float2 bodyAt = bodyColony.Nest.Position + new float2(1f, 1f);
        var body = NewBody(bodyColony);
        double agentNext = 0d;

        Assert.IsTrue(ColonyTaskBoard.TryPost(agentColony, TaskKind.BringFuel, agentAt, ref agentNext, 100d, in r));
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFuel, bodyAt, 100d, in r));
        Assert.AreEqual(agentColony.Tasks.Count, bodyColony.Tasks.Count);
        Assert.AreEqual(agentColony.Tasks.At(0).Budget, bodyColony.Tasks.At(0).Budget);
        Assert.AreEqual(agentColony.Tasks.At(0).Expires, bodyColony.Tasks.At(0).Expires);
        Assert.AreEqual(agentColony.Tasks.At(0).Kind, bodyColony.Tasks.At(0).Kind);
        Assert.AreEqual(agentColony.Tasks.At(0).Position - agentColony.Nest.Position, bodyColony.Tasks.At(0).Position - bodyColony.Nest.Position);

        Assert.IsFalse(ColonyTaskBoard.TryPost(agentColony, TaskKind.BringFood, agentAt, ref agentNext, 100d + r.TaskPostCooldown * 0.5f, in r));
        Assert.IsFalse(body.TryPostTask(TaskKind.BringFood, bodyAt, 100d + r.TaskPostCooldown * 0.5f, in r));
        Assert.IsTrue(ColonyTaskBoard.TryPost(agentColony, TaskKind.BringFood, agentAt, ref agentNext, 100d + r.TaskPostCooldown, in r));
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFood, bodyAt, 100d + r.TaskPostCooldown, in r));
        Assert.AreEqual(2, agentColony.Tasks.Count);
        Assert.AreEqual(2, bodyColony.Tasks.Count);
    }

    [Test]
    public void RefusedPostsChangeNothing()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var civil = _registry.Add(new float2(0f, 0f), null, 8);
        var wild = _registry.Add(new float2(5000f, 0f), null, 8, true);
        double next = 0d;
        float2 inside = civil.Nest.Position;
        float2 outside = inside + new float2(civil.Nest.Radius * 5f, 0f);

        Assert.IsFalse(ColonyTaskBoard.TryPost(null, TaskKind.BringFuel, inside, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(wild, TaskKind.BringFuel, wild.Nest.Position, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(civil, TaskKind.None, inside, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(civil, TaskKind.Count, inside, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(civil, TaskKind.BringFuel, outside, ref next, 1d, in r));
        Assert.AreEqual(0d, next, "a refused post does not start the cooldown");
        Assert.AreEqual(0, civil.Tasks.Count);
        Assert.AreEqual(0, wild.Tasks.Count);

        var noColony = NewBody(null);
        Assert.IsFalse(noColony.TryPostTask(TaskKind.BringFuel, inside, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.IsKind(0));
        Assert.IsFalse(ColonyTaskBoard.IsKind((byte)TaskKind.Count));
        Assert.IsTrue(ColonyTaskBoard.IsKind((byte)TaskKind.BringFood));
    }

    [Test]
    public void NeedKindReadsTheColdestOrEmptiestNeed()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(TaskKind.None, ColonyTaskBoard.NeedKind(r.TaskWarmthLow * 2f, 1f, in r));
        Assert.AreEqual(TaskKind.BringFuel, ColonyTaskBoard.NeedKind(0f, 1f, in r));
        Assert.AreEqual(TaskKind.BringFood, ColonyTaskBoard.NeedKind(r.TaskWarmthLow * 2f, 0f, in r));
        Assert.AreEqual(TaskKind.BringFuel, ColonyTaskBoard.NeedKind(0f, 0f, in r), "a tie goes to the fuel");
    }

    [Test]
    public void BoardOperationsAllocateNothing()
    {
        var board = new ColonyTaskBoard(8);
        float2 at = new float2(3f, 4f);
        double now = 0d;
        AllocationAssert.Zero(() =>
        {
            ref readonly var r = ref SimulationRules.Frame;
            now += 1d;
            board.Post(TaskKind.BringFuel, at, now, in r);
            board.Post(TaskKind.BringFood, at + new float2(40f, 0f), now, in r);
            board.TryPickNearest(at, now, out _);
            board.Complete(TaskKind.BringFuel, at, now, in r);
            ColonyTaskBoard.NeedKind(1f, 0.5f, in r);
            board.Sweep(now);
        }, 128, "ColonyTaskBoard");
    }
}
