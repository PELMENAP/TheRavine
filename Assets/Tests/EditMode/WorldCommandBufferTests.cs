using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public class WorldCommandBufferTests
{
    private sealed class DirtyObserver : IEndless
    {
        public readonly long[] Keys = new long[512];
        public int Count;
        public Action<long> Changed;
        public void UpdateChunk(long center) { }
        public void Tick(long deadline) { }
        public void OnChunkDirty(long key)
        {
            Keys[Count++] = key;
            Changed?.Invoke(key);
        }
        public void Dispose() { }
    }

    private sealed class StationaryMotor : IEntityMotor
    {
        private readonly Vector3 _position;
        public StationaryMotor(Vector3 position) => _position = position;
        public Vector3 Position() => _position;
        public void BindSlot(int slot) { }
        public void BeginMove(Vector3 target, float speed, float energyCostPerSec, double deadline) { }
        public void BeginMove(Vector3 target, Vector3 control, float speed, float energyCostPerSec, double deadline) { }
        public bool IsMoving => false;
        public MoveResult LastMove => default;
        public float DrainEnergy() => 0;
        public void Stop() { }
    }

    private sealed class FakeWorld : IWorldCommandTarget
    {
        public readonly Dictionary<long, int> Objects = new();
        public readonly List<string> Log = new();

        public bool TryGetObject(long worldPos, out ObjectInstInfo info)
        {
            if (Objects.TryGetValue(worldPos, out int id))
            {
                info = new ObjectInstInfo(Vector3.zero, id, 1);
                return true;
            }

            info = default;
            return false;
        }

        public bool RemoveObject(long worldPos)
        {
            Log.Add($"remove {worldPos}");
            return Objects.Remove(worldPos);
        }

        public bool TryAddObject(long worldPos, Vector3 realPos, int prefabID, int amount, ReadOnlySpan<Vector2Int> additionalWorldCells, int levels)
        {
            Log.Add($"add {worldPos} {prefabID}");
            if (Objects.ContainsKey(worldPos)) return false;

            Objects[worldPos] = prefabID;
            return true;
        }

        public Vector3 GetRealPosition(long worldPos) => Vector3.zero;
    }

    private WorldCommandBuffer _buffer;
    private FakeWorld _world;
    private WorldCommandStats _stats;

    [SetUp]
    public void SetUp()
    {
        _buffer = new WorldCommandBuffer(4);
        _world = new FakeWorld();
        _stats = new WorldCommandStats();
    }

    [TearDown]
    public void TearDown() => _buffer.Dispose();

    private static WorldCommand Add(long pos, int prefab) => new WorldCommand
    {
        Kind = WorldCommand.Add,
        Pos = pos,
        PrefabId = prefab,
        Amount = 1,
        ExpectedPrefabId = WorldCommand.NoExpectation,
        Levels = 1
    };

    private static WorldCommand Remove(long pos, int expected = WorldCommand.NoExpectation) => new WorldCommand
    {
        Kind = WorldCommand.Remove,
        Pos = pos,
        ExpectedPrefabId = expected
    };

    [Test]
    public void CheckpointRestoresHeldFuelOnAgent()
    {
        var registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            typeof(InventoryItemInfo).GetField("_isPlaceable", flags).SetValue(item, true);
            typeof(ObjectInfo).GetField("id", flags).SetValue(info, (ushort)1);
            typeof(ObjectInfo).GetField("inventoryItemInfo", flags).SetValue(info, item);
            typeof(ObjectInfo).GetField("instanceType", flags).SetValue(info, InstanceType.Interactable);
            typeof(ObjectInfo).GetField("objectCanBurn", flags).SetValue(info, true);
            registry.objectInfos.Add(info);
            registry.Rebuild();
            var agent = new EntityModel();
            typeof(EntityModel).GetField("_objectRegistry", flags).SetValue(agent, registry);
            var saved = new TheRavine.Base.PopulationSnapshot.Agent { HeldPrefabId = 1, HeldAmount = 3, HeldOrigin = 47 };
            typeof(EntityModel).GetMethod("RestoreHeldObject", flags).Invoke(agent, new object[] { saved });
            Assert.AreEqual(1, agent.HeldObject);
            Assert.AreEqual(3, agent.HeldAmount);
            Assert.AreEqual(47, agent.HeldOrigin);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(item);
            UnityEngine.Object.DestroyImmediate(info);
            UnityEngine.Object.DestroyImmediate(registry);
        }
    }

    [Test]
    public void DirtyChunksAreQueuedWithoutAllocationsAndCanBeReused()
    {
        var go = new GameObject("dirty chunk queue");
        var map = go.AddComponent<MapGenerator>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        var observer = new DirtyObserver();
        try
        {
            typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(map,
                new ChunkGenerationSettings { chunkPoolCapacity = 1 });
            typeof(MapGenerator).GetField("endless", flags).SetValue(map, new IEndless[] { observer });
            var keys = new long[256];
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i] = Position2Int.Pack(i, 0);
                chunks[keys[i]] = new ChunkData();
            }

            int next = 0;
            TestDelegate mark = () => map.MarkChunkDirty(keys[next++]);
            AllocationAssert.Zero(mark, 200, "MapGenerator.MarkChunkDirty");
            map.MarkChunkDirty(keys[0]);
            map.ExtraUpdate();
            Assert.AreEqual(next, observer.Count);
            for (int i = 0; i < next; i++) Assert.AreEqual(keys[i], observer.Keys[i]);

            map.MarkChunkDirty(keys[0]);
            map.UnloadChunk(keys[0]);
            var pool = (Stack<ChunkData>)typeof(MapGenerator).GetField("chunkPool", flags).GetValue(map);
            var reused = pool.Pop();
            long replacement = Position2Int.Pack(keys.Length, 0);
            chunks[replacement] = reused;
            map.MarkChunkDirty(replacement);
            map.MarkChunkDirty(replacement);
            map.ExtraUpdate();
            Assert.AreEqual(next + 1, observer.Count);
            Assert.AreEqual(replacement, observer.Keys[next]);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void DirtyChunkReusedDuringNotificationIsReportedAgain()
    {
        var go = new GameObject("dirty chunk reuse during notification");
        var map = go.AddComponent<MapGenerator>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        var observer = new DirtyObserver();
        long key = Position2Int.Pack(0, 0);
        try
        {
            typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(map,
                new ChunkGenerationSettings { chunkPoolCapacity = 1 });
            typeof(MapGenerator).GetField("endless", flags).SetValue(map, new IEndless[] { observer });
            chunks[key] = new ChunkData();
            observer.Changed = current =>
            {
                observer.Changed = null;
                map.UnloadChunk(current);
                var pool = (Stack<ChunkData>)typeof(MapGenerator).GetField("chunkPool", flags).GetValue(map);
                chunks[current] = pool.Pop();
                map.MarkChunkDirty(current);
            };

            map.MarkChunkDirty(key);
            map.ExtraUpdate();

            Assert.AreEqual(2, observer.Count);
            Assert.AreEqual(key, observer.Keys[0]);
            Assert.AreEqual(key, observer.Keys[1]);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void SuccessfulAgentPickupAndDropAcrossChunksDoNotAllocate()
    {
        var oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        var go = new GameObject("agent world edit allocation");
        var map = go.AddComponent<MapGenerator>();
        var registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        try
        {
            SimulationRules.Bind(rules);
            typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(map, new ChunkGenerationSettings());
            typeof(InventoryItemInfo).GetField("_isPlaceable", flags).SetValue(item, true);
            typeof(ObjectInfo).GetField("id", flags).SetValue(info, (ushort)1);
            typeof(ObjectInfo).GetField("inventoryItemInfo", flags).SetValue(info, item);
            typeof(ObjectInfo).GetField("instanceType", flags).SetValue(info, InstanceType.Interactable);
            typeof(ObjectInfo).GetField("objectCanBurn", flags).SetValue(info, true);
            registry.objectInfos.Add(info);
            registry.Rebuild();
            var positions = new float2[32];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = new float2(i * MapGenerator.chunkSize + 9, 9);
                long cell = Position2Int.Pack((int)positions[i].x, (int)positions[i].y);
                var chunk = new ChunkData();
                typeof(ChunkData).GetProperty("DetailLevel").SetValue(chunk, (byte)0);
                chunks[MapGenerator.WorldToChunk(cell)] = chunk;
                Assert.IsTrue(chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(cell), new ObjectInstInfo(Vector3.zero, 1, 1)));
            }

            var agents = new EntityModel[512];
            for (int i = 0; i < agents.Length; i++)
            {
                var agent = new EntityModel();
                float2 pos = positions[i % positions.Length];
                typeof(EntityModel).GetProperty("Motor").SetValue(agent, new StationaryMotor(new Vector3(pos.x, 0, pos.y)));
                typeof(EntityModel).GetField("_map", flags).SetValue(agent, map);
                typeof(EntityModel).GetField("_objectRegistry", flags).SetValue(agent, registry);
                typeof(EntityModel).GetField("_objectValid", flags).SetValue(agent, true);
                typeof(EntityModel).GetField("_objectPrefab", flags).SetValue(agent, 1);
                typeof(EntityModel).GetField("_objectPos", flags).SetValue(agent, pos);
                agents[i] = agent;
            }

            int next = 0;
            bool succeeded = true;
            TestDelegate cycle = () =>
            {
                var agent = agents[next++];
                succeeded &= agent.TryTakeObject();
                agent.DropHeldObject(agent.Position2D);
                succeeded &= !agent.HasHeldObject;
            };
            AllocationAssert.Zero(cycle, 200, "EntityModel.TryTakeObject/DropHeldObject");
            Assert.IsTrue(succeeded);
            for (int i = 0; i < positions.Length; i++)
            {
                long cell = Position2Int.Pack((int)positions[i].x, (int)positions[i].y);
                Assert.IsTrue(map.TryGetObject(cell, out var remaining));
                Assert.AreEqual(1, remaining.Amount);
            }
        }
        finally
        {
            SimulationRules.Bind(oldRules);
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(item);
            UnityEngine.Object.DestroyImmediate(info);
            UnityEngine.Object.DestroyImmediate(registry);
            UnityEngine.Object.DestroyImmediate(rules);
        }
    }

    [Test]
    public void PublishedRemovalIsReportedOnlyWhenApplied()
    {
        _world.Objects[1] = 5;
        _world.Objects[2] = 7;
        var accepted = Remove(1, 5);
        var stale = Remove(2, 5);
        accepted.PublishResult = 1;
        stale.PublishResult = 1;
        _buffer.Push(accepted);
        _buffer.Push(stale);
        var published = new List<WorldCommand>();
        _buffer.Apply(_world, FrameBudget.Unlimited, _stats, published.Add);
        Assert.AreEqual(1, published.Count);
        Assert.AreEqual(1, published[0].Pos);
        Assert.AreEqual(7, _world.Objects[2]);
    }

    [Test]
    public void CommandsApplyInPushOrder()
    {
        _buffer.Push(Add(1, 5));
        _buffer.Push(Remove(1));
        _buffer.Push(Add(1, 7));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        CollectionAssert.AreEqual(new[] { "add 1 5", "remove 1", "add 1 7" }, _world.Log);
        Assert.AreEqual(7, _world.Objects[1]);
        Assert.AreEqual(0, _buffer.Count);
        Assert.AreEqual(2, _stats.AddApplied);
        Assert.AreEqual(1, _stats.RemoveApplied);
    }

    [Test]
    public void ExpectedPrefabMismatchIsStaleAndKeepsObject()
    {
        _world.Objects[1] = 5;
        _buffer.Push(Remove(1, expected: 9));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.AreEqual(1, _stats.RemoveStale);
        Assert.AreEqual(0, _stats.RemoveApplied);
        Assert.IsTrue(_world.Objects.ContainsKey(1));
        Assert.AreEqual(0, _world.Log.Count);
    }

    [Test]
    public void ExpectedPrefabOfMissingObjectIsStale()
    {
        _buffer.Push(Remove(1, expected: 5));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.AreEqual(1, _stats.RemoveStale);
    }

    [Test]
    public void MatchingExpectationRemoves()
    {
        _world.Objects[1] = 5;
        _buffer.Push(Remove(1, expected: 5));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.AreEqual(1, _stats.RemoveApplied);
        Assert.IsFalse(_world.Objects.ContainsKey(1));
    }

    [Test]
    public void UncheckedRemoveOfMissingObjectHasNoEffect()
    {
        _buffer.Push(Remove(1));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.AreEqual(1, _stats.RemoveNoEffect);
        Assert.AreEqual(0, _stats.RemoveStale);
    }

    [Test]
    public void AddOnOccupiedCellIsRejected()
    {
        _world.Objects[1] = 5;
        _buffer.Push(Add(1, 7));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.AreEqual(1, _stats.AddRejected);
        Assert.AreEqual(5, _world.Objects[1]);
    }

    [Test]
    public void ExhaustedBudgetAppliesOneCommandAndCarriesRemainder()
    {
        for (int i = 0; i < 5; i++) _buffer.Push(Add(i, 1));

        int processed = _buffer.Apply(_world, 0L, _stats);

        Assert.AreEqual(1, processed);
        Assert.AreEqual(4, _buffer.Count);

        _buffer.Apply(_world, 0L, _stats);
        Assert.AreEqual(3, _buffer.Count);

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);
        Assert.AreEqual(0, _buffer.Count);
        Assert.AreEqual(5, _world.Objects.Count);
    }

    [Test]
    public void CarriedCommandsKeepOrderAcrossFrames()
    {
        _buffer.Push(Add(1, 5));
        _buffer.Push(Remove(1));

        _buffer.Apply(_world, 0L, _stats);
        _buffer.Push(Add(1, 8));
        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        CollectionAssert.AreEqual(new[] { "add 1 5", "remove 1", "add 1 8" }, _world.Log);
    }

    [Test]
    public void ApplyOneReportsResultWithoutBuffering()
    {
        WorldCommand add = Add(1, 5);

        Assert.IsTrue(WorldCommandBuffer.ApplyOne(_world, in add, _stats));
        Assert.IsFalse(WorldCommandBuffer.ApplyOne(_world, in add, _stats));
        Assert.AreEqual(0, _buffer.Count);
        Assert.AreEqual(1, _stats.AddApplied);
        Assert.AreEqual(1, _stats.AddRejected);
    }

    [Test]
    public void PendingRemoveCoversItsBuildCellOnlyUntilApplied()
    {
        long pos = Position2Int.Pack(10, 10);
        long neighbour = Position2Int.Pack(11, 10);
        long above = Position2Int.Pack(10, 11);
        _buffer.Push(Remove(pos));

        Assert.IsTrue(_buffer.HasPendingRemove(pos));
        Assert.IsFalse(_buffer.HasPendingRemove(neighbour));
        Assert.IsFalse(_buffer.HasPendingRemove(above));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.IsFalse(_buffer.HasPendingRemove(pos));
    }

    [Test]
    public void PendingRemovesAreCountedPerCell()
    {
        long pos = Position2Int.Pack(10, 10);
        _buffer.Push(Remove(pos));
        _buffer.Push(Remove(pos));

        _buffer.Apply(_world, 0L, _stats);

        Assert.IsTrue(_buffer.HasPendingRemove(pos));

        _buffer.Apply(_world, FrameBudget.Unlimited, _stats);

        Assert.IsFalse(_buffer.HasPendingRemove(pos));
    }

    [Test]
    public void PendingRemoveOfOneBuildCellDoesNotHoldItsTerrainCellNeighbours()
    {
        long pos = Position2Int.Pack(10, 10);
        _buffer.Push(Remove(pos));

        for (int dz = 0; dz < MapGenerator.BuildSub; dz++)
        for (int dx = 0; dx < MapGenerator.BuildSub; dx++)
        {
            long other = Position2Int.Pack(10 + dx, 10 + dz);
            Assert.AreEqual(dx == 0 && dz == 0, _buffer.HasPendingRemove(other), $"{dx},{dz}");
        }
    }

    [Test]
    public void AddsDoNotMarkPendingRemoves()
    {
        long pos = Position2Int.Pack(10, 10);
        _buffer.Push(Add(pos, 3));

        Assert.IsFalse(_buffer.HasPendingRemove(pos));
    }

    [Test]
    public void DisposeReleasesAllocationsAndIsRepeatable()
    {
        var local = new WorldCommandBuffer(4);
        local.Push(Add(1, 1));

        local.Dispose();

        Assert.IsFalse(local.IsCreated);
        local.Dispose();
    }
}
