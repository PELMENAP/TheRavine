using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEngine;
using UnityEngine.TestTools;

[Category("Regression")]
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
    public void RestoredLegacyFoodKeepsItsCellAndReceivesPickupAmount()
    {
        long key = Position2Int.Pack(0, 0);
        const int terrain = 65;
        int primary = MapGenerator.BuildAnchorOf(terrain);
        var old = new ObjectInstInfo(new Vector3(2f, 19f, 2f), 1, 0);
        Assert.IsTrue(_source.TryAddObject(primary, in old));
        Assert.IsTrue(_store.TrySave(key, _source));

        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        try
        {
            info.EditorAssignId(1);
            info.ConfigureNaturalFoodForTests(item);
            catalog.objectInfos.Add(info);
            catalog.Rebuild();

            _restored.HeightRaw[terrain] = 12f;
            Assert.IsTrue(_store.TryRestore(key, _restored, catalog: catalog, alignNaturalObjects: true));
            Assert.IsTrue(_restored.TryGetObject(primary, out ObjectInstInfo restored));
            Assert.AreEqual(1, restored.Amount);
            Assert.AreEqual(new Vector3(2f, 12f, 2f), restored.Position);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(catalog);
            UnityEngine.Object.DestroyImmediate(item);
            UnityEngine.Object.DestroyImmediate(info);
        }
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
    public void AnObjectOnTheHighestLevelSurvivesFileAndSnapshot()
    {
        long key = Position2Int.Pack(2, 2);
        int top = ObjectInfo.MaxLevels - 1;
        Assert.IsTrue(_source.TryAddObject(10, Info(1), default, 1, top));

        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.IsTrue(_restored.HasLevelAt(10, top));

        using var replica = new ChunkData();
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(replica, ChunkSnapshotCodec.Capture(_source)));
        Assert.IsTrue(replica.TryGetObject(10, top, out ObjectInstInfo info));
        Assert.AreEqual(1, info.PrefabID);
    }

    // Header and one object record through the secondary-cell count.
    private const int SingleAppearanceOffset = 45 + 4 + 12 + 4 + 4 + 4 + 3;

    private static byte[] OlderSingleObjectFile(byte[] source, int version, int trimTail = 0)
    {
        var older = new byte[source.Length - sizeof(ushort) - trimTail];
        Array.Copy(source, 0, older, 0, SingleAppearanceOffset);
        Array.Copy(source, SingleAppearanceOffset + sizeof(ushort), older, SingleAppearanceOffset, older.Length - SingleAppearanceOffset);
        BitConverter.GetBytes(version).CopyTo(older, 4);
        return older;
    }

    [Test]
    public void AppearanceRoundTripsAndOldOrUnknownIdsResolveToTheBlockDefault()
    {
        var block = BlueprintFixtures.MakeObject(1);
        using var defaults = new ChunkData();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        long key = Position2Int.Pack(0, 0);
        try
        {
            BlueprintFixtures.EnableConstructionAppearance(block);
            catalog.objectInfos.Add(block);
            catalog.Rebuild();
            ObjectInstInfo source = Info(1);
            source.AppearanceId = 3;
            Assert.IsTrue(_source.TryAddObject(10, in source));
            Assert.IsTrue(_store.TrySave(key, _source));
            Assert.IsTrue(_store.TryRestore(key, _restored, catalog: catalog));
            Assert.AreEqual(3, _restored.Objects[0].AppearanceId);

            byte[] data = File.ReadAllBytes(FileOf(key));
            byte[] older = OlderSingleObjectFile(data, 16);
            File.WriteAllBytes(FileOf(key), older);
            Assert.IsTrue(_store.TryRestore(key, defaults, catalog: catalog));
            Assert.AreEqual(ConstructionAppearanceCatalog.Stone, defaults.Objects[0].AppearanceId);

            BitConverter.GetBytes(ushort.MaxValue).CopyTo(data, SingleAppearanceOffset);
            File.WriteAllBytes(FileOf(key), data);
            Assert.IsTrue(_store.TryRestore(key, defaults, catalog: catalog));
            Assert.AreEqual(ConstructionAppearanceCatalog.Stone, defaults.Objects[0].AppearanceId);
        }
        finally
        {
            BlueprintFixtures.Destroy(block);
            UnityEngine.Object.DestroyImmediate(catalog);
        }
    }

    [Test]
    public void AFileOfTheLowerWorldKeepsItsLevels()
    {
        long key = Position2Int.Pack(2, 3);
        Assert.IsTrue(_source.TryAddObject(10, Info(1), default, 1, 7));
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] data = OlderSingleObjectFile(File.ReadAllBytes(FileOf(key)), 15);
        File.WriteAllBytes(FileOf(key), data);

        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.IsTrue(_restored.HasLevelAt(10, 7));
    }

    [Test]
    public void FilesOfAnOlderFormatAreRefused()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] good = File.ReadAllBytes(FileOf(key));
        const int oldestReadable = 8;

        for (int format = 1; format < oldestReadable; format++)
        {
            byte[] data = (byte[])good.Clone();
            BitConverter.GetBytes(format).CopyTo(data, 4);
            File.WriteAllBytes(FileOf(key), data);
            Assert.IsFalse(RestoreWithoutWarnings(_store, key, _restored), $"format {format}");
            Assert.AreEqual(0, _restored.Objects.Length, $"format {format}");
            Assert.AreEqual(0, _store.PeekErosionEpoch(key), $"format {format}");
        }
    }

    [Test]
    public void TreeSeedsRoundTripAndAFileWithoutThemStillLoads()
    {
        long key = Position2Int.Pack(1, 1);
        Assert.IsTrue(_source.TryAddObject(10, Info(1)));
        _source.Ecology = new ChunkEcology { Fertility = 0.5f, TreeSeeds = new[] { new TreeSeedCount { Sapling = 31, Seeds = 4.5f } } };
        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(1, _restored.Ecology.TreeSeeds.Length);
        Assert.AreEqual(31, _restored.Ecology.TreeSeeds[0].Sapling);
        Assert.AreEqual(4.5f, _restored.Ecology.TreeSeeds[0].Seeds);

        // Format 8 has neither the appearance field nor the seed record at its end.
        byte[] older = OlderSingleObjectFile(File.ReadAllBytes(FileOf(key)), 8, trimTail: 12);
        File.WriteAllBytes(FileOf(key), older);
        using var restored = new ChunkData();
        Assert.IsTrue(_store.TryRestore(key, restored));
        Assert.AreEqual(0.5f, restored.Ecology.Fertility);
        Assert.IsNull(restored.Ecology.TreeSeeds);
    }

    [Test]
    public void LoadedEcologyRestoresIndexOnce()
    {
        long key = Position2Int.Pack(0, 0);
        const int firstTerrainCell = 10;
        const int secondTerrainCell = 20;
        var go = new GameObject("ecology restore test");
        var map = go.AddComponent<MapGenerator>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var meat = ScriptableObject.CreateInstance<ObjectInfo>();
        var chunks = map.TestChunks;
        try
        {
            meat.EditorAssignId(1);
            meat.ConfigureFoodForTests(FoodKind.Meat);
            catalog.objectInfos.Add(meat);
            catalog.Rebuild();
            Assert.IsTrue(_source.TryAddObject(MapGenerator.BuildAnchorOf(firstTerrainCell), Info(1)));
            Assert.IsTrue(_source.TryAddObject(MapGenerator.BuildAnchorOf(secondTerrainCell), Info(1)));
            _source.Ecology = new ChunkEcology { Fertility = 0.75f, Depletion = 0.3f, SoilEnergy = 12.5f };
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = firstTerrainCell, Energy = 2.5f, TabooColony = 8,
                StrainId = 42, LineageId = 99, Codons = new ushort[] { 1, 7, 42 } });
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = secondTerrainCell, Energy = 4f });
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
            var infected = _restored.Ecology.Corpses.Find(c => c.Cell == firstTerrainCell);
            Assert.AreEqual(2.5f, infected.Energy);
            Assert.AreEqual(8, infected.TabooColony);
            CollectionAssert.AreEqual(new ushort[] { 1, 7, 42 }, infected.Codons);
            Assert.IsNull(_restored.Ecology.Corpses.Find(c => c.Cell == secondTerrainCell).Codons);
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
        const int terrainCell = 10;
        var go = new GameObject("delayed ecology restore test");
        var map = go.AddComponent<MapGenerator>();
        var catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var meat = ScriptableObject.CreateInstance<ObjectInfo>();
        var chunks = map.TestChunks;
        try
        {
            Assert.IsTrue(_source.TryAddObject(MapGenerator.BuildAnchorOf(terrainCell), Info(1)));
            _source.Ecology = new ChunkEcology { Fertility = 0.75f, Depletion = 0.3f, SoilEnergy = 12.5f };
            _source.Ecology.Corpses.Add(new ChunkCorpse { Cell = terrainCell, Energy = 2.5f, TabooColony = 8,
                StrainId = 42, LineageId = 99, Codons = new ushort[] { 1, 7, 42 } });
            Assert.IsTrue(_store.TrySave(key, _source));
            Assert.IsTrue(_store.TryRestore(key, _restored));
            chunks[key] = _restored;
            var index = new ChunkFoodIndex(map, catalog);
            map.BindChunkEcology(index.CaptureChunk, index.RestoreLoadedChunk);
            Assert.IsTrue(_restored.EcologyPending);
            Assert.AreEqual(1, _restored.Ecology.Corpses.Count);

            meat.EditorAssignId(1);
            meat.ConfigureFoodForTests(FoodKind.Meat);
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
        var oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        var chunks = map.TestChunks;
        long key = Position2Int.Pack(0, 0);
        try
        {
            typeof(SimulationRules).GetField("soilReturnFraction", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, 1f);
            SimulationRules.Bind(rules);
            chunks[key] = _source;
            map.SetTestStore(_store);
            var index = new ChunkFoodIndex(map, catalog);
            map.BindChunkEcology(index.CaptureChunk, index.RestoreLoadedChunk);
            Assert.IsFalse(_source.NeedsSave);
            Assert.AreEqual(12f, index.ReturnToSoil(1f, 1f, 12f));
            Assert.IsTrue(_source.NeedsSave);
            map.SaveModifiedChunks(true);
            Assert.IsFalse(_source.NeedsSave);
            Assert.IsTrue(_store.TryRestore(key, _restored));
            Assert.AreEqual(12f, _restored.Ecology.SoilEnergy);
        }
        finally
        {
            chunks.TryRemove(key, out _);
            map.SetTestStore(null);
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(catalog);
            SimulationRules.Bind(oldRules);
            UnityEngine.Object.DestroyImmediate(rules);
        }
    }

    [Test]
    public void EvictionOnlyChangesTheLiveSessionUntilPublication()
    {
        long key = Position2Int.Pack(4, -2);
        Assert.IsTrue(_store.TrySave(key, _source));
        byte[] before = File.ReadAllBytes(FileOf(key));
        _store.BeginSession();
        Assert.IsTrue(_source.TryAddObject(5, Info(1)));
        Assert.IsTrue(_store.TrySave(key, _source));
        Assert.IsTrue(_store.TryRestore(key, _restored));
        Assert.AreEqual(1, _restored.Objects.Length);
        string stage = Directory.CreateDirectory(Path.Combine(WorldRegistry.GetWorldDirectory(_worldId), "stage")).FullName;
        _store.StageEvictions(stage);
        Assert.IsTrue(File.Exists(Path.Combine(stage, Path.GetFileName(FileOf(key)))));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(FileOf(key)));
    }

    [Test]
    public void SnapshotFromAnotherSeedIsIgnored()
    {
        long key = Position2Int.Pack(0, 0);
        Assert.IsTrue(_source.TryAddObject(5, Info(1)));
        Assert.IsTrue(_store.TrySave(key, _source));

        var otherSeedStore = ChunkStore.ForWorld(_worldId, Seed + 1);

        Assert.IsFalse(RestoreWithoutWarnings(otherSeedStore, key, _restored));
        byte[] before = File.ReadAllBytes(FileOf(key));
        Assert.IsFalse(otherSeedStore.TrySave(key, _source));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(FileOf(key)));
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

    private static bool RestoreWithoutWarnings(ChunkStore store, long key, ChunkData target, long worldTick = 0L, ObjectInfoRegistry catalog = null)
    {
        LogType previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Error;
        try { return store.TryRestore(key, target, worldTick, catalog); }
        finally { Debug.unityLogger.filterLogType = previousFilter; }
    }

    private void AssertRestoreRefused(long key, byte[] data, string what, bool expectWarning = false)
    {
        File.WriteAllBytes(FileOf(key), data);
        bool restored = expectWarning ? _store.TryRestore(key, _restored) : RestoreWithoutWarnings(_store, key, _restored);
        Assert.IsFalse(restored, what);
        Assert.AreEqual(0, _restored.Objects.Length, what);
        Assert.AreEqual(0, _restored.HeightEdits.Count, what);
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

            Assert.IsTrue(RestoreWithoutWarnings(_store, key, _restored, 0L, catalog));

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

        var padded = new byte[ChunkStore.MaxFileBytes + 1];
        Array.Copy(good, padded, good.Length);
        LogAssert.Expect(LogType.Warning, $"[ChunkStore] Chunk {key}: file is larger than {ChunkStore.MaxFileBytes} bytes, file ignored");
        AssertRestoreRefused(key, padded, "padded", expectWarning: true);

        File.WriteAllBytes(FileOf(key), good);
        Assert.IsTrue(_store.TryRestore(key, _restored));
    }

    [Test]
    [Category("Fuzz")]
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
            Assert.DoesNotThrow(() => RestoreWithoutWarnings(_store, key, _restored), $"iteration {i}");
            _restored.ClearObjects();
        }
    }

    [Test]
    public void PreBuildGridFilesAreRefusedEverywhere()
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
            BitConverter.GetBytes(7).CopyTo(data, 4);
            File.WriteAllBytes(FileOf(key), data);
            _source.ClearObjects();
        }

        Assert.AreEqual(0, store.PeekErosionEpoch(valley));
        Assert.IsFalse(RestoreWithoutWarnings(store, valley, _restored));
        Assert.AreEqual(0, store.PeekErosionEpoch(plateau));
        Assert.IsFalse(RestoreWithoutWarnings(store, plateau, _restored));
        Assert.AreEqual(0, _restored.Objects.Length);
    }
}
