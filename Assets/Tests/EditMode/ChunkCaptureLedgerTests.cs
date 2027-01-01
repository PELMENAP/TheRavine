using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEngine;

[Category("Regression")]
public class ChunkCaptureLedgerTests
{
    private const int Seed = 42;
    private string _worldId;
    private ChunkStore _store;
    private readonly List<ChunkData> _chunks = new();
    private readonly Dictionary<long, ChunkData> _live = new();

    [SetUp]
    public void SetUp()
    {
        _worldId = "chunk_ledger_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, Seed);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var chunk in _chunks) chunk.Dispose();
        _chunks.Clear();
        _live.Clear();
        Directory.Delete(WorldRegistry.GetWorldDirectory(_worldId), true);
    }

    private static ObjectInstInfo Info(int prefab) => new ObjectInstInfo(new Vector3(prefab, 0.5f, -prefab), prefab, prefab * 3);

    private string FileOf(long key) =>
        Path.Combine(ChunkStore.DirectoryFor(_worldId), $"{Position2Int.GetX(key)}_{Position2Int.GetY(key)}.chunk");

    private static long Key(int x) => Position2Int.Pack(x, 0);

    private ChunkData Dirty(long key)
    {
        var chunk = new ChunkData();
        _chunks.Add(chunk);
        _live[key] = chunk;
        Assert.IsTrue(chunk.TryAddObject(10, Info(1)));
        return chunk;
    }

    private ChunkData EcologyOnly(long key)
    {
        var chunk = new ChunkData();
        _chunks.Add(chunk);
        _live[key] = chunk;
        chunk.Ecology = new ChunkEcology { Fertility = 0.5f, SoilEnergy = 3f };
        chunk.EcologyDirty = true;
        return chunk;
    }

    private ChunkData Live(long key) => _live.TryGetValue(key, out var chunk) ? chunk : null;

    private List<ChunkStore.Capture> Capture(List<ChunkCapture> ledger, params long[] keys)
    {
        var batch = new List<ChunkStore.Capture>();
        foreach (long key in keys)
        {
            batch.Add(new ChunkStore.Capture(key, _store.Serialize(key, _live[key])));
            ledger.Add(new ChunkCapture(key, _live[key]));
        }
        return batch;
    }

    private sealed class FaultyCommitted : ICollection<long>
    {
        private readonly HashSet<long> _items = new();
        private readonly long _throwOn;
        public FaultyCommitted(long throwOn) => _throwOn = throwOn;
        public int Count => _items.Count;
        public bool IsReadOnly => false;
        public void Add(long item)
        {
            if (item == _throwOn) throw new InvalidOperationException("worker aborted");
            _items.Add(item);
        }
        public bool Contains(long item) => _items.Contains(item);
        public void Clear() => _items.Clear();
        public void CopyTo(long[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);
        public bool Remove(long item) => _items.Remove(item);
        public IEnumerator<long> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }

    [Test]
    public void AnExceptionOnTheSecondChunkAcknowledgesOnlyTheFirst()
    {
        long a = Key(1), b = Key(2), c = Key(3);
        Dirty(a); Dirty(b); Dirty(c);
        var ledger = new List<ChunkCapture>();
        var batch = Capture(ledger, a, b, c);
        var failed = new List<long>();
        var committed = new FaultyCommitted(b);
        _store.BeginWrites(batch);

        Assert.Throws<InvalidOperationException>(() => _store.WriteCaptured(batch, failed, committed));
        ChunkCaptureLedger.Acknowledge(ledger, committed, Live);

        Assert.IsFalse(_live[a].NeedsSave);
        Assert.IsTrue(_live[b].NeedsSave);
        Assert.IsTrue(_live[c].NeedsSave);
        CollectionAssert.AreEquivalent(new[] { b, c }, failed);
    }

    [Test]
    public void AbortedKeysAreNotLeftInFlightAndAreWrittenByTheNextBatch()
    {
        long a = Key(1), b = Key(2);
        Dirty(a); Dirty(b);
        var ledger = new List<ChunkCapture>();
        var batch = Capture(ledger, a, b);
        _store.BeginWrites(batch);
        Assert.Throws<InvalidOperationException>(() => _store.WriteCaptured(batch, new List<long>(), new FaultyCommitted(a)));

        Assert.IsTrue(_store.TrySave(b, _live[b]));
        Assert.IsTrue(_live[b].TryAddObject(20, Info(2)));
        var next = new List<ChunkCapture>();
        var second = Capture(next, b);
        var committed = new HashSet<long>();
        _store.BeginWrites(second);
        _store.WriteCaptured(second, new List<long>(), committed);

        var restored = new ChunkData();
        _chunks.Add(restored);
        Assert.IsTrue(_store.TryRestore(b, restored));
        Assert.IsTrue(restored.TryGetObject(20, out _));
        Assert.IsTrue(committed.Contains(b));
    }

