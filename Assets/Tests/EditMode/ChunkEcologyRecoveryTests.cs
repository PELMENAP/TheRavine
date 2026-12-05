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

    [Test]
    public void NonFiniteOrOutOfRangeSoilIsDropped()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, Depletion = 0.2f, SoilEnergy = 3f };
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f })
        {
            byte[] soil = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(soil, soil.Length - 8);
            AssertEcologyDropped(key, soil, $"soil {bad}");

            byte[] depletion = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(depletion, depletion.Length - 12);
            AssertEcologyDropped(key, depletion, $"depletion {bad}");
        }

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -2f })
        {
            byte[] fertility = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(fertility, fertility.Length - 16);
            AssertEcologyDropped(key, fertility, $"fertility {bad}");
        }

        byte[] negativeCount = (byte[])good.Clone();
        BitConverter.GetBytes(-1).CopyTo(negativeCount, negativeCount.Length - 4);
        AssertEcologyDropped(key, negativeCount, "negative corpse count");
    }

    [Test]
    public void MalformedCorpseRecordsAreDropped()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology();
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 2, Energy = 3f, TabooColony = 4, Codons = new ushort[] { 5 } });
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f })
        {
            byte[] energy = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(energy, energy.Length - 30);
            AssertEcologyDropped(key, energy, $"corpse energy {bad}");
        }

        foreach (int bad in new[] { -1, ChunkData.TotalCells, int.MaxValue, int.MinValue })
        {
            byte[] cell = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(cell, cell.Length - 34);
            AssertEcologyDropped(key, cell, $"corpse cell {bad}");
        }

        foreach (int bad in new[] { -1, 97, int.MinValue })
        {
            byte[] codons = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(codons, codons.Length - 6);
            AssertEcologyDropped(key, codons, $"codon count {bad}");
        }

        byte[] cutCorpse = new byte[good.Length - 20];
        Array.Copy(good, cutCorpse, cutCorpse.Length);
        AssertEcologyDropped(key, cutCorpse, "truncated corpse");
    }

    [Test]
    public void DuplicateCorpseCellDropsTheEcology()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology();
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 7, Energy = 3f });
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 7, Energy = 5f });
        Assert.IsTrue(_store.TrySave(key, _source));
        AssertEcologyDropped(key, File.ReadAllBytes(FileOf(key)), "duplicate cell");
    }

    [Test]
    public void UnknownFormatVersionRefusesTheWholeFile()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f };
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        int current = BitConverter.ToInt32(good, 4);

        foreach (int format in new[] { 0, -1, current + 1, int.MaxValue, int.MinValue })
        {
            byte[] data = (byte[])good.Clone();
            BitConverter.GetBytes(format).CopyTo(data, 4);
            AssertRestoreRefused(key, data, $"format {format}");
        }

        byte[] magic = (byte[])good.Clone();
        magic[0] ^= 0xFF;
        AssertRestoreRefused(key, magic, "magic");
    }

    [Test]
    public void EcologyRoundTripAtLimits()
    {
        long key = Position2Int.Pack(-4, 9);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        var full = new ushort[96];
        for (int i = 0; i < full.Length; i++) full[i] = (ushort)(i * 683);
        _source.Ecology = new ChunkEcology { Fertility = -1f, Depletion = 1f, SoilEnergy = 0f };
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 0, Energy = float.Epsilon, TabooColony = -1,
            StrainId = ulong.MaxValue, LineageId = ulong.MaxValue, Codons = full });
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = ChunkData.TotalCells - 1, Energy = 1e9f, TabooColony = int.MaxValue });
        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));

        var ecology = _restored.Ecology;
        Assert.AreEqual(-1f, ecology.Fertility);
        Assert.AreEqual(1f, ecology.Depletion);
        Assert.AreEqual(0f, ecology.SoilEnergy);
        Assert.AreEqual(2, ecology.Corpses.Count);
        Assert.AreEqual(0, ecology.Corpses[0].Cell);
        Assert.AreEqual(float.Epsilon, ecology.Corpses[0].Energy);
        Assert.AreEqual(-1, ecology.Corpses[0].TabooColony);
        Assert.AreEqual(ulong.MaxValue, ecology.Corpses[0].StrainId);
        Assert.AreEqual(ulong.MaxValue, ecology.Corpses[0].LineageId);
        CollectionAssert.AreEqual(full, ecology.Corpses[0].Codons);
        Assert.AreEqual(ChunkData.TotalCells - 1, ecology.Corpses[1].Cell);
        Assert.AreEqual(1e9f, ecology.Corpses[1].Energy);
        Assert.AreEqual(int.MaxValue, ecology.Corpses[1].TabooColony);
        Assert.IsNull(ecology.Corpses[1].Codons);
    }

    [Test]
    public void RandomEcologyTailsNeverThrowAndNeverYieldInvalidValues()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, Depletion = 0.2f, SoilEnergy = 3f };
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 2, Energy = 3f, Codons = new ushort[] { 5 } });
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        int ecologyStart = good.Length - (16 + 34);

        var rng = new System.Random(8675309);
        for (int i = 0; i < 500; i++)
        {
            var tail = new byte[rng.Next(0, 400)];
            rng.NextBytes(tail);
            if (tail.Length >= 12 && rng.Next(2) == 0)
            {
                BitConverter.GetBytes(0.5f).CopyTo(tail, 0);
                BitConverter.GetBytes(0.2f).CopyTo(tail, 4);
                BitConverter.GetBytes(3f).CopyTo(tail, 8);
            }

            var data = new byte[ecologyStart + tail.Length];
            Array.Copy(good, data, ecologyStart);
            tail.CopyTo(data, ecologyStart);
            File.WriteAllBytes(FileOf(key), data);

            _restored.ClearObjects();
            bool restored = false;
            Assert.DoesNotThrow(() => restored = _store.TryRestore(key, _restored), $"iteration {i}");
            if (!restored || _restored.Ecology == null) continue;

            var ecology = _restored.Ecology;
            Assert.IsTrue(float.IsFinite(ecology.Fertility) && ecology.Fertility >= -1f, $"fertility {i}");
            Assert.IsTrue(float.IsFinite(ecology.Depletion) && ecology.Depletion >= 0f && ecology.Depletion <= 1f, $"depletion {i}");
            Assert.IsTrue(float.IsFinite(ecology.SoilEnergy) && ecology.SoilEnergy >= 0f, $"soil {i}");
            Assert.LessOrEqual(ecology.Corpses.Count, ChunkData.TotalCells, $"corpses {i}");
            foreach (var corpse in ecology.Corpses)
            {
                Assert.IsTrue(corpse.Cell >= 0 && corpse.Cell < ChunkData.TotalCells, $"cell {i}");
                Assert.IsTrue(float.IsFinite(corpse.Energy) && corpse.Energy > 0f, $"energy {i}");
                Assert.IsTrue(corpse.Codons == null || corpse.Codons.Length <= 96, $"codons {i}");
            }
        }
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
