using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

[Category("Regression")]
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
        map.SetTestStore(_store);
        map.SetTestSettings(new ChunkGenerationSettings { chunkPoolCapacity = 0, evictionSavesPerFrame = savesPerFrame });
        typeof(MapGenerator).GetField("hasWindow", flags).SetValue(map, true);
        typeof(MapGenerator).GetField("frame", flags).SetValue(map, 1000);
        typeof(MapGenerator).GetField("chunkRequests", flags).SetValue(map, new long[16]);
        chunks = map.TestChunks;
        return go;
    }

    private static void Evict(MapGenerator map) =>
        typeof(MapGenerator).GetMethod("EvictChunks", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(map, null);

    [Test]
    public void AtlasKeepsCurrentMotionAndTemporaryWindowsWhilePreviousWindowExpires()
    {
        var go = MakeEvictingMap(out var map, out var chunks, 4);
        using var motion = new MotionSystem(1);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var frame = typeof(MapGenerator).GetField("frame", flags);
        var lastTouch = typeof(MotionSystem).GetField("_lastTouchFrame", flags);
        long a = Position2Int.Pack(40, 40);
        long b = Position2Int.Pack(41, 40);
        long temporary = Position2Int.Pack(42, 40);
        var previous = new ChunkData();
        var current = new ChunkData();
        var borrowed = new ChunkData();
        chunks[a] = previous;
        chunks[b] = current;
        chunks[temporary] = borrowed;
        try
        {
            motion.Inject(map);
            var motor = go.AddComponent<SurfaceMotor>();
            motor.BindMotion(motion);
            motor.BindSlot(0);
            float2 origin = ChunkCentre(40, 40);
            float2 destination = ChunkCentre(41, 40);
            float2 point = ChunkCentre(42, 40);
            motion.SetPosition(0, new float3(origin.x, 0f, origin.y));
            Assert.IsTrue(motion.Start(motor, motor.transform, default));
            var atlas = motion.PrepareAtlas(new[] { origin, origin }, 2, 0f);
            Assert.AreEqual(1, atlas.Chunks.Length);
            Assert.AreEqual(1000, previous.LastAccessFrame);

            motion.SetPosition(0, new float3(destination.x, 0f, destination.y));
            frame.SetValue(map, 1120);
            lastTouch.SetValue(motion, -1);
            atlas = motion.PrepareAtlas(new[] { destination, point, point }, 3, 0f);
            Assert.AreEqual(3, atlas.Chunks.Length);
            Assert.AreEqual(1000, previous.LastAccessFrame);
            Assert.AreEqual(1120, current.LastAccessFrame);
            Assert.AreEqual(1120, borrowed.LastAccessFrame);

            frame.SetValue(map, 1121);
            motion.PrepareAtlas(new[] { point }, 1, 0f);
            Assert.AreEqual(1120, borrowed.LastAccessFrame);
            Evict(map);
            Assert.IsFalse(map.HasChunk(a));
            Assert.IsTrue(map.HasChunk(b));
            Assert.IsTrue(map.HasChunk(temporary));
        }
        finally
        {
            foreach (var pair in chunks) pair.Value.Dispose();
            chunks.Clear();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void AtlasRequestsMissingMotionChunkAndDropsItsOldPointerOnUnload()
    {
        var go = MakeEvictingMap(out var map, out var chunks, 4);
        using var motion = new MotionSystem(1);
        long key = Position2Int.Pack(40, 40);
        float2 point = ChunkCentre(40, 40);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            motion.Inject(map);
            var motor = go.AddComponent<SurfaceMotor>();
            motor.BindMotion(motion);
            motor.BindSlot(0);
            motion.SetPosition(0, new float3(point.x, 0f, point.y));
            Assert.IsTrue(motion.Start(motor, motor.transform, default));
            motion.PrepareAtlas(new[] { point }, 1, 0f);
            Assert.IsTrue(motion.WaitingForTerrain(0));
            Assert.AreEqual(1, typeof(MapGenerator).GetField("chunkRequestCount", flags).GetValue(map));
            Assert.AreEqual(key, ((long[])typeof(MapGenerator).GetField("chunkRequests", flags).GetValue(map))[0]);

            int heightIndex = MapGenerator.CellToLocalIdxTerrain(
                (int)(point.x * MapGenerator.InvTerrainScale), (int)(point.y * MapGenerator.InvTerrainScale));
            var chunk = new ChunkData();
            chunks[key] = chunk;
            chunk.HeightRaw[heightIndex] = 4f;
            var atlas = motion.PrepareAtlas(Array.Empty<float2>(), 0, 0f);
            Assert.IsFalse(motion.WaitingForTerrain(0));
            Assert.AreEqual(4f, atlas.SampleHeight(point.x, point.y));

            map.UnloadChunk(key);
            atlas = motion.PrepareAtlas(Array.Empty<float2>(), 0, 0f);
            Assert.IsTrue(motion.WaitingForTerrain(0));
            Assert.AreEqual(0, atlas.Chunks.Length);

            chunk = new ChunkData();
            chunks[key] = chunk;
            chunk.HeightRaw[heightIndex] = 9f;
            atlas = motion.PrepareAtlas(Array.Empty<float2>(), 0, 0f);
            Assert.IsFalse(motion.WaitingForTerrain(0));
            Assert.AreEqual(9f, atlas.SampleHeight(point.x, point.y));
        }
        finally
        {
            foreach (var pair in chunks) pair.Value.Dispose();
            chunks.Clear();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    private static float2 ChunkCentre(int x, int z) => (new float2(x, z) + 0.5f) * MapGenerator.chunkSize;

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
