using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEngine;
using Unity.Mathematics;

public class WorldSnapshotSchedulerTests
{
    private sealed class TestMotor : IEntityMotor
    {
        public Vector3 Position() => new Vector3(9, 0, 9);
        public void BindSlot(int slot) { }
        public void BeginMove(Vector3 target, float speed, float energyCostPerSec, double deadline) { }
        public void BeginMove(Vector3 target, Vector3 control, float speed, float energyCostPerSec, double deadline) { }
        public bool IsMoving => false;
        public MoveResult LastMove => default;
        public float DrainEnergy() => 0;
        public void Stop() { }
    }

    private const ulong Client = 1UL;
    private const int Fuel = 1;
    private const int Meat = 2;

    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private WorldSnapshotScheduler _scheduler;
    private readonly Dictionary<ulong, Dictionary<long, ulong>> _subscriptions = new();
    private ObjectInfoRegistry _registry;
    private ObjectInfo _fuel;
    private byte[] _packet;

    [SetUp]
    public void SetUp()
    {
        _subscriptions.Clear();
        _go = new GameObject("world snapshot scheduler");
        _map = _go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(_map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(_map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_chunk, (byte)0);
        _chunks[_key] = _chunk;
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _fuel = MakeFuel(Fuel);
        _registry.objectInfos.Add(_fuel);
        _registry.Rebuild();
        _packet = new byte[WorldSnapshotScheduler.PacketSize];
        _scheduler = new WorldSnapshotScheduler(
            key => _map.TryGetChunk(key, out ChunkData data) ? data : null,
            key => _map.EnsureChunk(key, 0),
            (client, key) => _subscriptions.TryGetValue(client, out var chunks) && chunks.TryGetValue(key, out ulong token) ? token : 0UL);
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(_go);
        if (_fuel.InventoryItemInfo != null) Object.DestroyImmediate(_fuel.InventoryItemInfo);
        Object.DestroyImmediate(_fuel);
        Object.DestroyImmediate(_registry);
    }

    private static ObjectInfo MakeFuel(ushort id)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        typeof(InventoryItemInfo).GetField("_isPlaceable", flags).SetValue(item, true);
        typeof(ObjectInfo).GetField("id", flags).SetValue(info, id);
        typeof(ObjectInfo).GetField("isFood", flags).SetValue(info, false);
        typeof(ObjectInfo).GetField("inventoryItemInfo", flags).SetValue(info, item);
        typeof(ObjectInfo).GetField("instanceType", flags).SetValue(info, InstanceType.Interactable);
        typeof(ObjectInfo).GetField("objectCanBurn", flags).SetValue(info, true);
        return info;
    }

    private void Subscribe(ulong client, ulong token = 1UL)
    {
        if (!_subscriptions.TryGetValue(client, out var chunks))
        {
            chunks = new Dictionary<long, ulong>();
            _subscriptions[client] = chunks;
            _scheduler.AddClient(client);
        }
        chunks[_key] = token;
        _scheduler.Request(client, _key);
    }

    private int Drain(ulong client)
    {
        int packets = 0;
        while (_scheduler.BuildPacket(client, _packet) > 0) packets++;
        return packets;
    }

    private byte[] Receive(ulong client)
    {
        byte[] payload = null;
        int received = 0;
        while (true)
        {
            int length = _scheduler.BuildPacket(client, _packet);
            if (length == 0) break;
            int total = System.BitConverter.ToInt32(_packet, 24);
            int offset = System.BitConverter.ToInt32(_packet, 28);
            int count = System.BitConverter.ToInt32(_packet, 32);
            Assert.AreEqual(WorldSnapshotScheduler.HeaderSize + count, length);
            if (offset == 0) payload = new byte[total];
            Assert.AreEqual(received, offset);
            System.Buffer.BlockCopy(_packet, WorldSnapshotScheduler.HeaderSize, payload, offset, count);
            received += count;
            if (received == total) break;
        }
        return payload;
    }

    private int Scan(ulong client) => _scheduler.Scan(client, _subscriptions[client]);

    private static long CellOf(int x, int z) => Position2Int.Pack(x, z);

