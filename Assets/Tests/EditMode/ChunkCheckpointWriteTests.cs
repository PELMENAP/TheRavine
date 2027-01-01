using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEngine;

[Category("Regression")]
public class ChunkCheckpointWriteTests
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

    private static void MarkPersistedAt(ChunkData chunk, int version) =>
        typeof(ChunkData).GetMethod("MarkPersistedAt", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(chunk, new object[] { version });

    [Test]
    public void SerializedBytesAreTheFileOfASave()
    {
        long key = Position2Int.Pack(1, 2);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, SoilEnergy = 3f };

        byte[] bytes = _store.Serialize(key, _source);
        Assert.IsTrue(_store.TrySave(key, _source));

        CollectionAssert.AreEqual(File.ReadAllBytes(FileOf(key)), bytes);
    }

    [Test]
    public void CapturedChunksAreWrittenOffTheCallingThread()
    {
        long key = Position2Int.Pack(1, 2);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        var batch = new List<ChunkStore.Capture> { new ChunkStore.Capture(key, _store.Serialize(key, _source)) };
        var failed = new List<long>();

        _store.BeginWrites(batch);
        Task.Run(() => _store.WriteCaptured(batch, failed)).Wait();

        Assert.AreEqual(0, failed.Count);
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.IsTrue(_restored.TryGetObject(10, out _));
    }

    [Test]
    public void AnImageKeepsTheMomentOfTheCaptureAndWritesTheSameBytes()
    {
        long key = Position2Int.Pack(1, 2);
        long other = Position2Int.Pack(3, 2);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, SoilEnergy = 3f };
        byte[] expected = _store.Serialize(key, _source);

        var images = new ChunkImages();
        images.Clear();
        images.Add(other, _restored);
        int row = images.Add(key, _source);
        Assert.IsTrue(_source.TryAddObject(20, Info(2)));

        var failed = new List<long>();
        var batch = new List<ChunkStore.Capture> { new ChunkStore.Capture(key, images, row) };
        _store.BeginWrites(batch);
        Task.Run(() => _store.WriteCaptured(batch, failed)).Wait();

        Assert.AreEqual(0, failed.Count);
        CollectionAssert.AreEqual(expected, File.ReadAllBytes(FileOf(key)));
    }

    [Test]
    public void AnEmptyChunkAfterAFullObjectBufferDoesNotThrow()
    {
        for (int i = 0; i < 64; i++) Assert.IsTrue(_source.TryAddObject(i, Info(i + 1)));

        var images = new ChunkImages();
        images.Add(Position2Int.Pack(1, 2), _source);
        int emptyRow = images.Add(Position2Int.Pack(3, 2), _restored);

        var batch = new List<ChunkStore.Capture> { new ChunkStore.Capture(Position2Int.Pack(3, 2), images, emptyRow) };
        var failed = new List<long>();
        _store.BeginWrites(batch);
        Task.Run(() => _store.WriteCaptured(batch, failed)).Wait();

        Assert.AreEqual(0, failed.Count);
    }

    [Test]
    public void ASaveDuringTheBatchWinsOverTheStaleCapture()
    {
        long key = Position2Int.Pack(1, 2);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        var batch = new List<ChunkStore.Capture> { new ChunkStore.Capture(key, _store.Serialize(key, _source)) };
        var failed = new List<long>();
        _store.BeginWrites(batch);

        Assert.IsTrue(_source.TryAddObject(20, Info(2)));
        Assert.IsTrue(_store.TrySave(key, _source));
        Task.Run(() => _store.WriteCaptured(batch, failed)).Wait();

        Assert.AreEqual(0, failed.Count);
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.IsTrue(_restored.TryGetObject(10, out _));
        Assert.IsTrue(_restored.TryGetObject(20, out _));
    }

    [Test]
    public void ChunkChangedAfterCaptureStaysDirtyUntilItsOwnVersionIsWritten()
    {
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        int captured = _source.Version;
        Assert.IsTrue(_source.TryAddObject(20, Info(2)));

        MarkPersistedAt(_source, captured);
        Assert.IsTrue(_source.NeedsSave);

        MarkPersistedAt(_source, _source.Version);
        Assert.IsFalse(_source.NeedsSave);

        MarkPersistedAt(_source, captured);
        Assert.IsFalse(_source.NeedsSave);
    }
}
