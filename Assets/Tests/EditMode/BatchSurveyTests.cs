using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

[Category("Core")]
public class BatchSurveyTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    [Test]
    public void SkippedAgentsGetNoSlotAndEverySurveyResultMapsToItsAgent()
    {
        const int n = 6;
        var system    = new SurveySystem(n);
        var grid      = new EntitySpatialGrid();
        var positions = new NativeArray<float3>(n, Allocator.Persistent);
        var models    = new EntityModel[n];
        var map       = new BatchMap(n);
        try
        {
            float[] xs = { 0f, 3f, 500f, 507f, 1000f, 1004f };
            for (int i = 0; i < n; i++)
            {
                positions[i] = new float3(xs[i], 0f, 0f);
                models[i] = new EntityModel { ManagerIndex = i };
            }
            grid.Rebuild(models, n, 100f, positions);

            // Agents 1 and 4 did not begin a cycle: they write nothing and take no slot.
            bool[] began = { true, false, true, true, false, true };
            map.Begin(n);
            for (int i = 0; i < n; i++)
            {
                if (!began[i]) continue;
                var slot = map.Next;
                var query = new SurveyInput
                {
                    Position = positions[i], NearestRadius = 20f, CrowdRadius = 20f, ColonyIndex = -1, CrowdCap = 16, SelfSlot = models[i].GridSlot,
                    VictimSlot = -1, FamiliarSlot = -1, StickMul = 1f, LowHpMul = 1f, FamiliarMul = 1f
                };
                Assert.IsTrue(system.Write(slot, in query));
                map.Commit(i, slot);
            }

            Assert.AreEqual(4, map.Count, "the slots are consecutive, without gaps");
            Assert.AreEqual(0, map.SlotOf(0).Value);
            Assert.IsFalse(map.SlotOf(1).IsValid);
            Assert.AreEqual(1, map.SlotOf(2).Value);
            Assert.AreEqual(2, map.SlotOf(3).Value);
            Assert.IsFalse(map.SlotOf(4).IsValid);
            Assert.AreEqual(3, map.SlotOf(5).Value);
            Assert.IsFalse(map.SlotOf(n).IsValid, "outside the batch");

            system.Run(grid, map.Count);

            int[] expectedNeighbour = { 1, -1, 3, 2, -1, 4 };
            for (int i = 0; i < n; i++)
            {
                var result = system.Output(map.SlotOf(i));
                if (!began[i])
                {
                    Assert.AreEqual(-1, result.NearestSlot, $"agent {i} was skipped and has no result");
                    Assert.AreEqual(0, result.Crowd);
                    continue;
                }
                Assert.AreSame(models[expectedNeighbour[i]], grid.ModelAt(result.Nearest), $"agent {i}");
                Assert.AreEqual(1, result.Crowd);
            }
            Assert.AreEqual(-1, system.Output(new BatchIdx(map.Count)).NearestSlot, "a slot nobody wrote");
            Assert.AreEqual(-1, system.Output(BatchIdx.Invalid).NearestSlot);
        }
        finally
        {
            for (int i = 0; i < n; i++) models[i]?.Dispose();
            positions.Dispose();
            grid.Dispose();
            system.Dispose();
        }
    }

    [Test]
    public void SlotsBeyondTheCapacityAreRefusedAndReadAsNone()
    {
        var system = new SurveySystem(2);
        try
        {
            var query = new SurveyInput { NearestRadius = 5f, CrowdRadius = 5f, CrowdCap = 4, SelfSlot = -1, VictimSlot = -1, FamiliarSlot = -1 };
            Assert.IsTrue(system.Write(new BatchIdx(1), in query));
            Assert.IsFalse(system.Write(new BatchIdx(2), in query));
            Assert.IsFalse(system.Write(BatchIdx.Invalid, in query));
            Assert.AreEqual(-1, system.Output(new BatchIdx(2)).NearestSlot);
        }
        finally
        {
            system.Dispose();
        }
    }

    [Test]
    public void BatchMapIgnoresAWriteThatWasNotCommittedAndAStaleSlot()
    {
        var map = new BatchMap(4);
        map.Begin(4);
        var first = map.Next;
        map.Commit(0, first);
        map.Commit(1, first);
        Assert.AreEqual(1, map.Count, "a slot already taken is not committed twice");
        Assert.IsFalse(map.SlotOf(1).IsValid);

        map.Begin(4);
        Assert.AreEqual(0, map.Count);
        Assert.IsFalse(map.SlotOf(0).IsValid, "a new batch starts unmapped");
        map.Commit(9, map.Next);
        Assert.AreEqual(0, map.Count, "a position outside the batch is refused");

        map.EnsureCapacity(100);
        Assert.GreaterOrEqual(map.Capacity, 100);
    }

    [Test]
    public void IndexDomainsAreDistinctAndDefaultToInvalid()
    {
        Assert.IsFalse(default(AgentIdx).IsValid);
        Assert.IsFalse(default(BatchIdx).IsValid);
        Assert.IsFalse(default(GridSlot).IsValid);
        Assert.IsFalse(new AgentIdx(-3).IsValid);
        Assert.AreEqual(AgentIdx.Invalid, new AgentIdx(-3));
        Assert.AreEqual(-1, AgentIdx.Invalid.Value);
        Assert.AreEqual(-1, BatchIdx.Invalid.Value);
        Assert.AreEqual(-1, GridSlot.Invalid.Value);

        Assert.IsTrue(new AgentIdx(0).IsValid, "row 0 is a valid row");
        Assert.AreEqual(0, new AgentIdx(0).Value);
        Assert.AreNotEqual(AgentIdx.Invalid, new AgentIdx(0));
        Assert.IsTrue(new BatchIdx(4).IsBelow(5));
        Assert.IsFalse(new BatchIdx(5).IsBelow(5));
        Assert.IsFalse(BatchIdx.Invalid.IsBelow(5));
        Assert.IsFalse(new GridSlot(int.MaxValue).IsValid);
        Assert.IsTrue(new GridSlot(7) == new GridSlot(7));
        Assert.IsTrue(new GridSlot(7) != new GridSlot(8));
    }

    [Test]
    public void IndexDomainsDeclareNoConversions()
    {
        foreach (var type in new[] { typeof(AgentIdx), typeof(BatchIdx), typeof(GridSlot) })
        {
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            Assert.IsNull(type.GetMethod("op_Implicit", flags), type.Name + " has an implicit conversion");
            Assert.IsNull(type.GetMethod("op_Explicit", flags), type.Name + " has an explicit conversion");
        }

        // The typed boundary methods take exactly one domain each.
        Assert.IsNotNull(typeof(SurveySystem).GetMethod("Output", new[] { typeof(BatchIdx) }));
        Assert.IsNotNull(typeof(InstinctSystem).GetMethod("Output", new[] { typeof(AgentIdx) }));
        Assert.IsNotNull(typeof(ActiveRowList).GetMethod("TryAdd", new[] { typeof(AgentIdx) }));
        Assert.IsNotNull(typeof(EntitySpatialGrid).GetMethod("ModelAt", new[] { typeof(GridSlot) }));
        Assert.IsNull(typeof(ActiveRowList).GetMethod("TryAdd", new[] { typeof(int) }));
    }
}
