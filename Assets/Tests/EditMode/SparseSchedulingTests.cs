using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Jobs;

[Category("Core")]
public class SparseSchedulingTests
{
    private const int Plans = PlanCatalog.Count;

    private static readonly InstinctState Sentinel = new InstinctState { Latches = 0xF0F00000u, NextHungerInterrupt = 123.5f, NextStartle = 77.25f };

    private static readonly InstinctGenes Genes = new InstinctGenes
    {
        HungerOn = 0.5f, HungerOff = 0.8f, SatedFill = 0.9f, PanicHp = 0.2f, PanicDanger = 0.5f,
        Tether = 1f, Nursery = 1f, Home = 1f, PanicHome = 0.5f, CarryFull = 1f, Reinterrupt = 1f,
    };

    private SimulationRules _rules;
    private readonly List<EntityModel> _models = new();
    private readonly List<System.IDisposable> _owned = new();

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        var weights = new float[Plans * UtilityFeatures.Count];
        for (int i = 0; i < weights.Length; i++) weights[i] = 1f;
        typeof(SimulationRules).GetField("utilityWeights", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, weights);
        SimulationRules.Bind(_rules);
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < _owned.Count; i++) _owned[i].Dispose();
        _owned.Clear();
        for (int i = 0; i < _models.Count; i++) _models[i]?.Dispose();
        _models.Clear();
        TestRules.Release(_rules);
    }

    private InstinctSystem NewInstincts(int n)
    {
        var system = new InstinctSystem(n);
        _owned.Add(system);
        for (int i = 0; i < n; i++)
        {
            system.Reset(i, Genes);
            system.SetState(i, in Sentinel);
            var stale = Stale();
            system.Write(i, in stale);
        }
        return system;
    }

    private UtilityPriorSystem NewUtility(int n)
    {
        var system = new UtilityPriorSystem(n);
        _owned.Add(system);
        var stale = StaleFeatures();
        for (int i = 0; i < n; i++) system.Write(i, in stale);
        return system;
    }

    private ActiveRowList NewList(int n)
    {
        var list = new ActiveRowList(n);
        _owned.Add(list);
        return list;
    }

    // Inputs an inactive row keeps from an earlier batch: hungry, so a run over it would rewrite its latches.
    private static InstinctInput Stale() => new InstinctInput
    {
        HpFraction = 1f, EnergyFraction = 0f, Stomach = 0f, FoodDistance = -1f, ParentDistance = -1f, NestDistance = -1f,
        Age = 100f, Now = 1f, Dt = 1f, RunningAction = InstinctBits.NoReflex,
    };

    // Inputs of an active row; they depend on the row so that a wrong row index shows in the result, and the night
    // urge draws from the generator seeded by the row.
    private static InstinctInput Fresh(int row) => new InstinctInput
    {
        HpFraction = 1f, EnergyFraction = 0.2f + (row % 7) * 0.1f, Stomach = 0.3f, FoodDistance = 5f + row % 11,
        ParentDistance = -1f, NestDistance = 4f + row % 5, Age = 100f, Now = 50f + row * 0.01f, Dt = 1f,
        Night = (byte)(row % 2), RunningAction = InstinctBits.NoReflex,
    };

    private static UtilityFeatures StaleFeatures() => new UtilityFeatures { Hunger = 1f, Fill = 0.5f, WinterApproach = 0.25f };

    private static UtilityFeatures FreshFeatures(int row) => new UtilityFeatures { Hunger = 1f + row % 3, Fill = 0.5f, WinterApproach = 0.25f };

    private static float Sum(in UtilityFeatures f)
        => f.Hunger + f.Fill + f.Storage + f.Threat + f.Night + f.Juveniles + f.Worker + f.Soldier + f.Scout + f.Nurse + f.HpDeficit + f.WinterApproach;

    private static bool Same(in InstinctState a, in InstinctState b)
        => a.Latches == b.Latches && a.NextHungerInterrupt == b.NextHungerInterrupt && a.NextStartle == b.NextStartle;

    private static bool Same(in InstinctOutput a, in InstinctOutput b)
        => a.Mask == b.Mask && a.Latches == b.Latches && a.Reflex == b.Reflex && a.Direction == b.Direction
           && a.Interrupt == b.Interrupt && a.NeedsDecision == b.NeedsDecision && a.StartleStress == b.StartleStress;

    private static int ChangedStates(InstinctSystem system, int n)
    {
        int changed = 0;
        for (int i = 0; i < n; i++)
        {
            var state = system.StateOf(i);
            if (!Same(in state, in Sentinel)) changed++;
        }
        return changed;
    }

    private static int ChangedUtilityRows(UtilityPriorSystem system, int n)
    {
        int changed = 0;
        for (int i = 0; i < n; i++)
            if (system.Output(i)[0] != 0f) changed++;
        return changed;
    }

    private static void Activate(InstinctSystem instincts, UtilityPriorSystem utility, ActiveRowList list, int[] rows)
    {
        list.Begin();
        for (int k = 0; k < rows.Length; k++)
        {
            var agent = new AgentIdx(rows[k]);
            var input = Fresh(rows[k]);
            var features = FreshFeatures(rows[k]);
            instincts.Write(agent, in input);
            utility.Write(agent, in features);
            Assert.IsTrue(list.TryAdd(agent));
        }
    }

    private static void Run(InstinctSystem instincts, UtilityPriorSystem utility, ActiveRowList list)
        => JobHandle.CombineDependencies(instincts.Schedule(list), utility.Schedule(list)).Complete();

    // One system per row of its own, the row scheduled alone: what every active row has to produce.
    private void AssertRowsMatchSingleRowReference(InstinctSystem actual, int n, int[] rows)
    {
        var reference = NewInstincts(n);
        for (int k = 0; k < rows.Length; k++)
        {
            var input = Fresh(rows[k]);
            reference.Write(rows[k], in input);
        }
        for (int k = 0; k < rows.Length; k++) reference.Schedule(rows[k], rows[k] + 1).Complete();

        for (int k = 0; k < rows.Length; k++)
        {
            var a = actual.StateOf(rows[k]);
            var r = reference.StateOf(rows[k]);
            Assert.IsTrue(Same(in a, in r), $"state of row {rows[k]}");
            var actualOut = actual.Output(rows[k]);
            var referenceOut = reference.Output(rows[k]);
            Assert.IsTrue(Same(in actualOut, in referenceOut), $"output of row {rows[k]}");
        }
    }

    private static void AssertOnlyRowsChanged(InstinctSystem instincts, UtilityPriorSystem utility, int n, int[] rows)
    {
        var active = new HashSet<int>(rows);
        var untouched = new InstinctOutput { Reflex = InstinctBits.NoReflex, NeedsDecision = 1 };
        for (int i = 0; i < n; i++)
        {
            var state = instincts.StateOf(i);
            var output = instincts.Output(i);
            bool stateChanged = !Same(in state, in Sentinel);
            bool utilityChanged = utility.Output(i)[0] != 0f;
            Assert.AreEqual(active.Contains(i), stateChanged, $"instinct state of row {i}");
            Assert.AreEqual(active.Contains(i), utilityChanged, $"utility output of row {i}");
            if (!active.Contains(i)) Assert.IsTrue(Same(in output, in untouched), $"instinct output of inactive row {i}");
        }
    }

    [Test]
    public void ContiguousBatchMatchesTheRangeSchedule()
    {
        const int n = 512;
        var rows = new int[40];
        for (int k = 0; k < rows.Length; k++) rows[k] = 100 + k;

        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        Activate(instincts, utility, list, rows);

        Assert.IsTrue(list.IsContiguous);
        Assert.AreEqual(100, list.Min);
        Assert.AreEqual(139, list.Max);
        Assert.AreEqual(list.Count, list.Span);
        Run(instincts, utility, list);

        AssertOnlyRowsChanged(instincts, utility, n, rows);
        AssertRowsMatchSingleRowReference(instincts, n, rows);

        var rangeInstincts = NewInstincts(n);
        var rangeUtility = NewUtility(n);
        for (int k = 0; k < rows.Length; k++)
        {
            var input = Fresh(rows[k]);
            var features = FreshFeatures(rows[k]);
            rangeInstincts.Write(rows[k], in input);
            rangeUtility.Write(rows[k], in features);
        }
        JobHandle.CombineDependencies(rangeInstincts.Schedule(100, 140), rangeUtility.Schedule(100, 140)).Complete();
        for (int i = 0; i < n; i++)
        {
            var a = instincts.StateOf(i);
            var b = rangeInstincts.StateOf(i);
            Assert.IsTrue(Same(in a, in b), $"state of row {i}");
            for (int p = 0; p < Plans; p++) Assert.AreEqual(rangeUtility.Output(i)[p], utility.Output(i)[p], $"utility {i}/{p}");
        }
    }

    [Test]
    public void SparseBatchProcessesOnlyTheActiveRows()
    {
        const int n = 1024;
        var rows = new[] { 3, 150, 151, 700, 1023 };
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        Activate(instincts, utility, list, rows);

        Assert.IsFalse(list.IsContiguous);
        Assert.AreEqual(5, list.Count);
        Assert.AreEqual(1021, list.Span);
        Run(instincts, utility, list);

        AssertOnlyRowsChanged(instincts, utility, n, rows);
        AssertRowsMatchSingleRowReference(instincts, n, rows);
        for (int k = 0; k < rows.Length; k++)
            Assert.AreEqual(Sum(FreshFeatures(rows[k])), utility.Output(rows[k])[0], 1e-4f);
    }

    [Test]
    public void FirstAndLastRowOfALargePopulationAreTheOnlyRowsProcessed()
    {
        const int n = 10000;
        var rows = new[] { 0, n - 1 };
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        Activate(instincts, utility, list, rows);

        Assert.AreEqual(2, list.Count);
        Assert.AreEqual(n, list.Span, "the range strategy would cover the whole population");
        Run(instincts, utility, list);

        Assert.AreEqual(2, ChangedStates(instincts, n));
        Assert.AreEqual(2, ChangedUtilityRows(utility, n));
        AssertRowsMatchSingleRowReference(instincts, n, rows);
    }

    [Test]
    public void RangeScheduleRewritesInactiveRowsTheListScheduleKeeps()
    {
        const int n = 10000;
        var rows = new[] { 0, n - 1 };

        var previous = NewInstincts(n);
        var previousUtility = NewUtility(n);
        var previousList = NewList(n);
        Activate(previous, previousUtility, previousList, rows);
        JobHandle.CombineDependencies(previous.Schedule(previousList.Min, previousList.Max + 1),
            previousUtility.Schedule(previousList.Min, previousList.Max + 1)).Complete();
        Assert.AreEqual(n, ChangedStates(previous, n), "range strategy: every inactive row evaluated its stale input");
        Assert.AreEqual(n, ChangedUtilityRows(previousUtility, n));

        var current = NewInstincts(n);
        var currentUtility = NewUtility(n);
        var currentList = NewList(n);
        Activate(current, currentUtility, currentList, rows);
        Run(current, currentUtility, currentList);
        Assert.AreEqual(2, ChangedStates(current, n), "list strategy: inactive rows keep their persistent state");
        Assert.AreEqual(2, ChangedUtilityRows(currentUtility, n));
    }

    [Test]
    public void EmptyBatchSchedulesNothing()
    {
        const int n = 64;
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        list.Begin();

        Assert.AreEqual(0, list.Count);
        Assert.AreEqual(-1, list.Min);
        Assert.AreEqual(-1, list.Max);
        Assert.AreEqual(0, list.Span);
        Assert.IsFalse(list.IsContiguous);
        Run(instincts, utility, list);

        Assert.AreEqual(0, ChangedStates(instincts, n));
        Assert.AreEqual(0, ChangedUtilityRows(utility, n));
    }

    [Test]
    public void SingleActiveAgentIsAContiguousBatchOfOne()
    {
        const int n = 300;
        var rows = new[] { 217 };
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        Activate(instincts, utility, list, rows);

        Assert.IsTrue(list.IsContiguous);
        Assert.AreEqual(1, list.Span);
        Run(instincts, utility, list);
        AssertOnlyRowsChanged(instincts, utility, n, rows);
        AssertRowsMatchSingleRowReference(instincts, n, rows);
    }

    [Test]
    public void DisposedDeathPendingAndInactiveAgentsAreNotScheduled()
    {
        const int n = 12;
        var models = new EntityModel[n];
        for (int i = 0; i < n; i++)
        {
            models[i] = new EntityModel { ManagerIndex = i, TickSlot = i };
            _models.Add(models[i]);
        }
        models[2].Dispose();
        models[5].MarkDeathPending();
        models[8].Deactivate();

        Assert.IsFalse(EntityManager.IsTickable(models[2]));
        Assert.IsFalse(EntityManager.IsTickable(models[5]));
        Assert.IsFalse(EntityManager.IsTickable(null));
        Assert.IsFalse(models[2].BeginCycle());
        Assert.IsFalse(models[5].BeginCycle());
        Assert.IsFalse(models[8].BeginCycle(), "an inactive agent never begins a cycle");
        Assert.IsFalse(models[8].SurveyPending);

        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        list.Begin();
        var scheduled = new List<int>();
        for (int i = 0; i < n; i++)
        {
            bool began = EntityManager.IsTickable(models[i]) && models[i].IsActive.CurrentValue;
            if (!began) continue;
            var agent = new AgentIdx(models[i].ManagerIndex);
            var input = Fresh(i);
            var features = FreshFeatures(i);
            instincts.Write(agent, in input);
            utility.Write(agent, in features);
            Assert.IsTrue(list.TryAdd(agent));
            scheduled.Add(i);
        }
        Assert.AreEqual(n - 3, scheduled.Count);
        CollectionAssert.DoesNotContain(scheduled, 2);
        CollectionAssert.DoesNotContain(scheduled, 5);
        CollectionAssert.DoesNotContain(scheduled, 8);

        Run(instincts, utility, list);
        AssertOnlyRowsChanged(instincts, utility, n, scheduled.ToArray());
    }

    private static EntityModel[] Snapshot(EntityModel[] models, int slack)
    {
        var snapshot = new EntityModel[models.Length + slack];
        Rebuild(snapshot, models);
        return snapshot;
    }

    // What RebuildTickSnapshot does: manager order, every TickSlot equal to its position.
    private static void Rebuild(EntityModel[] snapshot, EntityModel[] models)
    {
        System.Array.Clear(snapshot, 0, snapshot.Length);
        for (int i = 0; i < models.Length; i++)
        {
            snapshot[i] = models[i];
            models[i].TickSlot = i;
        }
    }

    private EntityModel[] NewModels(int n)
    {
        var models = new EntityModel[n];
        for (int i = 0; i < n; i++)
        {
            models[i] = new EntityModel { ManagerIndex = i, TickSlot = i };
            _models.Add(models[i]);
        }
        return models;
    }

    private static int[] RowsOf(EntityModel[] snapshot, int start, int end)
    {
        var rows = new int[end - start];
        for (int i = start; i < end; i++) rows[i - start] = snapshot[i].ManagerIndex;
        return rows;
    }

    [Test]
    public void UrgentPromotionFromOutsideTheBatchKeepsManagerIndexAndStaysSparse()
    {
        const int n = 200;
        var models = NewModels(n);
        var snapshot = Snapshot(models, 0);
        int tickCount = n;
        var urgent = new UrgentTickQueue(8);
        urgent.Enqueue(models[190]);
        urgent.Enqueue(models[195]);

        int promoted = TickPromotion.Promote(snapshot, ref tickCount, 0, 4, urgent);

        Assert.AreEqual(2, promoted);
        Assert.AreEqual(0, urgent.Count);
        Assert.AreEqual(n, tickCount);
        Assert.AreSame(models[190], snapshot[0]);
        Assert.AreSame(models[195], snapshot[1]);
        Assert.AreSame(models[2], snapshot[2]);
        Assert.AreSame(models[0], snapshot[190], "the displaced agent took the vacated slot");
        Assert.AreSame(models[1], snapshot[195]);
        for (int i = 0; i < n; i++)
        {
            Assert.AreEqual(i, models[i].ManagerIndex, "promotion never renumbers an agent");
            Assert.AreSame(models[i], snapshot[models[i].TickSlot]);
        }

        var rows = RowsOf(snapshot, 0, 4);
        CollectionAssert.AreEqual(new[] { 190, 195, 2, 3 }, rows);

        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        Activate(instincts, utility, list, rows);
        Assert.IsFalse(list.IsContiguous);
        Assert.AreEqual(194, list.Span, "the previous strategy would have run rows 2..195");
        Run(instincts, utility, list);
        AssertOnlyRowsChanged(instincts, utility, n, rows);
        AssertRowsMatchSingleRowReference(instincts, n, rows);
    }

    [Test]
    public void RepeatedPromotionAcrossWindowsAlwaysLandsInTheBatchAndNeverRenumbers()
    {
        const int n = 100;
        var models = NewModels(n);
        var snapshot = new EntityModel[n + 4];
        var urgent = new UrgentTickQueue(4);

        for (int window = 0; window < 5; window++)
        {
            Rebuild(snapshot, models);
            int tickCount = n;
            urgent.Enqueue(models[80 + window]);

            Assert.AreEqual(1, TickPromotion.Promote(snapshot, ref tickCount, 0, 2, urgent));
            Assert.AreSame(models[80 + window], snapshot[0], $"window {window}");
            Assert.AreEqual(80 + window, snapshot[0].ManagerIndex);
            Assert.AreEqual(0, models[80 + window].TickSlot);
            Assert.AreEqual(n, tickCount);
        }

        // The same agent again inside one window, after it was already ticked: it is appended after the window's end.
        Rebuild(snapshot, models);
        int count = n;
        urgent.Enqueue(models[50]);
        Assert.AreEqual(1, TickPromotion.Promote(snapshot, ref count, 0, 2, urgent));
        urgent.Enqueue(models[50]);
        Assert.AreEqual(1, TickPromotion.Promote(snapshot, ref count, 2, 2, urgent));
        Assert.AreSame(models[50], snapshot[2]);
        Assert.AreEqual(n + 1, count);
        Assert.AreSame(models[2], snapshot[n], "the displaced agent was appended");
        Assert.AreEqual(50, models[50].ManagerIndex);

        // A due agent that does not fit the batch waits for the next one.
        Rebuild(snapshot, models);
        count = n;
        urgent.Enqueue(models[70]);
        urgent.Enqueue(models[71]);
        Assert.AreEqual(1, TickPromotion.Promote(snapshot, ref count, 0, 1, urgent));
        Assert.AreEqual(1, urgent.Count);
        Assert.AreSame(models[71], urgent.At(0));
        Assert.AreEqual(1, TickPromotion.Promote(snapshot, ref count, 1, 1, urgent));
        Assert.AreSame(models[71], snapshot[1]);
        Assert.AreEqual(0, urgent.Count);
    }

    [Test]
    public void PromotionOfAnAlreadyTickedAgentIsDroppedWhenTheSnapshotIsFull()
    {
        const int n = 16;
        var models = NewModels(n);
        var snapshot = Snapshot(models, 0);
        int tickCount = n;
        var urgent = new UrgentTickQueue(4);
        urgent.Enqueue(models[1]);

        Assert.AreEqual(0, TickPromotion.Promote(snapshot, ref tickCount, 4, 4, urgent), "no slot to append the displaced agent");
        Assert.AreEqual(0, urgent.Count);
        Assert.AreEqual(n, tickCount);
        for (int i = 0; i < n; i++) Assert.AreSame(models[i], snapshot[i]);

        urgent.Enqueue(models[1]);
        urgent.Enqueue(models[5]);
        Assert.AreEqual(0, TickPromotion.Promote(snapshot, ref tickCount, 4, 4, urgent), "agents already inside the batch or dropped are not moved");
        Assert.AreEqual(0, urgent.Count);
    }

    [Test]
    public void ActiveRowListEnforcesUniquenessAndCapacity()
    {
        var list = NewList(4);
        list.Begin();
        Assert.AreEqual(4, list.Capacity);
        Assert.IsTrue(list.TryAdd(new AgentIdx(3)));
        Assert.IsFalse(list.TryAdd(new AgentIdx(3)), "a row is listed once");
        Assert.IsFalse(list.TryAdd(AgentIdx.Invalid));
        Assert.IsFalse(list.TryAdd(new AgentIdx(-5)));
        Assert.IsFalse(list.TryAdd(new AgentIdx(4)), "one past the capacity");
        Assert.IsFalse(list.TryAdd(new AgentIdx(int.MaxValue)));
        Assert.IsTrue(list.TryAdd(new AgentIdx(0)));
        Assert.IsTrue(list.TryAdd(new AgentIdx(1)));
        Assert.IsTrue(list.TryAdd(new AgentIdx(2)));
        Assert.AreEqual(4, list.Count);
        Assert.IsTrue(list.IsContiguous);
        Assert.AreEqual(3, list.RowAt(0).Value);
        Assert.IsFalse(list.RowAt(4).IsValid);

        var seen = new HashSet<int>();
        for (int k = 0; k < list.Count; k++) Assert.IsTrue(seen.Add(list.Rows[k]), "every listed row is unique");

        list.Begin();
        Assert.AreEqual(0, list.Count);
        Assert.IsTrue(list.TryAdd(new AgentIdx(3)), "a new batch lists the row again");
    }

    [Test]
    public void ListLargerThanTheSystemSchedulesNothing()
    {
        var instincts = NewInstincts(8);
        var utility = NewUtility(8);
        var list = NewList(16);
        list.Begin();
        list.TryAdd(new AgentIdx(12));

        Assert.AreEqual(default(JobHandle), instincts.Schedule(list));
        Assert.AreEqual(default(JobHandle), utility.Schedule(list));
        Assert.AreEqual(0, ChangedStates(instincts, 8));
    }

    [Test]
    public void LastRowOfTheCapacityIsScheduled()
    {
        const int n = 64;
        var rows = new[] { 0, n - 1 };
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);
        Activate(instincts, utility, list, rows);
        Run(instincts, utility, list);
        AssertOnlyRowsChanged(instincts, utility, n, rows);
    }

    [Test]
    public void ManagerIndexChangeAfterSwapBackFollowsTheAgent()
    {
        const int n = 16;
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);

        // The agent of the last row has a state of its own.
        var own = new InstinctState { Latches = InstinctBits.Hungry, NextHungerInterrupt = 9f, NextStartle = 4f };
        instincts.SetState(n - 1, in own);
        var moved = Fresh(n - 1);
        instincts.Write(n - 1, in moved);

        // Row 3 dies: the last agent becomes row 3, the last row is cleared.
        instincts.RemoveSwapBack(3, n - 1);
        utility.RemoveSwapBack(3, n - 1);
        var state3 = instincts.StateOf(3);
        Assert.IsTrue(Same(in state3, in own));
        var cleared = instincts.StateOf(n - 1);
        Assert.AreEqual(0u, cleared.Latches);

        // Reference: the same agent living at row 3 from the start.
        var reference = NewInstincts(n);
        reference.SetState(3, in own);
        reference.Write(3, in moved);
        reference.Schedule(3, 4).Complete();

        list.Begin();
        Assert.IsTrue(list.TryAdd(new AgentIdx(3)));
        Run(instincts, utility, list);

        var actual = instincts.StateOf(3);
        var expected = reference.StateOf(3);
        Assert.IsTrue(Same(in actual, in expected));
        var oa = instincts.Output(3);
        var oe = reference.Output(3);
        Assert.IsTrue(Same(in oa, in oe));

        var lastState = instincts.StateOf(n - 1);
        Assert.AreEqual(0u, lastState.Latches, "the vacated last row is not scheduled and stays cleared");
        for (int i = 0; i < n; i++)
        {
            if (i == 3 || i == n - 1) continue;
            var state = instincts.StateOf(i);
            Assert.IsTrue(Same(in state, in Sentinel), $"row {i}");
        }
    }

    [Test]
    [Category("Performance")]
    public void SparseSchedulingAllocatesNothing()
    {
        const int n = 4096;
        var rows = new[] { 0, 17, 900, 2048, n - 1 };
        var instincts = NewInstincts(n);
        var utility = NewUtility(n);
        var list = NewList(n);

        AllocationAssert.Zero(() =>
        {
            list.Begin();
            for (int k = 0; k < rows.Length; k++) list.TryAdd(new AgentIdx(rows[k]));
            JobHandle.CombineDependencies(instincts.Schedule(list), utility.Schedule(list)).Complete();
        }, 16, "sparse instinct and utility schedule");
    }

    [Test]
    [Category("Performance")]
    public void PromotionAndBatchMapAllocateNothing()
    {
        const int n = 64;
        var models = NewModels(n);
        var snapshot = new EntityModel[n + 4];
        var urgent = new UrgentTickQueue(4);
        var map = new BatchMap(n);

        AllocationAssert.Zero(() =>
        {
            Rebuild(snapshot, models);
            int count = n;
            urgent.Enqueue(models[40]);
            TickPromotion.Promote(snapshot, ref count, 0, 4, urgent);
            map.Begin(4);
            for (int i = 0; i < 4; i++)
            {
                var slot = map.Next;
                if (i != 1) map.Commit(i, slot);
            }
        }, 16, "TickPromotion and BatchMap");
    }
}
