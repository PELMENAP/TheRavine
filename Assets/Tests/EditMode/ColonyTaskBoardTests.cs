using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

[Category("Core")]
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
        var genes = GeneticParameters.Neutral;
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
    public void WarningAndTaskShareServerBudgetAndRejectUntrustedKinds()
    {
        RateBudget budget = default;
        bool Send(byte kind, bool authenticated = true) => PlayerController.AdmitMark(ref budget, authenticated, kind, 10d, 1f, 1f);
        Assert.IsFalse(Send(ColonyMarks.Danger, false));
        Assert.IsTrue(Send((byte)TaskKind.BringFuel));
        Assert.IsTrue(Send(ColonyMarks.Danger));
        for (int i = 0; i < 100; i++) Assert.IsFalse(Send(i % 2 == 0 ? ColonyMarks.Danger : (byte)TaskKind.BringFuel));
        foreach (byte value in new byte[] { 0, (byte)TaskKind.Count, 127, 255 })
        {
            budget = default;
            Assert.IsFalse(Send(value));
        }
    }

    [Test]
    public void DangerUsesTheBodyAndSharesTheTaskCooldownBothWays()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var colony = _registry.Add(float2.zero, null, 8);
        var wild = _registry.Add(new float2(200f, 0f), null, 8, true);
        var body = NewBody(colony);
        float2 at = colony.Nest.Position;
        double now = 100d;
        Assert.IsFalse(new PlayerBody().TryMark(ColonyMarks.Danger, at, null, now, in r));
        Assert.IsFalse(NewBody(null).TryMark(ColonyMarks.Danger, at, null, now, in r));
        Assert.IsFalse(NewBody(wild).TryMark(ColonyMarks.Danger, wild.Nest.Position, null, now, in r));
        Assert.IsFalse(body.TryMark(ColonyMarks.Danger, new float2(float.NaN, 0f), null, now, in r));
        Assert.IsFalse(body.TryMark(ColonyMarks.Danger, new float2(10000f, 0f), null, now, in r));
        Assert.IsFalse(body.TryMark(255, at, null, now, in r));
        Assert.AreEqual(0f, colony.Nest.FieldAt(ColonyChannel.Danger, at));
        Assert.IsTrue(body.TryMark(ColonyMarks.Danger, at, null, now, in r));
        float first = colony.Nest.FieldAt(ColonyChannel.Danger, at);
        Assert.Greater(first, 0f);
        Assert.AreEqual(0, colony.Tasks.Count);
        Assert.IsFalse(body.TryPostTask(TaskKind.BringFuel, at, null, now, in r));
        Assert.IsFalse(body.TryMark(ColonyMarks.Danger, at, null, now, in r));
        Assert.AreEqual(first, colony.Nest.FieldAt(ColonyChannel.Danger, at));
        now += r.TaskPostCooldown;
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFuel, at, null, now, in r));
        Assert.IsFalse(body.TryMark(ColonyMarks.Danger, at, null, now, in r));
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

        Assert.IsTrue(ColonyTaskBoard.TryPost(agentColony, TaskKind.BringFuel, agentAt, null, ref agentNext, 100d, in r));
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFuel, bodyAt, null, 100d, in r));
        Assert.AreEqual(agentColony.Tasks.Count, bodyColony.Tasks.Count);
        Assert.AreEqual(agentColony.Tasks.At(0).Budget, bodyColony.Tasks.At(0).Budget);
        Assert.AreEqual(agentColony.Tasks.At(0).Expires, bodyColony.Tasks.At(0).Expires);
        Assert.AreEqual(agentColony.Tasks.At(0).Kind, bodyColony.Tasks.At(0).Kind);
        Assert.AreEqual(agentColony.Tasks.At(0).Position - agentColony.Nest.Position, bodyColony.Tasks.At(0).Position - bodyColony.Nest.Position);

        Assert.IsFalse(ColonyTaskBoard.TryPost(agentColony, TaskKind.BringFood, agentAt, null, ref agentNext, 100d + r.TaskPostCooldown * 0.5f, in r));
        Assert.IsFalse(body.TryPostTask(TaskKind.BringFood, bodyAt, null, 100d + r.TaskPostCooldown * 0.5f, in r));
        Assert.IsTrue(ColonyTaskBoard.TryPost(agentColony, TaskKind.BringFood, agentAt, null, ref agentNext, 100d + r.TaskPostCooldown, in r));
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFood, bodyAt, null, 100d + r.TaskPostCooldown, in r));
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

        Assert.IsFalse(ColonyTaskBoard.TryPost(null, TaskKind.BringFuel, inside, null, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(wild, TaskKind.BringFuel, wild.Nest.Position, null, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(civil, TaskKind.None, inside, null, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(civil, TaskKind.Count, inside, null, ref next, 1d, in r));
        Assert.IsFalse(ColonyTaskBoard.TryPost(civil, TaskKind.BringFuel, outside, null, ref next, 1d, in r));
        Assert.AreEqual(0d, next, "a refused post does not start the cooldown");
        Assert.AreEqual(0, civil.Tasks.Count);
        Assert.AreEqual(0, wild.Tasks.Count);

        var noColony = NewBody(null);
        Assert.IsFalse(noColony.TryPostTask(TaskKind.BringFuel, inside, null, 1d, in r));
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

    private static WarmthField Field(float2 at, float heat)
    {
        var field = new WarmthField(2f, 64);
        field.Add(field.Index(at), heat);
        return field;
    }

    private static void Satisfy(ColonyState colony)
    {
        colony.Nest.Storage = SimulationRules.Frame.NestStorageNorm;
    }

    private static void AssertSameBoard(ColonyState a, ColonyState b)
    {
        Assert.AreEqual(a.Tasks.Count, b.Tasks.Count);
        for (int i = 0; i < a.Tasks.Count; i++)
        {
            Assert.AreEqual(a.Tasks.At(i).Kind, b.Tasks.At(i).Kind);
            Assert.AreEqual(a.Tasks.At(i).Budget, b.Tasks.At(i).Budget);
            Assert.AreEqual(a.Tasks.At(i).Expires, b.Tasks.At(i).Expires);
            Assert.AreEqual(a.Tasks.At(i).Position - a.Nest.Position, b.Tasks.At(i).Position - b.Nest.Position);
        }
    }

    [Test]
    public void NeedIsZeroForASatisfiedKindAndForNone()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(0f, ColonyTaskBoard.Need(TaskKind.None, 0f, 0f, in r));
        Assert.AreEqual(0f, ColonyTaskBoard.Need(TaskKind.Count, 0f, 0f, in r));
        Assert.AreEqual(0f, ColonyTaskBoard.Need(TaskKind.BringFuel, r.TaskWarmthLow * 2f, 0f, in r));
        Assert.AreEqual(1f, ColonyTaskBoard.Need(TaskKind.BringFuel, 0f, 1f, in r));
        Assert.AreEqual(0f, ColonyTaskBoard.Need(TaskKind.BringFood, 0f, r.TaskStorageLow * 2f, in r));
        Assert.AreEqual(1f, ColonyTaskBoard.Need(TaskKind.BringFood, 99f, 0f, in r));
    }

    [Test]
    public void SatisfiedNeedIsRefusedForAgentAndPlayerByTheSameFunction()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var agentColony = _registry.Add(new float2(0f, 0f), null, 8);
        var bodyColony = _registry.Add(new float2(5000f, 0f), null, 8);
        Satisfy(agentColony);
        Satisfy(bodyColony);
        float2 agentAt = agentColony.Nest.Position + new float2(1f, 1f);
        float2 bodyAt = bodyColony.Nest.Position + new float2(1f, 1f);
        var agentField = Field(agentAt, r.TaskWarmthLow * 2f);
        var bodyField = Field(bodyAt, r.TaskWarmthLow * 2f);
        var body = NewBody(bodyColony);
        double agentNext = 0d;

        Assert.AreEqual(TaskKind.None, ColonyTaskBoard.NeedKindAt(agentColony, agentField, agentAt, in r));
        foreach (TaskKind kind in new[] { TaskKind.BringFuel, TaskKind.BringFood })
        {
            Assert.IsFalse(ColonyTaskBoard.TryPost(agentColony, kind, agentAt, agentField, ref agentNext, 100d, in r), kind.ToString());
            Assert.IsFalse(body.TryPostTask(kind, bodyAt, bodyField, 100d, in r), kind.ToString());
        }
        Assert.AreEqual(0d, agentNext, "a refused post does not start the cooldown");
        Assert.AreEqual(0, agentColony.Tasks.Count);
        Assert.AreEqual(0, bodyColony.Tasks.Count);
    }

    [Test]
    public void UnmetNeedIsAcceptedForAgentAndPlayerWithTheSameBoardState()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var agentColony = _registry.Add(new float2(0f, 0f), null, 8);
        var bodyColony = _registry.Add(new float2(5000f, 0f), null, 8);
        float2 agentAt = agentColony.Nest.Position + new float2(1f, 1f);
        float2 bodyAt = bodyColony.Nest.Position + new float2(1f, 1f);
        var agentField = Field(agentAt, 0f);
        var bodyField = Field(bodyAt, 0f);
        var body = NewBody(bodyColony);
        double agentNext = 0d;

        var kind = ColonyTaskBoard.NeedKindAt(agentColony, agentField, agentAt, in r);
        Assert.AreEqual(TaskKind.BringFuel, kind);
        Assert.IsTrue(ColonyTaskBoard.TryPost(agentColony, kind, agentAt, agentField, ref agentNext, 100d, in r));
        Assert.IsTrue(body.TryPostTask(kind, bodyAt, bodyField, 100d, in r));
        AssertSameBoard(agentColony, bodyColony);
    }

    [Test]
    public void OnlyTheKindWithANeedIsAccepted()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var colony = _registry.Add(new float2(0f, 0f), null, 8);
        float2 at = colony.Nest.Position + new float2(1f, 1f);
        var warm = Field(at, r.TaskWarmthLow * 2f);
        var body = NewBody(colony);

        Assert.IsFalse(body.TryPostTask(TaskKind.BringFuel, at, warm, 100d, in r), "the hearth is warm");
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFood, at, warm, 100d, in r), "the stores are empty; the refusal started no cooldown");
        Assert.AreEqual(1, colony.Tasks.Count);
        Assert.AreEqual(TaskKind.BringFood, colony.Tasks.At(0).Kind);
    }

    [Test]
    public void AMergeKeepsTheSpentBudgetAndExtendsTheExpiry()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var board = new ColonyTaskBoard(4);
        float2 at = new float2(10f, 10f);

        board.Post(TaskKind.BringFuel, at, 0d, in r);
        Assert.AreEqual(r.TaskReward, board.Complete(TaskKind.BringFuel, at, 1d, in r));
        float spent = board.At(0).Budget;
        Assert.Less(spent, r.TaskBudget);

        board.Post(TaskKind.BringFuel, at, 50d, in r);
        Assert.AreEqual(1, board.Count);
        Assert.AreEqual(spent, board.At(0).Budget, "a merge never restores what was spent");
        Assert.AreEqual(50d + r.TaskExpirySeconds, board.At(0).Expires, 1e-6);
    }

    [Test]
    public void ARepostAfterTheBudgetIsSpentEqualsAFreshPost()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var board = new ColonyTaskBoard(4);
        float2 at = new float2(10f, 10f);

        board.Post(TaskKind.BringFuel, at, 0d, in r);
        while (board.Count > 0) board.Complete(TaskKind.BringFuel, at, 1d, in r);
        Assert.AreEqual(0, board.Count, "a spent task is removed");

        board.Post(TaskKind.BringFuel, at, 60d, in r);
        var fresh = new ColonyTaskBoard(4);
        fresh.Post(TaskKind.BringFuel, at, 60d, in r);
        Assert.AreEqual(1, board.Count);
        Assert.AreEqual(fresh.At(0).Budget, board.At(0).Budget);
        Assert.AreEqual(fresh.At(0).Expires, board.At(0).Expires);
        Assert.AreEqual(r.TaskBudget, board.At(0).Budget);
    }

    [Test]
    [Category("Performance")]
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
