using System;
using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using UnityEngine;

[Category("Regression")]
public class ChunkEcologyRecoveryTests
{
    private const int Seed = 42;
    private const int GridBytes = SoilGrid.Cells * 4 + SoilGrid.Cells;
    // The empty tree seed record that ends the file.
    private const int SeedBytes = 4;
    private const int EcologyBytes = 4 + 4 + GridBytes + 4 + SeedBytes;
    private const int FertilityBack = EcologyBytes;
    private const int DepletionBack = EcologyBytes - 4;
    private const int FirstHumusBack = SeedBytes + 4 + SoilGrid.Cells + SoilGrid.Cells * 4;
    private const int FirstCompactionBack = SeedBytes + 4 + SoilGrid.Cells;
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
        BitConverter.GetBytes(int.MaxValue).CopyTo(bad, bad.Length - SeedBytes - 6);
        AssertEcologyDropped(key, bad, "payload length");
        bad = (byte[])good.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(bad, bad.Length - SeedBytes - 38);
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
        BitConverter.GetBytes(float.NaN).CopyTo(nan, nan.Length - FertilityBack);
        AssertEcologyDropped(key, nan, "fertility");

        byte[] depleted = (byte[])good.Clone();
        BitConverter.GetBytes(2f).CopyTo(depleted, depleted.Length - DepletionBack);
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

        const int headerBytes = 45, objectBytes = 33;
        int objectsEnd = headerBytes + objectBytes;
        byte[] cutObjects = new byte[objectsEnd - 3];
        Array.Copy(good, cutObjects, cutObjects.Length);
        AssertRestoreRefused(key, cutObjects, "truncated objects");

