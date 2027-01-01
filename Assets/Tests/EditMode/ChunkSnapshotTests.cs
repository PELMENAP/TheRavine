using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using UnityEngine;

[Category("Regression")]
public class ChunkSnapshotTests
{
    private const int Seed = 42;
    private string _worldId;
    private ChunkStore _store;
    private ChunkData _source;
    private ChunkData _restored;

    [SetUp]
    public void SetUp()
    {
        _worldId  = "chunk_store_test_" + Guid.NewGuid().ToString("N");
        _store    = ChunkStore.ForWorld(_worldId, Seed);
        _source   = new ChunkData();
        _restored = new ChunkData();
    }

    [TearDown]
    public void TearDown()
    {
        _source.Dispose();
        _restored.Dispose();
        Directory.Delete(WorldRegistry.GetWorldDirectory(_worldId), true);
    }

    private static ObjectInstInfo Info(int prefab) => new ObjectInstInfo(new Vector3(prefab, 0.5f, -prefab), prefab, prefab * 3);

    private string FileOf(long key) =>
        Path.Combine(ChunkStore.DirectoryFor(_worldId), $"{Position2Int.GetX(key)}_{Position2Int.GetY(key)}.chunk");

    [Test]
    public void FullHeightReplacementWithoutEditsInvalidatesRange()
    {
        Assert.AreEqual(0f, _restored.TerrainRange().x);
        _source.HeightRaw[0] = -3f;
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, ChunkSnapshotCodec.Capture(_source)));
        Assert.AreEqual(-3f, _restored.TerrainRange().x);
    }

    [Test]
    public void SnapshotWithoutAppearanceFieldUsesTheDefaultSentinel()
    {
        var info = Info(21);
        info.AppearanceId = 3;
        Assert.IsTrue(_source.TryAddObject(10, in info));
        byte[] current = ChunkSnapshotCodec.Capture(_source, includeHeights: false);
        const int appearanceOffset = 5 + 4 + 4 + 4 + 12 + 4 + 4 + 4 + 3;
        byte[] legacy = current[..appearanceOffset];
        legacy[4] = 0;
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, legacy));
        Assert.AreEqual(0, _restored.Objects[0].AppearanceId);
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, current));
        Assert.AreEqual(3, _restored.Objects[0].AppearanceId);
    }

    [Test]
    public void FailedPacketLeavesNoObjectsOrHeightEditsInTheNextDecode()
    {
        using var staged = new ChunkData();
        Assert.IsTrue(_source.SetHeight(7, 9f));
        Assert.IsTrue(_source.TryAddObject(12, Info(1)));
        Assert.IsTrue(_restored.TryAddObject(20, Info(2)));
        var bad = ChunkSnapshotCodec.Capture(_source, false);
        Array.Resize(ref bad, bad.Length + 1);
        Assert.IsFalse(ChunkSnapshotCodec.TryApply(_restored, bad, staged, out _));
        Assert.IsTrue(_restored.TryGetObject(20, out _));
        Assert.AreEqual(0f, _restored.HeightRaw[7]);
        _source.ClearObjects();
        _source.HeightEdits.Clear();
        Assert.IsTrue(_source.TryAddObject(12, Info(3)));
        var good = ChunkSnapshotCodec.Capture(_source, false);
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, good, staged, out bool changed));
        Assert.IsFalse(changed);
        Assert.AreEqual(0, _restored.HeightEdits.Count);
        Assert.IsTrue(_restored.TryGetObject(12, out var placed));
        Assert.AreEqual(3, placed.PrefabID);
    }

    [Test]
    public void RemoteSnapshotsNeverPersistOverLocalChunksDuringCheckpointUnloadOrShutdown()
    {
        long saved = Position2Int.Pack(3, 5), unsaved = Position2Int.Pack(4, 5);
        Assert.IsTrue(_restored.TryAddObject(10, Info(1)));
        Assert.IsTrue(_store.TrySave(saved, _restored));
        byte[] before = File.ReadAllBytes(FileOf(saved));
        Assert.IsTrue(_source.TryAddObject(20, Info(2)));
        byte[] snapshot = ChunkSnapshotCodec.Capture(_source);
        var go = new GameObject("replica chunk persistence");
        var map = go.AddComponent<MapGenerator>();
        map.SetTestStore(_store);
        map.SetTestSettings(new ChunkGenerationSettings { chunkPoolCapacity = 0 });
        var chunks = map.TestChunks;
        chunks[saved] = new ChunkData();
        chunks[unsaved] = new ChunkData();
        try
        {
            WorldAuthority.SetReplicaSession(true);
            Assert.IsTrue(map.ApplyChunkSnapshot(saved, snapshot));
            Assert.IsTrue(map.ApplyChunkSnapshot(unsaved, snapshot));
            map.SaveModifiedChunks(true);
            map.UnloadChunk(saved);
            WorldAuthority.SetReplicaSession(false);
            map.BreakUp();
            CollectionAssert.AreEqual(before, File.ReadAllBytes(FileOf(saved)));
            Assert.IsFalse(File.Exists(FileOf(unsaved)));
        }
        finally
        {
            if (chunks.TryRemove(unsaved, out var remaining)) remaining.Dispose();
            DestroyMap(go, map);
            WorldAuthority.SetReplicaSession(false);
        }
    }

    private static void DestroyMap(GameObject go, MapGenerator map)
    {
        typeof(MapGenerator).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(map, null);
        UnityEngine.Object.DestroyImmediate(go);
    }

    [Test]
    public void AuthoritativeCheckpointPersistsModifiedChunk()
    {
        long key = Position2Int.Pack(8, 9);
        var go = new GameObject("authoritative chunk checkpoint");
        var map = go.AddComponent<MapGenerator>();
        map.SetTestStore(_store);
        var chunks = map.TestChunks;
        chunks[key] = _source;
        try
        {
            WorldAuthority.SetReplicaSession(false);
            Assert.IsTrue(_source.TryAddObject(200, Info(2)));
            map.SaveModifiedChunks(true);
            Assert.IsTrue(_store.TryRestore(key, _restored));
            Assert.IsTrue(_restored.TryGetObject(200, out var item));
            Assert.AreEqual(2, item.PrefabID);
        }
        finally
        {
            chunks.TryRemove(key, out _);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void SnapshotReplacesObjectsFootprintsLevelsAndTerrainAtomically()
    {
        Assert.IsTrue(_source.TryAddObject(200, Info(2), new[] { 201, 202 }, 2));
        Assert.IsTrue(_source.TryAddObject(300, Info(3), default, 1, 1));
        Assert.IsTrue(_source.SetHeight(200, 17f));
        Assert.IsTrue(_restored.TryAddObject(10, Info(1)));
        Assert.IsTrue(_restored.SetHeight(10, 5f));
        byte[] snapshot = ChunkSnapshotCodec.Capture(_source);
        var truncated = new byte[snapshot.Length - 1];
        Array.Copy(snapshot, truncated, truncated.Length);
        Assert.IsFalse(ChunkSnapshotCodec.TryApply(_restored, truncated));
        Assert.IsTrue(_restored.TryGetObject(10, out _));
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, snapshot));
        Assert.IsFalse(_restored.TryGetObject(10, out _));
        Assert.IsTrue(_restored.TryGetObject(201, out var footprint));
        Assert.AreEqual(2, footprint.PrefabID);
        Assert.IsTrue(_restored.TryGetObject(300, 1, out var elevated));
        Assert.AreEqual(3, elevated.PrefabID);
        Assert.AreEqual(17f, _restored.HeightRaw[200]);
        Assert.AreEqual(0f, _restored.HeightRaw[10]);
        Assert.IsFalse(_restored.HeightEdits.ContainsKey(10));
    }

    [Test]
    public void HeightEditsMergeOnceAndFullSnapshotsReplaceThem()
    {
        Assert.IsTrue(_restored.SetHeight(5, 15f));
        for (int i = 0; i < 32; i++) Assert.IsTrue(_source.SetHeight(100 + i, 1f + i));
        var delta = ChunkSnapshotCodec.Capture(_source, includeHeights: false);
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, delta, out bool changed));
        Assert.IsTrue(changed);
        Assert.AreEqual(15f, _restored.HeightRaw[5]);
        Assert.AreEqual(33, _restored.HeightEdits.Count);
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, delta, out changed));
        Assert.IsFalse(changed);

        Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, ChunkSnapshotCodec.Capture(_source)));
        Assert.IsFalse(_restored.HeightEdits.ContainsKey(5));
        Assert.AreEqual(32, _restored.HeightEdits.Count);
        for (int i = 0; i < 32; i++) Assert.AreEqual(1f + i, _restored.HeightEdits[100 + i]);
    }

    [Test]
    public void WorldSnapshotRejectsOldRevisionAndSubscriptionBeforeChangingChunk()
    {
        long key = Position2Int.Pack(0, 0);
        var go = new GameObject("world snapshot test");
        var map = go.AddComponent<MapGenerator>();
        var chunks = map.TestChunks;
        try
        {
            Assert.IsTrue(_source.TryAddObject(200, Info(2)));
            Assert.IsTrue(_restored.TryAddObject(10, Info(1)));
            byte[] baseline = ChunkSnapshotCodec.Capture(_source);
            chunks[key] = _restored;
            Assert.IsFalse(WorldSnapshotStream.ApplyReceivedWorldSnapshot(map, key, 1, 2, 4, true, 3, baseline));
            Assert.IsFalse(WorldSnapshotStream.ApplyReceivedWorldSnapshot(map, key, 2, 2, 2, true, 3, baseline));
            Assert.IsTrue(_restored.TryGetObject(10, out _));
            Assert.IsTrue(WorldSnapshotStream.ApplyReceivedWorldSnapshot(map, key, 2, 2, 4, true, 3, baseline));
            Assert.IsFalse(_restored.TryGetObject(10, out _));
            Assert.IsTrue(_restored.TryGetObject(200, out _));
        }
        finally
        {
            chunks.TryRemove(key, out _);
            DestroyMap(go, map);
        }
    }

    private static void Absorb(byte[] packet, int length, ref byte[] current, ref int received, System.Collections.Generic.List<byte[]> done)
    {
        int total = BitConverter.ToInt32(packet, 24);
        int offset = BitConverter.ToInt32(packet, 28);
        int count = BitConverter.ToInt32(packet, 32);
        Assert.AreEqual(WorldSnapshotScheduler.HeaderSize + count, length);
        if (offset == 0)
        {
            current = new byte[total];
            received = 0;
        }
        Assert.AreEqual(received, offset);
        Buffer.BlockCopy(packet, WorldSnapshotScheduler.HeaderSize, current, offset, count);
        received += count;
        if (received != total) return;
        done.Add(current);
        current = null;
    }

    [Test]
    public void WorldSnapshotQueueDeduplicatesRefreshAndRetainsEditsDuringDelivery()
    {
        long key = Position2Int.Pack(0, 0);
        var go = new GameObject("world snapshot queue test");
        var map = go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var chunks = map.TestChunks;
        _source.DetailLevel = 0;
        chunks[key] = _source;
        var subscriptions = new SnapshotSubscriptions(map);
        var stream = new WorldSnapshotStream(map, subscriptions);
        var world = (WorldSnapshotScheduler)typeof(WorldSnapshotStream).GetField("_world", flags).GetValue(stream);
        subscriptions.AddClient(1UL);
        subscriptions.AddClient(2UL);
        var first = subscriptions.Subscribers[1UL];
        var second = subscriptions.Subscribers[2UL];
        var packet = new byte[WorldSnapshotScheduler.PacketSize];
        var firstPayloads = new System.Collections.Generic.List<byte[]>();
        var secondPayloads = new System.Collections.Generic.List<byte[]>();
        byte[] current = null;
        int received = 0;
        try
        {
            Assert.IsTrue(subscriptions.Register(1UL, key, 1UL));
            Assert.IsTrue(subscriptions.Register(1UL, key, 1UL));
            Assert.AreEqual(1, world.PendingCount(1UL));
            int length = world.BuildPacket(1UL, packet);
            Assert.Greater(length, 0);
            Assert.Greater(BitConverter.ToInt32(packet, 24), 8192);
            Absorb(packet, length, ref current, ref received, firstPayloads);
            Assert.IsTrue(subscriptions.Register(1UL, key, 1UL));
            Assert.AreEqual(1, world.PendingCount(1UL));
            Assert.IsTrue(subscriptions.Register(2UL, key, 1UL));
            Assert.IsTrue(_source.TryAddObject(200, Info(2)));
            Assert.AreEqual(1, world.Scan(1UL, first));
            Assert.AreEqual(0, world.Scan(2UL, second));
            Assert.AreEqual(2, world.PendingCount(1UL));
            Assert.AreEqual(1, world.PendingCount(2UL));
            while ((length = world.BuildPacket(1UL, packet)) > 0) Absorb(packet, length, ref current, ref received, firstPayloads);
            Assert.AreEqual(2, firstPayloads.Count);
            Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, firstPayloads[0]));
            Assert.IsFalse(_restored.TryGetObject(200, out _));
            Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, firstPayloads[1]));
            Assert.IsTrue(_restored.TryGetObject(200, out _));
            while ((length = world.BuildPacket(2UL, packet)) > 0) Absorb(packet, length, ref current, ref received, secondPayloads);
            Assert.AreEqual(1, secondPayloads.Count);
            Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, secondPayloads[0]));
            Assert.IsTrue(_restored.TryGetObject(200, out _));
            Assert.IsTrue(subscriptions.Register(1UL, key, 1UL));
            Assert.AreEqual(0, world.PendingCount(1UL));
            Assert.IsTrue(subscriptions.Register(1UL, key, 2UL));
            Assert.AreEqual(1, world.PendingCount(1UL));
        }
        finally
        {
            stream.Dispose();
            subscriptions.Dispose();
            chunks.TryRemove(key, out _);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
