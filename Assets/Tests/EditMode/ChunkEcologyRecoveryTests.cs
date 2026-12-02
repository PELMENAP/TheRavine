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

public class ChunkEcologyRecoveryTests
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
    public void InvalidEcologyCountsDropTheEcologyAndKeepTheChunk()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology();
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 2, Energy = 3f, Codons = new ushort[] { 5 } });
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        byte[] bad = (byte[])good.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(bad, bad.Length - 6);
        AssertEcologyDropped(key, bad, "payload length");
        bad = (byte[])good.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(bad, bad.Length - 38);
        AssertEcologyDropped(key, bad, "corpse count");
    }

    [Test]
    public void ObjectsAndHeightEditsSurviveACorruptEcologyTail()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_source.TryAddObject(20, Info(2)));
        Assert.IsTrue(_source.SetHeight(30, 6.5f));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, Depletion = 0.2f, SoilEnergy = 3f };
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        byte[] nan = (byte[])good.Clone();
        BitConverter.GetBytes(float.NaN).CopyTo(nan, nan.Length - 16);
        AssertEcologyDropped(key, nan, "fertility");

        byte[] depleted = (byte[])good.Clone();
        BitConverter.GetBytes(2f).CopyTo(depleted, depleted.Length - 12);
        AssertEcologyDropped(key, depleted, "depletion");

        byte[] cut = new byte[good.Length - 6];
        Array.Copy(good, cut, cut.Length);
        AssertEcologyDropped(key, cut, "truncated ecology");

        File.WriteAllBytes(FileOf(key), good);
        _restored.ClearObjects();
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(0.5f, _restored.Ecology.Fertility);
    }

    [Test]
    public void TruncationInsideObjectsOrHeightsStillFailsTheFile()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_source.SetHeight(30, 6.5f));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f };
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        const int headerBytes = 45, objectBytes = 31;
        int objectsEnd = headerBytes + objectBytes;
        byte[] cutObjects = new byte[objectsEnd - 3];
        Array.Copy(good, cutObjects, cutObjects.Length);
        AssertRestoreRefused(key, cutObjects, "truncated objects");

        byte[] cutHeights = new byte[good.Length - 16 - 4];
        Array.Copy(good, cutHeights, cutHeights.Length);
        AssertRestoreRefused(key, cutHeights, "truncated terrain edits");
    }

    private string FileOf(long key) =>
        Path.Combine(ChunkStore.DirectoryFor(_worldId), $"{Position2Int.GetX(key)}_{Position2Int.GetY(key)}.chunk");

    private void AssertEcologyDropped(long key, byte[] data, string what)
    {
        File.WriteAllBytes(FileOf(key), data);
        _restored.ClearObjects();
        Assert.IsTrue(_store.TryRestore(key, _restored), what);
        Assert.IsNull(_restored.Ecology, what);
        Assert.IsFalse(_restored.EcologyPending, what);
        Assert.IsTrue(_restored.TryGetObject(10, out _), what);
        if (_source.HeightEdits.Count() > 0) Assert.AreEqual(6.5f, _restored.HeightRaw[30], what);
    }

    private void AssertRestoreRefused(long key, byte[] data, string what)
    {
        File.WriteAllBytes(FileOf(key), data);
        Assert.IsFalse(_store.TryRestore(key, _restored), what);
        Assert.AreEqual(0, _restored.Objects.Length, what);
        Assert.AreEqual(0, _restored.HeightEdits.Count(), what);
    }
}