    [Test]
    public void ABlockedFileIsAFailureThatNeverAcknowledgesTheChunk()
    {
        long a = Key(1), b = Key(2);
        Dirty(a); Dirty(b);
        Directory.CreateDirectory(FileOf(a));
        var ledger = new List<ChunkCapture>();
        var batch = Capture(ledger, a, b);
        var failed = new List<long>();
        var committed = new HashSet<long>();
        _store.BeginWrites(batch);

        _store.WriteCaptured(batch, failed, committed);
        ChunkCaptureLedger.Acknowledge(ledger, committed, Live);

        CollectionAssert.AreEqual(new[] { a }, failed);
        Assert.IsTrue(_live[a].NeedsSave);
        Assert.IsFalse(_live[b].NeedsSave);
    }

    [Test]
    public void AnEcologyOnlyChunkStaysDirtyUntilItsWriteIsConfirmed()
    {
        long key = Key(1);
        var chunk = EcologyOnly(key);
        var ledger = new List<ChunkCapture>();
        Capture(ledger, key);

        Assert.IsTrue(chunk.NeedsSave);
        ChunkCaptureLedger.Acknowledge(ledger, new HashSet<long>(), Live);
        Assert.IsTrue(chunk.NeedsSave);
    }

    [Test]
    public void ConfirmationClearsOnlyTheEcologyRevisionThatWasCaptured()
    {
        long key = Key(1);
        var chunk = EcologyOnly(key);
        var ledger = new List<ChunkCapture>();
        Capture(ledger, key);
        chunk.EcologyDirty = true;

        ChunkCaptureLedger.Acknowledge(ledger, new HashSet<long> { key }, Live);
        Assert.IsTrue(chunk.NeedsSave);

        ledger.Add(new ChunkCapture(key, chunk));
        ChunkCaptureLedger.Acknowledge(ledger, new HashSet<long> { key }, Live);
        Assert.IsFalse(chunk.NeedsSave);
    }

    [Test]
    public void ANewerInlineWriteSupersedesTheCaptureAndNothingNewerIsLost()
    {
        long key = Key(1);
        var chunk = Dirty(key);
        var ledger = new List<ChunkCapture>();
        var batch = Capture(ledger, key);
        var failed = new List<long>();
        var committed = new HashSet<long>();
        _store.BeginWrites(batch);

        Assert.IsTrue(chunk.TryAddObject(20, Info(2)));
        Assert.IsTrue(_store.TrySave(key, chunk));
        typeof(ChunkData).GetMethod("MarkPersisted", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(chunk, null);
        _store.WriteCaptured(batch, failed, committed);
        ChunkCaptureLedger.Acknowledge(ledger, committed, Live);

        Assert.AreEqual(0, failed.Count);
        Assert.IsTrue(committed.Contains(key));
        Assert.IsFalse(chunk.NeedsSave);
        var restored = new ChunkData();
        _chunks.Add(restored);
        Assert.IsTrue(_store.TryRestore(key, restored));
        Assert.IsTrue(restored.TryGetObject(20, out _));
    }

    [Test]
    public void AChunkEditedAfterTheCaptureStaysDirtyEvenWhenTheCaptureCommitted()
    {
        long key = Key(1);
        var chunk = Dirty(key);
        var ledger = new List<ChunkCapture>();
        Capture(ledger, key);
        Assert.IsTrue(chunk.TryAddObject(20, Info(2)));

        ChunkCaptureLedger.Acknowledge(ledger, new HashSet<long> { key }, Live);

        Assert.IsTrue(chunk.NeedsSave);
    }

    [Test]
    public void ARecycledOrReplacedChunkIsNotAcknowledged()
    {
        long key = Key(1);
        var chunk = Dirty(key);
        var ledger = new List<ChunkCapture>();
        Capture(ledger, key);
        typeof(ChunkData).GetMethod("ResetForReuse", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(chunk, null);
        Assert.IsTrue(chunk.TryAddObject(30, Info(3)));

        ChunkCaptureLedger.Acknowledge(ledger, new HashSet<long> { key }, Live);
        Assert.IsTrue(chunk.NeedsSave);

        var replacement = Dirty(Key(2));
        ledger.Add(new ChunkCapture(key, chunk));
        _live[key] = replacement;
        ChunkCaptureLedger.Acknowledge(ledger, new HashSet<long> { key }, Live);
        Assert.IsTrue(replacement.NeedsSave);
    }

    [Test]
    public void ReusedImagesCanBeClearedBeforeDeferredAcknowledgement()
    {
        var images = new ChunkImages();
        var batch = new List<ChunkStore.Capture>();
        var ledger = new List<ChunkCapture>();
        for (int i = 1; i <= 2; i++)
        {
            long key = Key(i);
            var chunk = EcologyOnly(key);
            chunk.Ecology.SoilEnergy = i;
            batch.Add(new ChunkStore.Capture(key, images, images.Add(key, chunk)));
            ledger.Add(new ChunkCapture(key, chunk));
            var committed = new HashSet<long>();
            _store.BeginWrites(batch);
            _store.WriteCaptured(batch, new List<long>(), committed);
            batch.Clear();
            images.Clear();
            Assert.AreEqual(1, ChunkCaptureLedger.Acknowledge(ledger, committed, Live));
            Assert.IsFalse(chunk.EcologyDirty);
            var restored = new ChunkData();
            _chunks.Add(restored);
            Assert.IsTrue(_store.TryRestore(key, restored));
            Assert.AreEqual((float)i, restored.Ecology.SoilEnergy);
        }
    }
}
