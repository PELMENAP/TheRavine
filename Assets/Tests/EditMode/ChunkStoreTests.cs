using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEngine;
using Unity.Collections;

public class ChunkStoreTests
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
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkStore", flags).SetValue(map, _store);
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(map, new ChunkGenerationSettings { chunkPoolCapacity = 0 });
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        chunks[saved] = new ChunkData();
        chunks[unsaved] = new ChunkData();
        try
        {
            WorldAuthority.SetReplicaSession(true);
            Assert.IsTrue(map.ApplyChunkSnapshot(saved, snapshot));
            Assert.IsTrue(map.ApplyChunkSnapshot(unsaved, snapshot));
            typeof(MapGenerator).GetMethod("SaveModifiedChunks", flags).Invoke(map, new object[] { true });
            map.UnloadChunk(saved);
            WorldAuthority.SetReplicaSession(false);
            map.BreakUp(null);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(FileOf(saved)));
            Assert.IsFalse(File.Exists(FileOf(unsaved)));
        }
        finally
        {
            WorldAuthority.SetReplicaSession(false);
            if (chunks.TryRemove(unsaved, out var remaining)) remaining.Dispose();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void AuthoritativeCheckpointPersistsModifiedChunk()
    {
        long key = Position2Int.Pack(8, 9);
        var go = new GameObject("authoritative chunk checkpoint");
        var map = go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkStore", flags).SetValue(map, _store);
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        chunks[key] = _source;
        try
        {
            WorldAuthority.SetReplicaSession(false);
            Assert.IsTrue(_source.TryAddObject(200, Info(2)));
            typeof(MapGenerator).GetMethod("SaveModifiedChunks", flags).Invoke(map, new object[] { true });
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
    public void WorldSnapshotRejectsOldRevisionAndSubscriptionBeforeChangingChunk()
    {
        long key = Position2Int.Pack(0, 0);
        var go = new GameObject("world snapshot test");
        var map = go.AddComponent<MapGenerator>();
        var field = typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic);
        var chunks = (LongDictionary<ChunkData>)field.GetValue(map);
        try
        {
            Assert.IsTrue(_source.TryAddObject(200, Info(2)));
            Assert.IsTrue(_restored.TryAddObject(10, Info(1)));
            byte[] baseline = ChunkSnapshotCodec.Capture(_source);
            chunks[key] = _restored;
            Assert.IsFalse(FireSnapshotStream.ApplyReceivedWorldSnapshot(map, key, 1, 2, 4, true, 3, baseline));
            Assert.IsFalse(FireSnapshotStream.ApplyReceivedWorldSnapshot(map, key, 2, 2, 2, true, 3, baseline));
            Assert.IsTrue(_restored.TryGetObject(10, out _));
            Assert.IsTrue(FireSnapshotStream.ApplyReceivedWorldSnapshot(map, key, 2, 2, 4, true, 3, baseline));
            Assert.IsFalse(_restored.TryGetObject(10, out _));
            Assert.IsTrue(_restored.TryGetObject(200, out _));
        }
        finally
        {
            chunks.TryRemove(key, out _);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void WorldSnapshotQueueDeduplicatesRefreshAndRetainsEditsDuringDelivery()
    {
        long key = Position2Int.Pack(0, 0);
        var go = new GameObject("world snapshot queue test");
        var map = go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_source, (byte)0);
        chunks[key] = _source;
        var stream = new FireSnapshotStream(map);
        var type = typeof(FireSnapshotStream);
        var subscribers = (System.Collections.Generic.Dictionary<ulong, System.Collections.Generic.Dictionary<long, ulong>>)
            type.GetField("_subscribers", flags).GetValue(stream);
        var queue = (System.Collections.Generic.Queue<(ulong Client, long Chunk)>)type.GetField("_worldQueue", flags).GetValue(stream);
        var first = new System.Collections.Generic.Dictionary<long, ulong>();
        var second = new System.Collections.Generic.Dictionary<long, ulong>();
        subscribers[1] = first;
        subscribers[2] = second;
        var subscribe = type.GetMethod("UpdateWorldSubscription", flags);
        var begin = type.GetMethod("BeginWorldSnapshot", flags);
        var build = type.GetMethod("BuildWorldPacket", flags);
        var outgoing = type.GetField("_worldOutgoing", flags);
        try
        {
            subscribe.Invoke(stream, new object[] { 1UL, key, 1UL, first });
            subscribe.Invoke(stream, new object[] { 1UL, key, 1UL, first });
            Assert.AreEqual(1, queue.Count);
            begin.Invoke(stream, null);
            var baseline = (byte[])outgoing.GetValue(stream);
            Assert.Greater(baseline.Length, 8192);
            object[] packetArgs = { 0UL, 0 };
            Assert.IsTrue((bool)build.Invoke(stream, packetArgs));
            Assert.AreEqual(1UL, packetArgs[0]);
            subscribe.Invoke(stream, new object[] { 1UL, key, 1UL, first });
            Assert.AreEqual(0, queue.Count);
            subscribe.Invoke(stream, new object[] { 2UL, key, 1UL, second });
            Assert.IsTrue(_source.TryAddObject(200, Info(2)));
            type.GetMethod("QueueWorldSnapshotsForEdit", flags).Invoke(stream, new object[] { key });
            Assert.AreEqual(2, queue.Count);
            Assert.AreEqual(2UL, queue.Peek().Client);
            while (outgoing.GetValue(stream) != null) Assert.IsTrue((bool)build.Invoke(stream, packetArgs));
            begin.Invoke(stream, null);
            Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, (byte[])outgoing.GetValue(stream)));
            Assert.IsTrue(_restored.TryGetObject(200, out _));
            while (outgoing.GetValue(stream) != null) Assert.IsTrue((bool)build.Invoke(stream, packetArgs));
            begin.Invoke(stream, null);
            Assert.IsTrue(ChunkSnapshotCodec.TryApply(_restored, (byte[])outgoing.GetValue(stream)));
            Assert.IsTrue(_restored.TryGetObject(200, out _));
            while (outgoing.GetValue(stream) != null) Assert.IsTrue((bool)build.Invoke(stream, packetArgs));
            subscribe.Invoke(stream, new object[] { 1UL, key, 1UL, first });
            Assert.AreEqual(0, queue.Count);
            subscribe.Invoke(stream, new object[] { 1UL, key, 2UL, first });
            Assert.AreEqual(1, queue.Count);
        }
        finally
        {
            stream.Dispose();
            chunks.TryRemove(key, out _);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void RestoredChunkKeepsObjectsOccupancyAndLevels()
    {
        long key = Position2Int.Pack(3, -2);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_source.TryAddObject(200, Info(2), new[] { 201, 202 }));
        Assert.IsTrue(_source.TryAddObject(300, Info(3), default, 2));
        Assert.IsTrue(_source.TryAddObject(400, Info(4)));
        Assert.IsTrue(_source.RemoveObject(10));

        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));

        Assert.AreEqual(_source.Objects.Length, _restored.Objects.Length);
        for (int i = 0; i < _source.Objects.Length; i++)
        {
            ObjectInstInfo expected = _source.Objects[i];
            ObjectInstInfo actual = _restored.Objects[i];
            Assert.AreEqual(expected.PrefabID, actual.PrefabID);
            Assert.AreEqual(expected.Position, actual.Position);
            Assert.AreEqual(expected.Amount, actual.Amount);
            Assert.AreEqual(expected.PrimaryIdx, actual.PrimaryIdx);
            Assert.AreEqual(expected.SecondaryCount, actual.SecondaryCount);
        }

        Assert.AreEqual(2, _restored.LevelsAt(300));
        Assert.IsTrue(_restored.HasLevelAt(300, 1));
        Assert.IsTrue(_restored.HasLevelAt(201, 0));
        Assert.IsFalse(_restored.NeedsSave);
    }

    [Test]
    public void EcologyAndCorpsesRoundTrip()
    {
        long key = Position2Int.Pack(3, -2);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_source.TryAddObject(20, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.75f, Depletion = 0.3f, SoilEnergy = 12.5f };
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 10, Energy = 2.5f, TabooColony = 8,
            StrainId = 42, LineageId = 99, Codons = new ushort[] { 1, 7, 42 } });
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 20, Energy = 4f });

        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));
        var ecology = _restored.Ecology;
        Assert.AreEqual(0.75f, ecology.Fertility);
        Assert.AreEqual(0.3f, ecology.Depletion);
        Assert.AreEqual(12.5f, ecology.SoilEnergy);
        Assert.AreEqual(2, ecology.Corpses.Count);
        Assert.AreEqual(10, ecology.Corpses[0].Cell);
        Assert.AreEqual(2.5f, ecology.Corpses[0].Energy);
        Assert.AreEqual(8, ecology.Corpses[0].TabooColony);
        Assert.AreEqual(42UL, ecology.Corpses[0].StrainId);
        Assert.AreEqual(99UL, ecology.Corpses[0].LineageId);
        CollectionAssert.AreEqual(new ushort[] { 1, 7, 42 }, ecology.Corpses[0].Codons);
        Assert.IsNull(ecology.Corpses[1].Codons);
    }

    [Test]
    public void LegacyChunkHasDefaultEcology()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] current = File.ReadAllBytes(FileOf(key));
        Array.Resize(ref current, current.Length - 16);
        BitConverter.GetBytes(5).CopyTo(current, 4);
        File.WriteAllBytes(FileOf(key), current);
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.IsNull(_restored.Ecology);
    }

    [Test]
    public void LoadedEcologyRestoresIndexOnce()
    {
        long key = Position2Int.Pack(0, 0);
        var go = new GameObject("ecology restore test");
        var map = go.AddComponent<MapGenerator>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var meat = ScriptableObject.CreateInstance<ObjectInfo>();
        var mapDataField = typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic);
        var chunks = (LongDictionary<ChunkData>)mapDataField.GetValue(map);
        try
        {
            meat.EditorAssignId(1);
            typeof(ObjectInfo).GetField("isFood", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(meat, true);
            typeof(ObjectInfo).GetField("foodKind", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(meat, FoodKind.Meat);
            catalog.objectInfos.Add(meat);
            catalog.Rebuild();
            Assert.IsTrue(_source.TryAddObject(10, Info(1)));
            Assert.IsTrue(_source.TryAddObject(20, Info(1)));
            _source.Ecology = new ChunkEcology { Fertility = 0.75f, Depletion = 0.3f, SoilEnergy = 12.5f };
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 10, Energy = 2.5f, TabooColony = 8,
                StrainId = 42, LineageId = 99, Codons = new ushort[] { 1, 7, 42 } });
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 20, Energy = 4f });
            Assert.IsTrue(_store.TrySave(key, _source));
            Assert.IsTrue(_store.TryRestore(key, _restored, 0L, catalog));
            chunks[key] = _restored;
            var index = new ChunkFoodIndex(map, catalog);
            map.BindChunkEcology(index.CaptureChunk, index.RestoreLoadedChunk);
            index.RestoreLoadedChunk(key);
            index.SumEnergy(out _, out float corpseEnergy, out float soilEnergy);
            Assert.AreEqual(6.5f, corpseEnergy);
            Assert.AreEqual(12.5f, soilEnergy);
            index.CaptureChunk(key, _restored);
            Assert.AreEqual(2, _restored.Ecology.Corpses.Count);
            var infected = _restored.Ecology.Corpses.Find(c => c.Cell == 10);
            Assert.AreEqual(2.5f, infected.Energy);
            Assert.AreEqual(8, infected.TabooColony);
            CollectionAssert.AreEqual(new ushort[] { 1, 7, 42 }, infected.Codons);
            Assert.IsNull(_restored.Ecology.Corpses.Find(c => c.Cell == 20).Codons);
        }
        finally
        {
            chunks.TryRemove(key, out _);
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(catalog);
            UnityEngine.Object.DestroyImmediate(meat);
            ChunkData.SetFoodTable(null);
        }
    }

    [Test]
    public void LoadedEcologyWaitsForFoodCatalog()
    {
        long key = Position2Int.Pack(0, 0);
        var go = new GameObject("delayed ecology restore test");
        var map = go.AddComponent<MapGenerator>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var meat = ScriptableObject.CreateInstance<ObjectInfo>();
        var mapDataField = typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic);
        var chunks = (LongDictionary<ChunkData>)mapDataField.GetValue(map);
        try
        {
            Assert.IsTrue(_source.TryAddObject(10, Info(1)));
            _source.Ecology = new ChunkEcology { Fertility = 0.75f, Depletion = 0.3f, SoilEnergy = 12.5f };
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 10, Energy = 2.5f, TabooColony = 8,
                StrainId = 42, LineageId = 99, Codons = new ushort[] { 1, 7, 42 } });
            Assert.IsTrue(_store.TrySave(key, _source));
            Assert.IsTrue(_store.TryRestore(key, _restored));
            chunks[key] = _restored;
            var index = new ChunkFoodIndex(map, catalog);
            map.BindChunkEcology(index.CaptureChunk, index.RestoreLoadedChunk);
            Assert.IsTrue(_restored.EcologyPending);
            Assert.AreEqual(1, _restored.Ecology.Corpses.Count);

            meat.EditorAssignId(1);
            typeof(ObjectInfo).GetField("isFood", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(meat, true);
            typeof(ObjectInfo).GetField("foodKind", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(meat, FoodKind.Meat);
            catalog.objectInfos.Add(meat);
            catalog.Rebuild();
            index.RestoreLoadedChunk(key);
            Assert.IsFalse(_restored.EcologyPending);
            index.SumEnergy(out _, out float corpseEnergy, out float soilEnergy);
            Assert.AreEqual(2.5f, corpseEnergy);
            Assert.AreEqual(12.5f, soilEnergy);
            index.CaptureChunk(key, _restored);
            Assert.AreEqual(8, _restored.Ecology.Corpses[0].TabooColony);
            CollectionAssert.AreEqual(new ushort[] { 1, 7, 42 }, _restored.Ecology.Corpses[0].Codons);
        }
        finally
        {
            chunks.TryRemove(key, out _);
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(catalog);
            UnityEngine.Object.DestroyImmediate(meat);
            ChunkData.SetFoodTable(null);
        }
    }

    [Test]
    public void CheckpointPersistsSoilWithoutWorldEdits()
    {
        var go = new GameObject("ecology checkpoint test");
        var map = go.AddComponent<MapGenerator>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        var oldRules = (SimulationRules)typeof(SimulationRules).GetField("_active", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        var mapDataField = typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic);
        var storeField = typeof(MapGenerator).GetField("chunkStore", BindingFlags.Instance | BindingFlags.NonPublic);
        var save = typeof(MapGenerator).GetMethod("SaveModifiedChunks", BindingFlags.Instance | BindingFlags.NonPublic);
        var chunks = (LongDictionary<ChunkData>)mapDataField.GetValue(map);
        long key = Position2Int.Pack(0, 0);
        try
        {
            typeof(SimulationRules).GetField("soilReturnFraction", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, 1f);
            SimulationRules.Bind(rules);
            chunks[key] = _source;
            storeField.SetValue(map, _store);
            var index = new ChunkFoodIndex(map, catalog);
            map.BindChunkEcology(index.CaptureChunk, index.RestoreLoadedChunk);
            Assert.IsFalse(_source.NeedsSave);
            Assert.AreEqual(12f, index.ReturnToSoil(1f, 1f, 12f));
            Assert.IsTrue(_source.NeedsSave);
            save.Invoke(map, new object[] { true });
            Assert.IsFalse(_source.NeedsSave);
            Assert.IsTrue(_store.TryRestore(key, _restored));
            Assert.AreEqual(12f, _restored.Ecology.SoilEnergy);
        }
        finally
        {
            chunks.TryRemove(key, out _);
            storeField.SetValue(map, null);
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(catalog);
            SimulationRules.Bind(oldRules);
            UnityEngine.Object.DestroyImmediate(rules);
        }
    }

    [Test]
    public void InvalidEcologyCountsAreRejected()
    {
        long key = Position2Int.Pack(0, 0);
        _source.Ecology = new ChunkEcology();
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 2, Energy = 3f, Codons = new ushort[] { 5 } });
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        byte[] bad = (byte[])good.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(bad, bad.Length - 6);
        AssertRestoreRefused(key, bad, "payload length");
        bad = (byte[])good.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(bad, bad.Length - 38);
        AssertRestoreRefused(key, bad, "corpse count");
    }

    [Test]
    public void SnapshotFromAnotherSeedIsIgnored()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(5, Info(1)));
        Assert.IsTrue(_store.TrySave(key, _source));

        var otherSeedStore = ChunkStore.ForWorld(_worldId, Seed + 1);

        Assert.IsFalse(otherSeedStore.TryRestore(key, _restored));
        Assert.AreEqual(0, _restored.Objects.Length);
    }

    private string FileOf(long key) =>
        Path.Combine(ChunkStore.DirectoryFor(_worldId), $"{Position2Int.GetX(key)}_{Position2Int.GetY(key)}.chunk");

    private static int IndexOf(byte[] data, float value)
    {
        byte[] pattern = BitConverter.GetBytes(value);
        for (int i = 0; i <= data.Length - pattern.Length; i++)
        {
            bool match = true;
            for (int k = 0; k < pattern.Length && match; k++)
                match = data[i + k] == pattern[k];
            if (match) return i;
        }
        return -1;
    }

    private void AssertRestoreRefused(long key, byte[] data, string what)
    {
        File.WriteAllBytes(FileOf(key), data);
        Assert.IsFalse(_store.TryRestore(key, _restored), what);
        Assert.AreEqual(0, _restored.Objects.Length, what);
        Assert.AreEqual(0, _restored.HeightEdits.Count(), what);
    }

    [Test]
    public void NonFiniteObjectPositionIsRejected()
    {
        long key = Position2Int.Pack(1, 1);
        Assert.IsTrue(_source.TryAddObject(10, new ObjectInstInfo(new Vector3(777f, 888f, -999f), 5, 1)));
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        foreach (float coord in new[] { 777f, 888f, -999f })
        {
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                byte[] data = (byte[])good.Clone();
                int at = IndexOf(data, coord);
                Assert.GreaterOrEqual(at, 0);
                BitConverter.GetBytes(bad).CopyTo(data, at);
                AssertRestoreRefused(key, data, $"{coord} -> {bad}");
            }
        }

        File.WriteAllBytes(FileOf(key), good);
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(1, _restored.Objects.Length);
    }

    [Test]
    public void NonFiniteTerrainEditHeightIsRejected()
    {
        long key = Position2Int.Pack(2, 1);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.HeightEdits[20] = 12345.5f;
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            byte[] data = (byte[])good.Clone();
            int at = IndexOf(data, 12345.5f);
            Assert.GreaterOrEqual(at, 0);
            BitConverter.GetBytes(bad).CopyTo(data, at);
            AssertRestoreRefused(key, data, $"height -> {bad}");
        }

        File.WriteAllBytes(FileOf(key), good);
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(12345.5f, _restored.HeightEdits[20]);
    }

    [Test]
    public void ObjectsMissingFromTheCatalogAreSkipped()
    {
        long key = Position2Int.Pack(3, 1);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_source.TryAddObject(20, Info(2)));
        Assert.IsTrue(_source.TryAddObject(30, Info(60000)));
        Assert.IsTrue(_store.TrySave(key, _source));

        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        try
        {
            info.EditorAssignId(1);
            catalog.objectInfos.Add(info);
            catalog.Rebuild();

            Assert.IsTrue(_store.TryRestore(key, _restored, 0L, catalog));

            Assert.AreEqual(1, _restored.Objects.Length);
            Assert.AreEqual(1, _restored.Objects[0].PrefabID);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(catalog);
            UnityEngine.Object.DestroyImmediate(info);
        }
    }

    [Test]
    public void OversizedFileIsRejectedWithoutReading()
    {
        long key = Position2Int.Pack(4, 1);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        var padded = new byte[80 + ChunkData.TotalCells * (64L + 8L + 32L + 2L * 96L) + 1];
        Array.Copy(good, padded, good.Length);
        AssertRestoreRefused(key, padded, "padded");

        File.WriteAllBytes(FileOf(key), good);
        Assert.IsTrue(_store.TryRestore(key, _restored));
    }

    [Test]
    public void RandomTailsAfterAValidHeaderNeverThrow()
    {
        long key = Position2Int.Pack(5, 1);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        const int headerBytes = 45;

        var rng = new System.Random(4321);
        for (int i = 0; i < 200; i++)
        {
            var data = new byte[headerBytes + rng.Next(0, 600)];
            Array.Copy(good, data, headerBytes);
            var tail = new byte[data.Length - headerBytes];
            rng.NextBytes(tail);
            tail.CopyTo(data, headerBytes);

            File.WriteAllBytes(FileOf(key), data);
            Assert.DoesNotThrow(() => _store.TryRestore(key, _restored), $"iteration {i}");
            _restored.ClearObjects();
        }
    }

    [Test]
    public void PreRavineFileIsReadOnlyInTheValley()
    {
        var ravine = new RavineProfile(1000f, 100f, 5000f);
        var store = ChunkStore.ForWorld(_worldId, Seed, ravine);
        long valley = Position2Int.Pack(0, 2);
        long plateau = Position2Int.Pack(0, 20);

        foreach (long key in new[] { valley, plateau })
        {
            Assert.IsTrue(_source.TryAddObject(5, Info(1)));
            Assert.IsTrue(store.TrySave(key, _source));
            byte[] data = File.ReadAllBytes(FileOf(key));
            BitConverter.GetBytes(4).CopyTo(data, 4);
            File.WriteAllBytes(FileOf(key), data);
            _source.ClearObjects();
        }

        Assert.IsTrue(store.TryRestore(valley, _restored));
        _restored.ClearObjects();
        Assert.AreEqual(0, store.PeekErosionEpoch(plateau));
        Assert.IsFalse(store.TryRestore(plateau, _restored));
        Assert.AreEqual(0, _restored.Objects.Length);
    }
}