    private void PlaceFuel(long cell) =>
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(cell), new ObjectInstInfo(Vector3.zero, Fuel, 1)));

    [Test]
    public void SensorFindsFuelAtItsWorldPosition()
    {
        long cell = CellOf(8, 8);
        PlaceFuel(cell);
        var self = new float2(9, 9);
        Assert.IsTrue(ObjectSensor.TryFindNearest(_map, _registry, in self, 1, out var position, out float distance, out int id));
        Assert.AreEqual(self, position);
        Assert.AreEqual(0f, distance);
        Assert.AreEqual(Fuel, id);
    }

    [TestCase(8f, 0, 1, false, WorldEditResult.Ok)]
    [TestCase(20f, 0, 1, false, WorldEditResult.Refused)]
    [TestCase(8f, ObjectInfo.MaxLevels, 1, false, WorldEditResult.Refused)]
    [TestCase(8f, 0, 0, false, WorldEditResult.NotOwned)]
    [TestCase(8f, 0, 1, true, WorldEditResult.Rejected)]
    public void PlayerAndAgentPlacementHaveTheSameResult(float x, int level, int stock, bool occupied, WorldEditResult expected)
    {
        long cell = CellOf(8, 8);
        WorldEditResult first = default;
        PlacementResult firstPlacement = default;
        for (int actor = 0; actor < 2; actor++)
        {
            if (occupied) PlaceFuel(cell);
            var result = WorldEdits.TryPlace(_map, _registry, new float2(x, 8), 3f, cell, level, Fuel, 1, stock,
                actor == 0, out PlacementResult placement);
            if (actor == 0) { first = result; firstPlacement = placement; }
            else { Assert.AreEqual(first, result); Assert.AreEqual(firstPlacement, placement); }
            Assert.AreEqual(expected, result);
            _map.RemoveObject(cell);
        }
    }

    [TestCase(8f, 0, true, true, WorldEditResult.Ok)]
    [TestCase(20f, 0, true, true, WorldEditResult.Refused)]
    [TestCase(8f, ObjectInfo.MaxLevels, true, true, WorldEditResult.Refused)]
    [TestCase(8f, 0, false, true, WorldEditResult.Refused)]
    [TestCase(8f, 0, true, false, WorldEditResult.NoObject)]
    public void PlayerAndAgentPickupHaveTheSameResult(float x, int level, bool capacity, bool occupied, WorldEditResult expected)
    {
        long cell = CellOf(8, 8);
        WorldEditResult first = default;
        int firstPrefab = 0, firstAmount = 0;
        for (int actor = 0; actor < 2; actor++)
        {
            if (occupied) PlaceFuel(cell);
            var result = WorldEdits.TryPickUp(_map, _registry, new float2(x, 8), 3f, cell, level, capacity,
                actor == 0, out int prefab, out int amount);
            if (actor == 0) { first = result; firstPrefab = prefab; firstAmount = amount; }
            else { Assert.AreEqual(first, result); Assert.AreEqual(firstPrefab, prefab); Assert.AreEqual(firstAmount, amount); }
            Assert.AreEqual(expected, result);
            _map.RemoveObject(cell);
        }
    }

    [Test]
    public void AgentWorldEditCycleDoesNotAllocate()
    {
        long cell = CellOf(8, 8);
        var self = new float2(8, 8);
        WorldEditResult placed = default, picked = default;
        TestDelegate cycle = () =>
        {
            placed = WorldEdits.TryPlace(_map, _registry, self, 3f, cell, 0, Fuel, 1, 1, false, out _);
            picked = WorldEdits.TryPickUp(_map, _registry, self, 3f, cell, 0, true, false, out _, out _);
        };
        AllocationAssert.Zero(cycle, 200, "agent world edit cycle");
        Assert.AreEqual(WorldEditResult.Ok, placed);
        Assert.AreEqual(WorldEditResult.Ok, picked);
    }

    [Test]
    public void AgentPickupAndDropMatchPlayerWorldEdits()
    {
        var oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        SimulationRules.Bind(rules);
        try
        {
            long cell = CellOf(9, 9);
            var self = new float2(9, 9);
            PlaceFuel(cell);
            var playerPickup = WorldEdits.TryPickUp(_map, _registry, self, rules.EatRange, cell, 0, true, true, out int id, out int amount);
            PlaceFuel(cell);
            var agent = new EntityModel();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(EntityModel).GetProperty("Motor").SetValue(agent, new TestMotor());
            typeof(EntityModel).GetField("_map", flags).SetValue(agent, _map);
            typeof(EntityModel).GetField("_objectRegistry", flags).SetValue(agent, _registry);
            typeof(EntityModel).GetField("_objectValid", flags).SetValue(agent, true);
            typeof(EntityModel).GetField("_objectPrefab", flags).SetValue(agent, Meat);
            typeof(EntityModel).GetField("_objectPos", flags).SetValue(agent, self);
            Assert.IsFalse(agent.TryTakeObject());
            Assert.IsTrue(_map.TryGetObject(cell, out _));
            typeof(EntityModel).GetField("_objectValid", flags).SetValue(agent, true);
            typeof(EntityModel).GetField("_objectPrefab", flags).SetValue(agent, Fuel);
            Assert.AreEqual(playerPickup == WorldEditResult.Ok, agent.TryTakeObject());
            Assert.AreEqual(id, agent.HeldObject);
            Assert.AreEqual(amount, agent.HeldAmount);
            var playerPlace = WorldEdits.TryPlace(_map, _registry, self, rules.EatRange, cell, 0, id, amount, amount, true, out _);
            AllocationAssert.Zero(() => agent.DropHeldObject(self), 200, "EntityModel.DropHeldObject");
            Assert.IsTrue(agent.HasHeldObject);
            Assert.IsTrue(_map.RemoveObject(cell));
            agent.DropHeldObject(self);
            Assert.AreEqual(playerPlace == WorldEditResult.Ok, _map.TryGetObject(cell, out var placed));
            Assert.AreEqual(amount, placed.Amount);
            Assert.IsFalse(agent.HasHeldObject);
        }
        finally
        {
            SimulationRules.Bind(oldRules);
            Object.DestroyImmediate(rules);
        }
    }

    [Test]
    public void SubscribedChunkIsSentOnceAndUnchangedChunkQueuesNothing()
    {
        Subscribe(Client);
        Assert.AreEqual(1, _scheduler.PendingCount(Client));
        Assert.Greater(Drain(Client), 0);
        Assert.AreEqual(0, _scheduler.PendingCount(Client));
        Assert.AreEqual(0, Scan(Client));
        Assert.AreEqual(0, Scan(Client));
        Assert.AreEqual(0, _scheduler.PendingCount(Client));
    }

    [Test]
    public void FuelTakenByAnAgentQueuesASnapshot()
    {
        long cell = CellOf(8, 8);
        PlaceFuel(cell);
        Subscribe(Client);
        Drain(Client);
        Assert.AreEqual(0, Scan(Client));

        Assert.AreEqual(WorldEditResult.Ok,
            WorldEdits.TryPickUp(_map, _registry, new float2(8, 8), 2f, cell, 0, true, false, out _, out _));

        Assert.AreEqual(1, Scan(Client));
        Assert.AreEqual(1, _scheduler.PendingCount(Client));
        Drain(Client);
        Assert.AreEqual(0, Scan(Client));
    }

    [Test]
    public void CorpsePlacementQueuesASnapshot()
    {
        Subscribe(Client);
        Drain(Client);
        Assert.AreEqual(0, Scan(Client));

        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(CellOf(10, 12)), new ObjectInstInfo(Vector3.zero, Meat, 1)));

        Assert.AreEqual(1, Scan(Client));
        Drain(Client);
        Assert.AreEqual(0, Scan(Client));
    }

    [Test]
    public void SeveralChangesBeforeTheNextScanQueueOneSnapshotWithTheLatestState()
    {
        Subscribe(Client);
        Drain(Client);
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(CellOf(2, 2)), new ObjectInstInfo(Vector3.zero, Meat, 1)));
        Assert.AreEqual(1, Scan(Client));
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(CellOf(4, 2)), new ObjectInstInfo(Vector3.zero, Meat, 1)));
        Assert.AreEqual(0, Scan(Client));
        Assert.AreEqual(1, _scheduler.PendingCount(Client));
        using var replica = new ChunkData();
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(replica, Receive(Client)));
        Assert.AreEqual(2, replica.Objects.Length);
        Assert.AreEqual(0, _scheduler.PendingCount(Client));
    }

    [Test]
    public void ChangeOnAnotherClientsSubscriptionDoesNotQueueForAClientWithoutIt()
    {
        Subscribe(Client);
        Drain(Client);
        const ulong other = 2UL;
        _subscriptions[other] = new Dictionary<long, ulong>();
        _scheduler.AddClient(other);
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(CellOf(2, 2)), new ObjectInstInfo(Vector3.zero, Meat, 1)));
        Assert.AreEqual(0, Scan(other));
        Assert.AreEqual(1, Scan(Client));
    }

    [Test]
    public void UnloadedChunkIsSentAgainWhenItIsLoadedAgain()
    {
        Subscribe(Client);
        Drain(Client);
        _scheduler.ChunkUnloaded(_key);
        Assert.IsFalse(_scheduler.WasSent(Client, _key));
        Assert.AreEqual(1, Scan(Client));
    }

    [Test]
    public void ChangedSubscriptionTokenForcesAFreshSnapshot()
    {
        Subscribe(Client, 1UL);
        Drain(Client);
        Assert.AreEqual(0, Scan(Client));
        Subscribe(Client, 2UL);
        Assert.AreEqual(1, _scheduler.PendingCount(Client));
    }

    [Test]
    public void CancelledSubscriptionDropsTheQueuedSnapshot()
    {
        Subscribe(Client);
        _scheduler.Cancel(Client, _key);
        _subscriptions[Client].Remove(_key);
        Assert.AreEqual(0, Drain(Client));
        Assert.AreEqual(0, _scheduler.PendingCount(Client));
    }

    private const int HeightBytes = ChunkData.TerrainCells * sizeof(float);

    private sealed class Receiver
    {
        public byte[] Current;
        public int Received;
        public int Completed;
        public long Bytes;
        public int FrameBytes;
    }

    private static void Absorb(Receiver receiver, byte[] packet, int length)
    {
        int total = System.BitConverter.ToInt32(packet, 24);
        int offset = System.BitConverter.ToInt32(packet, 28);
        int count = System.BitConverter.ToInt32(packet, 32);
        Assert.AreEqual(WorldSnapshotScheduler.HeaderSize + count, length);
        if (offset == 0)
        {
            receiver.Current = new byte[total];
            receiver.Received = 0;
        }
        Assert.AreEqual(receiver.Received, offset);
        System.Buffer.BlockCopy(packet, WorldSnapshotScheduler.HeaderSize, receiver.Current, offset, count);
        receiver.Received += count;
        receiver.Bytes += length;
        receiver.FrameBytes += length;
        if (receiver.Received == total) receiver.Completed++;
    }

    [Test]
    public void FirstSnapshotCarriesHeightsAndFollowUpWithUneditedHeightsDoesNot()
    {
        Subscribe(Client);
        byte[] first = Receive(Client);
        Assert.AreEqual(1, first[4]);
        Assert.GreaterOrEqual(first.Length, HeightBytes);

        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(CellOf(6, 6)), new ObjectInstInfo(Vector3.zero, Meat, 1)));
        Assert.AreEqual(1, Scan(Client));
        byte[] followUp = Receive(Client);
        Assert.AreEqual(0, followUp[4]);
        Assert.Less(followUp.Length, HeightBytes);
    }

    [Test]
    public void HeightEditOrNewSubscriptionSendsHeightsAgain()
    {
        Subscribe(Client);
        Receive(Client);
        Assert.IsTrue(_chunk.SetHeight(5, 3f));
        Assert.AreEqual(1, Scan(Client));
        byte[] edited = Receive(Client);
        Assert.AreEqual(1, edited[4]);
        using var replica = new ChunkData();
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(replica, edited, out bool terrain));
        Assert.IsTrue(terrain);
        Assert.AreEqual(3f, replica.HeightRaw[5]);

        Subscribe(Client, 2UL);
        Assert.AreEqual(1, Receive(Client)[4]);
    }

    [Test]
    public void SnapshotWithoutHeightsKeepsReplicaHeightsAndAppliesObjectsAndEdits()
    {
        Assert.IsTrue(_chunk.SetHeight(5, 3f));
        Subscribe(Client);
        Receive(Client);
        using var replica = new ChunkData();
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(replica, ChunkSnapshotCodec.Capture(_chunk)));
        replica.HeightRaw[9] = 11f;

        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(CellOf(6, 6)), new ObjectInstInfo(Vector3.zero, Meat, 1)));
        Assert.AreEqual(1, Scan(Client));
        byte[] objectsOnly = Receive(Client);
        Assert.AreEqual(0, objectsOnly[4]);

        Assert.IsTrue(ChunkSnapshotCodec.TryApply(replica, objectsOnly, out bool terrain));
        Assert.IsFalse(terrain);
        Assert.AreEqual(11f, replica.HeightRaw[9]);
        Assert.AreEqual(3f, replica.HeightRaw[5]);
        Assert.AreEqual(1, replica.Objects.Length);

        using var fresh = new ChunkData();
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(fresh, objectsOnly, out terrain));
        Assert.IsTrue(terrain);
        Assert.AreEqual(3f, fresh.HeightRaw[5]);
        Assert.IsTrue(fresh.HeightEdits.ContainsKey(5));
    }

    [Test]
    public void SnapshotValidationStillRejectsUnknownFlagsAndTruncatedPayloads()
    {
        byte[] full = ChunkSnapshotCodec.Capture(_chunk);
        byte[] light = ChunkSnapshotCodec.Capture(_chunk, false);
        using var target = new ChunkData();
        byte[] flags = (byte[])light.Clone();
        flags[4] = 2;
        Assert.IsFalse(ChunkSnapshotCodec.TryApply(target, flags));
        Assert.IsFalse(ChunkSnapshotCodec.TryApply(target, new[] { light[0], light[1], light[2], light[3], (byte)0 }));
        var truncated = new byte[light.Length - 1];
        System.Array.Copy(light, truncated, truncated.Length);
        Assert.IsFalse(ChunkSnapshotCodec.TryApply(target, truncated));
        byte[] nan = (byte[])full.Clone();
        System.BitConverter.GetBytes(float.NaN).CopyTo(nan, 5 + 40);
        Assert.IsFalse(ChunkSnapshotCodec.TryApply(target, nan));
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(target, full));
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(target, light));
    }

    [Test]
    public void ByteBudgetSharesFramesFairlyAndDeliversEveryQueuedChunk()
    {
        const int Budget = 16384;
        const ulong second = 2UL;
        var scheduler = new WorldSnapshotScheduler(_ => _chunk, _ => _chunk, (client, key) => 1UL);
        scheduler.AddClient(Client);
        scheduler.AddClient(second);
        for (int i = 0; i < 200; i++) scheduler.Request(Client, Position2Int.Pack(i, 0));
        scheduler.Request(second, _key);
        var receivers = new Dictionary<ulong, Receiver> { [Client] = new Receiver(), [second] = new Receiver() };
        System.Action<ulong, byte[], int> send = (client, packet, length) => Absorb(receivers[client], packet, length);

        int frames = 0;
        int secondDoneAt = -1;
        while (scheduler.PendingCount(Client) > 0 || scheduler.PendingCount(second) > 0)
        {
            Assert.Less(frames, 2000);
            receivers[Client].FrameBytes = 0;
            receivers[second].FrameBytes = 0;
            int spent = scheduler.Pump(Budget, _packet, send);
            frames++;
            Assert.LessOrEqual(spent, Budget);
            Assert.AreEqual(spent, receivers[Client].FrameBytes + receivers[second].FrameBytes);
            if (frames == 1) Assert.Greater(receivers[second].FrameBytes, 0);
            if (secondDoneAt < 0 && receivers[second].Completed == 1) secondDoneAt = frames;
        }

        Assert.AreEqual(200, receivers[Client].Completed);
        Assert.AreEqual(1, receivers[second].Completed);
        Assert.Greater(secondDoneAt, 0);
        Assert.LessOrEqual(secondDoneAt, 6);
        Assert.Greater(frames, 100);
    }
}
