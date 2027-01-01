using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class ColonyMembershipTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static void Remove(ColonyState colony, List<EntityModel> entities, EntityModel model)
    {
        int idx = model.ManagerIndex;
        colony.RemoveMember(model, entities);
        int last = entities.Count - 1;
        if (idx != last)
        {
            var moved = entities[last];
            entities[idx] = moved;
            moved.ManagerIndex = idx;
            colony.RemapMember(moved.ColonySlot, idx);
        }
        entities.RemoveAt(last);
        model.ManagerIndex = -1;
    }

    private static void AssertConsistent(ColonyState colony, List<EntityModel> entities)
    {
        var members = colony.Members;
        Assert.AreEqual(entities.Count, members.Length);
        for (int slot = 0; slot < members.Length; slot++)
        {
            var model = entities[members[slot]];
            Assert.AreEqual(slot, model.ColonySlot);
            Assert.AreEqual(members[slot], model.ManagerIndex);
        }
    }

    private static List<EntityModel> Fill(ColonyState colony, int n)
    {
        var entities = new List<EntityModel>(n);
        for (int i = 0; i < n; i++)
        {
            var model = new EntityModel { ManagerIndex = i };
            entities.Add(model);
            colony.AddMember(model);
        }
        return entities;
    }

    [Test]
    public void MassRemovalKeepsMembershipDenseAndConsistent()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var entities = Fill(colony, 1000);
            var rng = new System.Random(11);

            for (int step = 0; step < 700; step++)
            {
                Remove(colony, entities, entities[rng.Next(entities.Count)]);
                if (step % 70 == 0) AssertConsistent(colony, entities);
            }
            AssertConsistent(colony, entities);
            Assert.AreEqual(300, colony.Members.Length);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void RemovingTheOnlyAndTheLastMemberLeavesNoStaleSlot()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var entities = Fill(colony, 3);

            Remove(colony, entities, entities[2]);
            AssertConsistent(colony, entities);
            Remove(colony, entities, entities[0]);
            AssertConsistent(colony, entities);
            var last = entities[0];
            Remove(colony, entities, last);

            Assert.AreEqual(0, colony.Members.Length);
            Assert.AreEqual(-1, last.ColonySlot);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void RemovingAnUnregisteredModelChangesNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var entities = Fill(colony, 4);
            var stranger = new EntityModel { ManagerIndex = 9 };

            colony.RemoveMember(stranger, entities);

            AssertConsistent(colony, entities);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    [Category("Performance")]
    public void MemberRemovalAndAddAllocateNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var entities = Fill(colony, 64);
            var spare = new EntityModel { ManagerIndex = 64 };
            entities.Add(spare);
            colony.AddMember(spare);
            colony.RemoveMember(spare, entities);
            entities.RemoveAt(entities.Count - 1);

            AllocationAssert.Zero(() =>
            {
                spare.ManagerIndex = entities.Count;
                entities.Add(spare);
                colony.AddMember(spare);
                colony.RemoveMember(entities[3], entities);
                colony.AddMember(entities[3]);
                colony.RemoveMember(entities[3], entities);
                colony.RemoveMember(spare, entities);
                entities.RemoveAt(entities.Count - 1);
                colony.AddMember(entities[3]);
            }, 8, "ColonyState membership");
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void StaleGridAnswersFromItsLastSnapshotWithoutRebuilding()
    {
        const int n = 4;
        var grid = new EntitySpatialGrid();
        var positions = new NativeArray<float3>(n, Allocator.Persistent);
        var models = new EntityModel[n];
        var found = new EntityModel[n];
        try
        {
            for (int i = 0; i < n; i++)
            {
                positions[i] = new float3(i * 5f, 0f, 0f);
                models[i] = new EntityModel { ManagerIndex = i };
            }
            grid.Rebuild(models, n, 100f, positions);
            Assert.IsFalse(grid.IsStale);
            var origin = (Vector3)positions[0];

            grid.MarkStale();
            models[3].ManagerIndex = 0;
            models[2].ManagerIndex = -1;
            models[1].MarkDeathPending();
            grid.NoteDeath(models[1]);

            Assert.AreSame(models[2], grid.FindNearest(origin, models[0], 50f, out float distance));
            Assert.AreEqual(10f, distance, 1e-3f);
            int count = grid.FindInRadius(origin, models[0], 50f, found);
            Assert.AreEqual(2, count);
            Assert.IsTrue(grid.IsStale);
            Assert.IsFalse(grid.IsReady);
        }
        finally
        {
            positions.Dispose();
            grid.Dispose();
        }
    }

    [Test]
    [Category("Performance")]
    public void StaleGridQueriesDoNotAllocate()
    {
        const int n = 4;
        var grid = new EntitySpatialGrid();
        var positions = new NativeArray<float3>(n, Allocator.Persistent);
        var models = new EntityModel[n];
        var found = new EntityModel[n];
        try
        {
            for (int i = 0; i < n; i++)
            {
                positions[i] = new float3(i * 5f, 0f, 0f);
                models[i] = new EntityModel { ManagerIndex = i };
            }
            grid.Rebuild(models, n, 100f, positions);
            grid.MarkStale();
            var origin = (Vector3)positions[0];
            var self = models[0];

            AllocationAssert.Zero(() =>
            {
                grid.FindNearest(origin, self, 50f, out _);
                grid.FindInRadius(origin, self, 50f, found);
            }, 32, "EntitySpatialGrid stale queries");
        }
        finally
        {
            positions.Dispose();
            grid.Dispose();
        }
    }
}
