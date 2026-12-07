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

public class ChunkEvictionTests
{
    private const int Seed = 42;
    private string _worldId;
    private ChunkStore _store;
    private ChunkData _restored;

    [SetUp]
    public void SetUp()
    {
        _worldId  = "chunk_store_test_" + Guid.NewGuid().ToString("N");
        _store    = ChunkStore.ForWorld(_worldId, Seed);
        _restored = new ChunkData();
    }

    [TearDown]
    public void TearDown()
    {
        _restored.Dispose();
        Directory.Delete(WorldRegistry.GetWorldDirectory(_worldId), true);
    }

    private static ObjectInstInfo Info(int prefab) => new ObjectInstInfo(new Vector3(prefab, 0.5f, -prefab), prefab, prefab * 3);

    private string FileOf(long key) =>
        Path.Combine(ChunkStore.DirectoryFor(_worldId), $"{Position2Int.GetX(key)}_{Position2Int.GetY(key)}.chunk");

    private GameObject MakeEvictingMap(out MapGenerator map, out LongDictionary<ChunkData> chunks, int savesPerFrame)
    {
        var go = new GameObject("eviction test");
        map = go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkStore", flags).SetValue(map, _store);
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(map,
            new ChunkGenerationSettings { chunkPoolCapacity = 0, evictionSavesPerFrame = savesPerFrame });
        typeof(MapGenerator).GetField("hasWindow", flags).SetValue(map, true);
        typeof(MapGenerator).GetField("frame", flags).SetValue(map, 1000);
        chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        return go;
    }

    private static void Evict(MapGenerator map) =>
        typeof(MapGenerator).GetMethod("EvictChunks", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(map, null);

    [Test]
    public void IdleChunkWithOnlyEcologyChangesIsSavedAndEvictedWithoutAutosave()
    {
        long key = Position2Int.Pack(40, 40);
        var go = MakeEvictingMap(out var map, out var chunks, 4);
        try
        {
            WorldAuthority.SetReplicaSession(false);
            var source = new ChunkData();
            chunks[key] = source;
            source.Ecology = new ChunkEcology { Fertility = 0.5f, Depletion = 0.1f, SoilEnergy = 7f };
            source.EcologyDirty = true;
            Assert.IsTrue(source.NeedsSave);
            Assert.IsFalse(File.Exists(FileOf(key)));

            Evict(map);

            Assert.IsFalse(chunks.TryGetValue(key, out _));
            Assert.IsTrue(_store.TryRestore(key, _restored));
            Assert.AreEqual(7f, _restored.Ecology.SoilEnergy);
        }
        finally
        {
            if (chunks.TryRemove(key, out var remaining)) remaining.Dispose();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void EvictionSavesAtMostTheBudgetPerFrameAndFinishesOnTheNextFrames()
    {
        var go = MakeEvictingMap(out var map, out var chunks, 2);
        var keys = new long[5];
        var pending = typeof(MapGenerator).GetField("evictionPending", BindingFlags.Instance | BindingFlags.NonPublic);
        try
        {
            WorldAuthority.SetReplicaSession(false);
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i] = Position2Int.Pack(40 + i, 40);
                var chunk = new ChunkData();
                chunks[keys[i]] = chunk;
                Assert.IsTrue(chunk.TryAddObject(10, Info(1)));
            }

            Evict(map);
            Assert.AreEqual(3, CountLoaded(chunks, keys));
            Assert.IsTrue((bool)pending.GetValue(map));
            Evict(map);
            Assert.AreEqual(1, CountLoaded(chunks, keys));
            Assert.IsTrue((bool)pending.GetValue(map));
            Evict(map);
            Assert.AreEqual(0, CountLoaded(chunks, keys));
            Assert.IsFalse((bool)pending.GetValue(map));
            for (int i = 0; i < keys.Length; i++) Assert.IsTrue(File.Exists(FileOf(keys[i])));
        }
        finally
        {
            for (int i = 0; i < keys.Length; i++)
                if (chunks.TryRemove(keys[i], out var remaining)) remaining.Dispose();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void ReplicaEvictsModifiedChunkWithoutWritingIt()
    {
        long key = Position2Int.Pack(40, 40);
        var go = MakeEvictingMap(out var map, out var chunks, 4);
        try
        {
            WorldAuthority.SetReplicaSession(true);
            var source = new ChunkData();
            chunks[key] = source;
            Assert.IsTrue(source.TryAddObject(10, Info(1)));

            Evict(map);

            Assert.IsFalse(chunks.TryGetValue(key, out _));
            Assert.IsFalse(File.Exists(FileOf(key)));
        }
        finally
        {
            WorldAuthority.SetReplicaSession(false);
            if (chunks.TryRemove(key, out var remaining)) remaining.Dispose();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    private static int CountLoaded(LongDictionary<ChunkData> chunks, long[] keys)
    {
        int count = 0;
        for (int i = 0; i < keys.Length; i++)
            if (chunks.TryGetValue(keys[i], out _)) count++;
        return count;
    }
}
