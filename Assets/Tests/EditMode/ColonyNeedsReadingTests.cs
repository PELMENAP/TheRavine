using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

// One reading for every member: the agent's decision and the player body's view take their values from ColonyNeedsReading.Fill.
[Category("Core")]
public class ColonyNeedsReadingTests : BuildingWorldFixture
{
    private readonly float2 _at = new(26f, 22f);

    [SetUp]
    public void SetUp() => Build();

    [TearDown]
    public void TearDown()
    {
        _agent = null;
        Release();
    }

    private static object Get(EntityModel model, string field) => typeof(EntityModel).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model);

    private EntityModel _agent;

    private EntityModel Agent()
    {
        if (_agent != null) return _agent;
        _agent = new EntityModel { ManagerIndex = 0 };
        Colony.AddMember(_agent);
        return _agent;
    }

    private void Decide(EntityModel model, float2 at)
        => typeof(EntityModel).GetMethod("ComputeTask", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(model, new object[] { Colony, at, SimulationRules.Frame });

    private ColonyNeedsReading Needs(EntityModel model) => (ColonyNeedsReading)Get(model, "_needs");

    private void PostTask(TaskKind kind, float2 at, double now) => Colony.Tasks.Post(kind, at, now, in SimulationRules.Frame);

    // The agent's task values and the BuildNeed slot as they were computed before the reading existed.
    private (float distance, TaskKind kind, float budget, float buildNeed) Legacy(float2 self, double now)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float distance = -1f, budget = 0f;
        TaskKind kind = TaskKind.None;
        if (Colony.Tasks.TryPickNearest(self, now, out int i))
        {
            ref readonly var task = ref Colony.Tasks.At(i);
            distance = math.length(task.Position - self);
            kind = task.Kind;
            budget = math.saturate(task.Budget / math.max(r.TaskBudget, 1e-3f));
        }

        float need = 0f;
        var board = Colony.Sites;
        if (r.BuildingsEnabled && board != null)
            need = board.TryNearestNeeding(self, now, BuildingWorks.StaleAfter(in r), out _) || board.Active < r.BuildSitesPerColony ? 1f : 0f;
        return (distance, kind, budget, need);
    }

    // The vectorizer output for one task and build state; the other slots are held still.
    private static float[] Vectorize(float distance, TaskKind kind, float budget, float buildNeed, float held)
    {
        var frame = new VectorizerFrame
        {
            Health = 100f,
            Energy = 100f,
            TaskProximity = distance >= 0f ? 1f - math.saturate(distance / 20f) : 0f,
            TaskReward = budget,
            TaskKind = (float)kind / (float)(int)TaskKind.Count,
            BuildNeed = buildNeed,
            HeldMaterial = held,
        };
        var vectorizer = new InputVectorizer(100f, 100f);
        return (float[])vectorizer.Vectorize(in frame, new double[InputVectorizer.ActionCount], default).Clone();
    }

    private void AssertAgentMatchesLegacy(float2 at, string state)
    {
        double now = SimulationClock.TimeD;
        EntityModel model = Agent();
        Decide(model, at);
        var legacy = Legacy(at, now);

        Assert.AreEqual(legacy.distance, (float)Get(model, "_taskDistance"), 1e-5f, state + " task distance");
        Assert.AreEqual(legacy.kind, (TaskKind)Get(model, "_taskKind"), state + " task kind");
        Assert.AreEqual(legacy.budget, (float)Get(model, "_taskBudget"), 1e-5f, state + " task budget");
        Assert.AreEqual(legacy.buildNeed, Needs(model).WantsBuild ? 1f : 0f, state + " BuildNeed");

        float[] before = Vectorize(legacy.distance, legacy.kind, legacy.budget, legacy.buildNeed, 0f);
        float[] after = Vectorize((float)Get(model, "_taskDistance"), (TaskKind)Get(model, "_taskKind"), (float)Get(model, "_taskBudget"),
            Needs(model).WantsBuild ? 1f : 0f, model.HasBuildingMaterial ? 1f : 0f);
        CollectionAssert.AreEqual(before, after, state + " vectorizer output");
    }

    [Test]
    public void TheAgentTaskValuesAndBuildNeedAreWhatTheyWereBeforeTheReading()
    {
        double now = SimulationClock.TimeD;
        AssertAgentMatchesLegacy(_at, "empty board, a site slot is free");

        PostTask(TaskKind.BringFuel, _at + new float2(8f, 3f), now);
        PostTask(TaskKind.BringFood, _at + new float2(-30f, 0f), now);
        AssertAgentMatchesLegacy(_at, "two tasks");

        BuildSite site = StartFlat(WalledGenes());
        AssertAgentMatchesLegacy(_at, "a site wants cells");

        SetRule("buildSitesPerColony", 1);
        for (int i = 0; i < site.Plan.CellCount; i++) site.MarkStanding(i, now);
        AssertAgentMatchesLegacy(_at, "every slot taken, nothing to do");

        SetRule("buildingsEnabled", false);
        AssertAgentMatchesLegacy(_at, "buildings off");
    }

    [Test]
    public void AnAgentAndAPlayerBodyReadTheSameBoardAtTheSamePlace()
    {
        double now = SimulationClock.TimeD;
        PostTask(TaskKind.BringFuel, _at + new float2(8f, 3f), now);
        StartFlat(WalledGenes());
        EntityModel agent = Agent();
        Decide(agent, _at);

        ColonyNeedsReading.Fill(Colony, _at, false, now, in SimulationRules.Frame, true, out ColonyNeedsReading body);
        ColonyNeedsReading a = Needs(agent);

        Assert.IsTrue(a.HasTask && body.HasTask);
        Assert.AreEqual(a.TaskKind, body.TaskKind);
        Assert.AreEqual(a.TaskPosition, body.TaskPosition);
        Assert.AreEqual(a.TaskDistance, body.TaskDistance, 1e-6f);
        Assert.AreEqual(a.TaskBudget, body.TaskBudget, 1e-6f);
        Assert.AreEqual(a.TaskSecondsLeft, body.TaskSecondsLeft, 1e-4f);
        Assert.IsTrue(a.HasSite && body.HasSite);
        Assert.AreEqual(a.SitePosition, body.SitePosition);
        Assert.AreEqual(a.SiteDistance, body.SiteDistance, 1e-6f);
        Assert.AreEqual(a.SiteMissing, body.SiteMissing);
        Assert.AreEqual(a.SiteEnclosure, body.SiteEnclosure, 1e-6f);
        Assert.AreEqual(a.Origin, body.Origin);
        Assert.IsFalse(a.HasTarget, "the agent's decision skips the target scan");
        Assert.IsTrue(body.HasTarget);
    }

    [Test]
    public void TheTargetIsTheNextMissingCellOfTheNearestSite()
    {
        BuildSite site = StartFlat(WalledGenes());
        Assert.IsTrue(site.TryNextMissing(out int next));
        long cell = site.CellPos(next);

        ColonyNeedsReading.Fill(Colony, _at, true, SimulationClock.TimeD, in SimulationRules.Frame, true, out ColonyNeedsReading reading);

        Assert.IsTrue(reading.HasSite && reading.HasTarget && reading.MaterialHeld);
        Assert.AreEqual(TheRavine.Extensions.Position2Int.GetX(cell), reading.SiteTarget.x);
        Assert.AreEqual(TheRavine.Extensions.Position2Int.GetY(cell), reading.SiteTarget.y);
        Assert.AreEqual(site.Missing, reading.SiteMissing);
    }

    [Test]
    public void AWildColonyOrNoColonyGivesAnEmptyReading()
    {
        PostTask(TaskKind.BringFuel, _at, SimulationClock.TimeD);
        ColonyState wild = Colonies.Add(new float2(60f, 60f), null, 4, true);

        ColonyNeedsReading.Fill(wild, _at, true, SimulationClock.TimeD, in SimulationRules.Frame, true, out ColonyNeedsReading w);
        ColonyNeedsReading.Fill(null, _at, true, SimulationClock.TimeD, in SimulationRules.Frame, true, out ColonyNeedsReading none);

        Assert.IsTrue(w.IsEmpty);
        Assert.AreEqual(0, w.Flags);
        Assert.IsTrue(none.IsEmpty);
        Assert.IsFalse(w.WantsBuild);
    }

    [Test]
    public void AnExpiredTaskIsNotRead()
    {
        double now = SimulationClock.TimeD;
        PostTask(TaskKind.BringFood, _at, now);
        double later = now + SimulationRules.Frame.TaskExpirySeconds + 1d;

        ColonyNeedsReading.Fill(Colony, _at, false, later, in SimulationRules.Frame, false, out ColonyNeedsReading reading);

        Assert.IsFalse(reading.HasTask);
    }
}