        byte[] cutHeights = new byte[good.Length - EcologyBytes - 4];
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

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, ChunkStore.MaxSoilEnergy * 2f })
        {
            byte[] soil = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(soil, soil.Length - FirstHumusBack);
            AssertEcologyDropped(key, soil, $"soil {bad}");

            byte[] depletion = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(depletion, depletion.Length - DepletionBack);
            AssertEcologyDropped(key, depletion, $"depletion {bad}");
        }

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -2f })
        {
            byte[] fertility = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(fertility, fertility.Length - FertilityBack);
            AssertEcologyDropped(key, fertility, $"fertility {bad}");
        }

        byte[] negativeCount = (byte[])good.Clone();
        BitConverter.GetBytes(-1).CopyTo(negativeCount, negativeCount.Length - SeedBytes - 4);
        AssertEcologyDropped(key, negativeCount, "negative corpse count");

        byte[] seeds = (byte[])good.Clone();
        BitConverter.GetBytes(-1).CopyTo(seeds, seeds.Length - SeedBytes);
        AssertEcologyDropped(key, seeds, "negative seed count");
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

        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f, ChunkStore.MaxCorpseEnergy * 2f })
        {
            byte[] energy = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(energy, energy.Length - SeedBytes - 30);
            AssertEcologyDropped(key, energy, $"corpse energy {bad}");
        }

        foreach (int bad in new[] { -1, ChunkData.TerrainCells, int.MaxValue, int.MinValue })
        {
            byte[] cell = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(cell, cell.Length - SeedBytes - 34);
            AssertEcologyDropped(key, cell, $"corpse cell {bad}");
        }

        foreach (int bad in new[] { -1, 97, int.MinValue })
        {
            byte[] codons = (byte[])good.Clone();
            BitConverter.GetBytes(bad).CopyTo(codons, codons.Length - SeedBytes - 6);
            AssertEcologyDropped(key, codons, $"codon count {bad}");
        }

        byte[] cutCorpse = new byte[good.Length - 20];
        Array.Copy(good, cutCorpse, cutCorpse.Length);
        AssertEcologyDropped(key, cutCorpse, "truncated corpse");
    }

    [Test]
    public void AdjacentMaskWordsKeepDistinctCellsAcrossRestores()
    {
        long key = Position2Int.Pack(2, -3);
        _source.Ecology = new ChunkEcology();
        foreach (int cell in new[] { 0, 31, 32, 63, ChunkData.TerrainCells - 1 })
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = cell, Energy = 1f });
        Assert.IsTrue(_store.TrySave(key, _source));
        for (int i = 0; i < 2; i++)
        {
            Assert.IsTrue(_store.TryRestore(key, _restored));
            CollectionAssert.AreEqual(_source.Ecology.Corpses, _restored.Ecology.Corpses);
        }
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
        const int oldestReadable = 8;

        foreach (int format in new[] { 0, -1, oldestReadable - 1, current + 1, int.MaxValue, int.MinValue })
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
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = ChunkData.TerrainCells - 1, Energy = ChunkStore.MaxCorpseEnergy, TabooColony = int.MaxValue });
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
        Assert.AreEqual(ChunkData.TerrainCells - 1, ecology.Corpses[1].Cell);
        Assert.AreEqual(ChunkStore.MaxCorpseEnergy, ecology.Corpses[1].Energy);
        Assert.AreEqual(int.MaxValue, ecology.Corpses[1].TabooColony);
        Assert.IsNull(ecology.Corpses[1].Codons);
    }

    [Test]
    [Category("Fuzz")]
    public void RandomEcologyTailsNeverThrowAndNeverYieldInvalidValues()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, Depletion = 0.2f, SoilEnergy = 3f };
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 2, Energy = 3f, Codons = new ushort[] { 5 } });
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        int ecologyStart = good.Length - (EcologyBytes + 34);

        var rng = new System.Random(8675309);
        for (int i = 0; i < 500; i++)
        {
            var tail = new byte[rng.Next(0, EcologyBytes + 400)];
            rng.NextBytes(tail);
            if (tail.Length >= 8 + GridBytes && rng.Next(2) == 0)
            {
                BitConverter.GetBytes(0.5f).CopyTo(tail, 0);
                BitConverter.GetBytes(0.2f).CopyTo(tail, 4);
                for (int c = 0; c < SoilGrid.Cells; c++) BitConverter.GetBytes((float)rng.NextDouble() * 10f).CopyTo(tail, 8 + c * 4);
            }

            var data = new byte[ecologyStart + tail.Length];
            Array.Copy(good, data, ecologyStart);
            tail.CopyTo(data, ecologyStart);
            File.WriteAllBytes(FileOf(key), data);

            _restored.ClearObjects();
            bool restored = false;
            LogType previousFilter = Debug.unityLogger.filterLogType;
            Debug.unityLogger.filterLogType = LogType.Error;
            try
            {
                Assert.DoesNotThrow(() => restored = _store.TryRestore(key, _restored), $"iteration {i}");
            }
            finally
            {
                Debug.unityLogger.filterLogType = previousFilter;
            }
            if (!restored || _restored.Ecology == null) continue;

            var ecology = _restored.Ecology;
            Assert.IsTrue(float.IsFinite(ecology.Fertility) && ecology.Fertility >= -1f, $"fertility {i}");
            Assert.IsTrue(float.IsFinite(ecology.Depletion) && ecology.Depletion >= 0f && ecology.Depletion <= 1f, $"depletion {i}");
            Assert.IsTrue(float.IsFinite(ecology.SoilEnergy) && ecology.SoilEnergy >= 0f && ecology.SoilEnergy <= ChunkStore.MaxSoilEnergy, $"soil {i}");
            Assert.AreEqual(SoilGrid.Cells, ecology.Humus.Length, $"humus {i}");
            foreach (float cell in ecology.Humus) Assert.IsTrue(float.IsFinite(cell) && cell >= 0f && cell <= ChunkStore.MaxSoilEnergy, $"humus cell {i}");
            Assert.LessOrEqual(ecology.Corpses.Count, ChunkData.TerrainCells, $"corpses {i}");
            foreach (var corpse in ecology.Corpses)
            {
                Assert.IsTrue(corpse.Cell >= 0 && corpse.Cell < ChunkData.TerrainCells, $"cell {i}");
                Assert.IsTrue(float.IsFinite(corpse.Energy) && corpse.Energy > 0f && corpse.Energy <= ChunkStore.MaxCorpseEnergy, $"energy {i}");
                Assert.IsTrue(corpse.Codons == null || corpse.Codons.Length <= 96, $"codons {i}");
            }
        }
    }

    [Test]
    public void HumusGridAndCompactionRoundTripThroughCurrentFormat()
    {
        long key = Position2Int.Pack(2, -3);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        var humus = new float[SoilGrid.Cells];
        for (int i = 0; i < humus.Length; i++) humus[i] = i * 0.5f;
        _source.Ecology = new ChunkEcology { Fertility = 0.4f, Depletion = 0.1f, Humus = humus };
        _source.AddCompaction(5, 1f);
        _source.AddCompaction(200, 0.5f);
        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.AreEqual(17, BitConverter.ToInt32(File.ReadAllBytes(FileOf(key)), 4));
        Assert.IsTrue(_store.TryRestore(key, _restored));

        CollectionAssert.AreEqual(humus, _restored.Ecology.Humus);
        Assert.AreEqual(1f, _restored.Compaction[5]);
        Assert.AreEqual(0.5f, _restored.Compaction[200], 1f / 255f);
        Assert.AreEqual(0f, _restored.Compaction[6]);
        float total = 0f;
        foreach (float cell in humus) total += cell;
        Assert.AreEqual(total, _restored.Ecology.SoilEnergy);
    }

    [Test]
    public void Format6FileIsRefusedAsAWhole()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, Depletion = 0.2f };
        _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = 2, Energy = 3f, TabooColony = 4 });
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        const int corpseBytes = 32;
        int ecologyStart = good.Length - (EcologyBytes + corpseBytes);

        using var legacy = new MemoryStream();
        legacy.Write(good, 0, ecologyStart);
        using (var writer = new BinaryWriter(legacy, System.Text.Encoding.UTF8, true))
        {
            writer.Write(0.5f);
            writer.Write(0.2f);
            writer.Write(512f);
            writer.Write(1);
            writer.Write(good, good.Length - corpseBytes, corpseBytes);
        }
        byte[] data = legacy.ToArray();
        BitConverter.GetBytes(6).CopyTo(data, 4);
        File.WriteAllBytes(FileOf(key), data);

        Assert.IsFalse(RestoreWithoutWarnings(key, _restored));
        Assert.IsNull(_restored.Ecology);
        Assert.AreEqual(0, _restored.Objects.Length);
    }

    [Test]
    public void HumusBeyondTheFormatBoundsDropsOnlyTheEcology()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, Humus = new float[SoilGrid.Cells] };
        _source.AddCompaction(1, 1f);
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));

        byte[] sum = (byte[])good.Clone();
        BitConverter.GetBytes(ChunkStore.MaxSoilEnergy * 0.6f).CopyTo(sum, sum.Length - FirstHumusBack);
        BitConverter.GetBytes(ChunkStore.MaxSoilEnergy * 0.6f).CopyTo(sum, sum.Length - FirstHumusBack + 4);
        AssertEcologyDropped(key, sum, "humus total above the bound");
        Assert.AreEqual(0f, _restored.Compaction[1]);

        byte[] edge = (byte[])good.Clone();
        BitConverter.GetBytes(ChunkStore.MaxSoilEnergy).CopyTo(edge, edge.Length - FirstHumusBack);
        File.WriteAllBytes(FileOf(key), edge);
        _restored.ClearObjects();
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(ChunkStore.MaxSoilEnergy, _restored.Ecology.SoilEnergy);

        byte[] short7 = new byte[good.Length - 1];
        Array.Copy(good, short7, short7.Length);
        AssertEcologyDropped(key, short7, "truncated grid");
    }

    [Test]
    public void FileSizeBoundCoversTheLargestValidChunk()
    {
        long key = Position2Int.Pack(0, 0);
        _source.Ecology = new ChunkEcology { Fertility = 1f, Humus = new float[SoilGrid.Cells], TreeSeeds = new TreeSeedCount[64] };
        for (int i = 0; i < _source.Ecology.TreeSeeds.Length; i++)
            _source.Ecology.TreeSeeds[i] = new TreeSeedCount { Sapling = i + 1, Seeds = 1f };
        for (int i = 0; i < ChunkData.TerrainCells; i++)
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = i, Energy = 1f, Codons = new ushort[96] });
        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(ChunkData.TerrainCells, _restored.Ecology.Corpses.Count);
        Assert.AreEqual(64, _restored.Ecology.TreeSeeds.Length);
    }

    private string FileOf(long key) =>
        Path.Combine(ChunkStore.DirectoryFor(_worldId), $"{Position2Int.GetX(key)}_{Position2Int.GetY(key)}.chunk");

    private bool RestoreWithoutWarnings(long key, ChunkData target)
    {
        LogType previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Error;
        try { return _store.TryRestore(key, target); }
        finally { Debug.unityLogger.filterLogType = previousFilter; }
    }

    private void AssertEcologyDropped(long key, byte[] data, string what)
    {
        File.WriteAllBytes(FileOf(key), data);
        _restored.ClearObjects();
        Assert.IsTrue(RestoreWithoutWarnings(key, _restored), what);
        Assert.IsNull(_restored.Ecology, what);
        Assert.IsFalse(_restored.EcologyPending, what);
        Assert.IsTrue(_restored.TryGetObject(10, out _), what);
        if (_source.HeightEdits.Count > 0) Assert.AreEqual(6.5f, _restored.HeightRaw[30], what);
    }

    private void AssertRestoreRefused(long key, byte[] data, string what)
    {
        File.WriteAllBytes(FileOf(key), data);
        Assert.IsFalse(RestoreWithoutWarnings(key, _restored), what);
        Assert.AreEqual(0, _restored.Objects.Length, what);
        Assert.AreEqual(0, _restored.HeightEdits.Count, what);
    }
}
