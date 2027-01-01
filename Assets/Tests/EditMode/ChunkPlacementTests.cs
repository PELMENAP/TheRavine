using NUnit.Framework;
using UnityEngine;
using System;
using TheRavine.Extensions;
using TheRavine.Generator;

[Category("Core")]
public class ChunkPlacementTests
{
    private ChunkData _chunk;

    [SetUp]
    public void SetUp() => _chunk = new ChunkData();

    [TearDown]
    public void TearDown() => _chunk.Dispose();

    private static ObjectInstInfo Info(int prefab = 1) => new ObjectInstInfo(Vector3.zero, prefab, 1);

    [Test]
    public void StackChangesPersistWithoutInvalidatingScenery()
    {
        Assert.IsTrue(_chunk.TryAddObject(12, Info()));
        int scene = _chunk.SceneryVersion, version = _chunk.Version;
        Assert.IsTrue(_chunk.TryAddObjectAmount(12, 1, 1, 10, out _));
        Assert.Greater(_chunk.Version, version);
        Assert.AreEqual(scene, _chunk.SceneryVersion);
        Assert.IsTrue(_chunk.RemoveObject(12));
        Assert.AreNotEqual(scene, _chunk.SceneryVersion);
        Assert.AreEqual(0, _chunk.Objects.Length);
    }

    [Test]
    [Category("Performance")]
    public void DryCoverageNeedsEveryBorderAndTracksEdits()
    {
        var go = new GameObject("coverage");
        var map = go.AddComponent<MapGenerator>();
        try
        {
            Assert.IsFalse(map.TerrainAbove(0, 0, MapGenerator.chunkSize, 3f));
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
            {
                var chunk = new ChunkData();
                map.TestChunks[Position2Int.Pack(x, z)] = chunk;
                for (int i = 0; i < ChunkData.TerrainCells; i++) chunk.HeightRaw[i] = 4f;
            }
            Assert.IsTrue(map.TerrainAbove(0, 0, MapGenerator.chunkSize, 3f));
            Assert.IsFalse(map.TerrainAbove(0, 0, MapGenerator.chunkSize, 4f));
            var edge = map.TestChunks[Position2Int.Pack(1, 0)];
            edge.SetHeight(0, 2f);
            Assert.IsFalse(map.TerrainAbove(0, 0, MapGenerator.chunkSize, 3f));
            edge.SetHeight(0, 4f);
            Assert.IsTrue(map.TerrainAbove(0, 0, MapGenerator.chunkSize, 3f));
            AllocationAssert.Zero(() => map.TerrainAbove(0, 0, MapGenerator.chunkSize, 3f), 64, "dry coverage");
        }
        finally
        {
            foreach (var pair in map.TestChunks) pair.Value.Dispose();
            map.TestChunks.Clear();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void HeightRangeMatchesDirectScanAcrossEdits()
    {
        var random = new System.Random(737);
        for (int edit = 0; edit < 40; edit++)
        {
            _chunk.SetHeight(random.Next(ChunkData.TerrainCells), random.Next(-100, 100));
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            for (int i = 0; i < ChunkData.TerrainCells; i++)
            {
                low = Mathf.Min(low, _chunk.HeightRaw[i]);
                high = Mathf.Max(high, _chunk.HeightRaw[i]);
            }
            Assert.AreEqual(low, _chunk.TerrainRange().x);
            Assert.AreEqual(high, _chunk.TerrainRange().y);
        }
    }

    [Test]
    public void SecondaryCellsAreOccupiedAndNeighboursStayFree()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11, 74 }, 1, out PlacementResult result));
        Assert.AreEqual(PlacementResult.Ok, result);

        Assert.IsTrue(_chunk.HasLevelAt(11, 0));
        Assert.IsTrue(_chunk.HasLevelAt(74, 0));
        Assert.IsFalse(_chunk.HasLevelAt(12, 0));

        Assert.IsFalse(_chunk.TryAddObject(74, Info(), default, 1, out result));
        Assert.AreEqual(PlacementResult.Occupied, result);
        Assert.IsFalse(_chunk.TryAddObject(12, Info(), new[] { 11 }, 1, out result));
        Assert.AreEqual(PlacementResult.Occupied, result);
        Assert.IsTrue(_chunk.TryAddObject(12, Info(), default, 1, out result));
    }

    [Test]
    public void SecondaryCellResolvesToTheSameObject()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(7), new[] { 11 }));

        Assert.IsTrue(_chunk.TryGetObject(11, out ObjectInstInfo info));
        Assert.AreEqual(7, info.PrefabID);
        Assert.AreEqual(10, info.PrimaryIdx);
        Assert.AreEqual(1, info.SecondaryCount);
    }

    [Test]
    public void RemovingThroughSecondaryCellFreesEveryCell()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11, 12 }, 2));

        Assert.IsTrue(_chunk.RemoveObject(12));

        Assert.AreEqual(0, _chunk.Objects.Length);
        for (int cell = 10; cell <= 12; cell++)
        {
            Assert.IsFalse(_chunk.HasLevelAt(cell, 0));
            Assert.IsFalse(_chunk.HasLevelAt(cell, 1));
            Assert.IsFalse(_chunk.TryGetObject(cell, out _));
        }
        Assert.IsTrue(_chunk.TryAddObject(11, Info(), new[] { 10, 12 }, 2));
    }

    [Test]
    public void RejectionReasonsAreReported()
    {
        Assert.IsFalse(_chunk.TryAddObject(-1, Info(), default, 1, out PlacementResult result));
        Assert.AreEqual(PlacementResult.OutOfBounds, result);

        Assert.IsFalse(_chunk.TryAddObject(10, Info(), new[] { ChunkData.BuildCells }, 1, out result));
        Assert.AreEqual(PlacementResult.OutOfBounds, result);

        Assert.IsFalse(_chunk.TryAddObject(10, Info(), new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, 1, out result));
        Assert.AreEqual(PlacementResult.TooManyCells, result);

        Assert.IsFalse(_chunk.TryAddObject(10, Info(), default, 0, out result));
        Assert.AreEqual(PlacementResult.InvalidLevels, result);

        Assert.IsFalse(_chunk.TryAddObject(10, Info(), new[] { 10 }, 1, out result));
        Assert.AreEqual(PlacementResult.Occupied, result);

        Assert.IsFalse(_chunk.TryAddObject(10, Info(), new[] { 11, 11 }, 1, out result));
        Assert.AreEqual(PlacementResult.Occupied, result);

        Assert.AreEqual(0, _chunk.Objects.Length);
    }

    [Test]
    public void RepeatedConstructionAtTheSameCellIsOccupied()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11 }, 3, out PlacementResult result));

        Assert.IsFalse(_chunk.TryAddObject(10, Info(), new[] { 11 }, 3, out result));
        Assert.AreEqual(PlacementResult.Occupied, result);
    }

    [Test]
    public void UpperLevelIntersectionIsRejected()
    {
        Assert.IsTrue(_chunk.TryAddObject(30, Info(), default, 1, 2));

        Assert.IsFalse(_chunk.TryAddObject(20, Info(), new[] { 30 }, 3, out PlacementResult result));
        Assert.AreEqual(PlacementResult.UpperLevelOccupied, result);

        Assert.IsTrue(_chunk.TryAddObject(20, Info(), new[] { 30 }, 2, out result));
        Assert.AreEqual(PlacementResult.Ok, result);
    }

    [Test]
    public void NaturalObjectBlocksTheFourBuildCellsItCoversAndNothingElse()
    {
        var tree = ScriptableObject.CreateInstance<ObjectInfo>();
        try
        {
            long world = Position2Int.Pack(40, 52);
            Vector2Int anchor = Footprint.Anchor(tree, Position2Int.UnpackToVector(world));
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            int count = Footprint.Resolve(tree, anchor, cells);
            Assert.AreEqual(3, count);

            Span<int> secondary = stackalloc int[ObjectInstInfo.MaxSecondary];
            for (int i = 0; i < count; i++) secondary[i] = MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(cells[i]));
            int primary = MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(anchor));
            Assert.AreEqual(MapGenerator.BuildAnchorOf(MapGenerator.WorldToLocalIdxTerrain(world)), primary);

            Assert.IsTrue(_chunk.TryAddObject(primary, Info(5), secondary[..count].ToArray(), 1, out PlacementResult result));
            Assert.AreEqual(PlacementResult.Ok, result);

            int occupied = 0;
            for (int i = 0; i < ChunkData.BuildCells; i++)
                if (_chunk.Occupancy[i] != 0) occupied++;
            Assert.AreEqual(MapGenerator.BuildSub * MapGenerator.BuildSub, occupied);

            int x = MapGenerator.BuildCellX(primary), z = MapGenerator.BuildCellZ(primary);
            for (int dz = -1; dz <= MapGenerator.BuildSub; dz++)
            for (int dx = -1; dx <= MapGenerator.BuildSub; dx++)
            {
                bool covered = dx >= 0 && dx < MapGenerator.BuildSub && dz >= 0 && dz < MapGenerator.BuildSub;
                Assert.AreEqual(covered, _chunk.HasLevelAt(MapGenerator.BuildIdx(x + dx, z + dz), 0), $"cell {dx},{dz}");
            }

            Assert.IsTrue(_chunk.TryGetObject(MapGenerator.BuildIdx(x + 1, z + 1), out ObjectInstInfo found));
            Assert.AreEqual(5, found.PrefabID);
            Assert.AreEqual(primary, found.PrimaryIdx);
            Assert.IsTrue(_chunk.TryAddObject(MapGenerator.BuildIdx(x + 2, z), Info(), default, 1));
            Assert.IsFalse(_chunk.TryAddObject(MapGenerator.BuildIdx(x + 1, z), Info(), default, 1));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(tree);
        }
    }

    [Test]
    public void BuildGridBlockSitsOnOneOddBuildCellInsideATerrainCellOfItsOwn()
    {
        var block = ScriptableObject.CreateInstance<ObjectInfo>();
        typeof(ObjectInfo).GetField("buildGrid", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(block, true);
        try
        {
            long world = Position2Int.Pack(41, 53);
            Assert.AreEqual(world, Footprint.Anchor(block, world));
            Assert.AreEqual(0, Footprint.Count(block));

            int primary = MapGenerator.WorldToLocalIdxBuild(world);
            Assert.IsTrue(_chunk.TryAddObject(primary, Info(6), default, 1));

            int sibling = MapGenerator.BuildIdx(MapGenerator.BuildCellX(primary) - 1, MapGenerator.BuildCellZ(primary));
            Assert.IsFalse(_chunk.HasLevelAt(sibling, 0));
            Assert.IsTrue(_chunk.TryAddObject(sibling, Info(7), default, 1));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(block);
        }
    }
}
