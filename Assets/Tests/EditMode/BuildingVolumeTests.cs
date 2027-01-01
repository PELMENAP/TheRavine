using NUnit.Framework;
using UnityEngine;
using TheRavine.Generator;

[Category("Core")]
public class BuildingVolumeTests
{
    private ChunkData _chunk;

    [SetUp]
    public void SetUp() => _chunk = new ChunkData();

    [TearDown]
    public void TearDown() => _chunk.Dispose();

    private static ObjectInstInfo Info() => new ObjectInstInfo(Vector3.zero, 1, 1);

    [Test]
    public void TwoLevelBuildingOccupiesBothLevelsOfItsCell()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), default, 2));

        Assert.IsTrue(_chunk.HasLevelAt(10, 0));
        Assert.IsTrue(_chunk.HasLevelAt(10, 1));
        Assert.IsFalse(_chunk.HasLevelAt(10, 2));
        Assert.IsFalse(_chunk.HasLevelAt(11, 1));
    }

    [Test]
    public void AdjacentBuildingsDoNotIntersect()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11 }, 2));
        Assert.IsTrue(_chunk.TryAddObject(12, Info(), default, 2));

        Assert.IsFalse(_chunk.TryAddObject(11, Info(), default, 2));
        Assert.IsFalse(_chunk.TryAddObject(12, Info(), default, 1));
    }

    [Test]
    public void VolumeIsRegisteredOnlyForMultiLevelBuildingsAndListsEveryLevel()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11 }, 2));
        Assert.IsTrue(_chunk.TryAddObject(30, Info(), default, 1));

        Assert.AreEqual(1, _chunk.BuildingCount);
        Assert.IsTrue(_chunk.TryGetBuilding(10, out BuildingVolume volume));
        Assert.AreEqual(2, volume.Levels);
        Assert.AreEqual(4, volume.Cells.Length);
        Assert.IsFalse(_chunk.TryGetBuilding(30, out _));
    }

    [Test]
    public void RemovingBuildingFreesItsLevelsAndRegistryEntry()
    {
        Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11 }, 2));

        Assert.IsTrue(_chunk.RemoveObject(11));

        Assert.IsFalse(_chunk.HasLevelAt(10, 1));
        Assert.IsFalse(_chunk.HasLevelAt(11, 1));
        Assert.IsFalse(_chunk.TryGetBuilding(10, out _));
        Assert.AreEqual(0, _chunk.BuildingCount);
    }

    [Test]
    public void EveryLevelUpToTheHighestIsTakenAndFreedOnItsOwn()
    {
        int top = ObjectInfo.MaxLevels - 1;
        for (int level = 0; level <= top; level++) Assert.IsTrue(_chunk.TryAddObject(10, Info(), new[] { 11 }, 1, level), $"level {level}");
        Assert.AreEqual(top, _chunk.UpperCount[10]);

        Assert.IsFalse(_chunk.TryAddObject(11, Info(), default, 1, 40, out PlacementResult result));
        Assert.AreEqual(PlacementResult.UpperLevelOccupied, result);

        Assert.IsTrue(_chunk.RemoveObject(11, 40));
        Assert.IsFalse(_chunk.HasLevelAt(10, 40));
        Assert.IsTrue(_chunk.HasLevelAt(10, 39));
        Assert.IsTrue(_chunk.HasLevelAt(11, top));
        Assert.IsTrue(_chunk.TryAddObject(11, Info(), default, 1, 40));

        for (int level = 0; level <= top; level++) _chunk.RemoveObject(10, level);
        Assert.IsFalse(_chunk.HasRoofAt(10));
        Assert.IsTrue(_chunk.HasRoofAt(11));
    }

    [Test]
    public void LevelsOutsideRangeAreRejected()
    {
        Assert.IsFalse(_chunk.TryAddObject(10, Info(), default, 0));
        Assert.IsFalse(_chunk.TryAddObject(10, Info(), default, ObjectInfo.MaxLevels + 1));
    }

    [Test]
    public void TwoByTwoBuildingOnBuildCellsListsEveryCellOfEveryLevel()
    {
        int anchor = MapGenerator.BuildIdx(20, 30);
        int[] others = { MapGenerator.BuildIdx(21, 30), MapGenerator.BuildIdx(20, 31), MapGenerator.BuildIdx(21, 31) };

        Assert.IsTrue(_chunk.TryAddObject(anchor, Info(), others, 2));

        Assert.IsTrue(_chunk.TryGetBuilding(anchor, out BuildingVolume volume));
        Assert.AreEqual(8, volume.Cells.Length);
        Assert.IsTrue(_chunk.HasLevelAt(MapGenerator.BuildIdx(21, 31), 1));
        Assert.IsFalse(_chunk.HasLevelAt(MapGenerator.BuildIdx(22, 30), 1));
        Assert.IsFalse(_chunk.HasLevelAt(MapGenerator.BuildIdx(20, 32), 0));
        Assert.IsTrue(_chunk.HasRoofAt(MapGenerator.BuildIdx(20, 31)));
        Assert.IsFalse(_chunk.HasRoofAt(MapGenerator.BuildIdx(19, 31)));
    }

    [Test]
    public void BuildingOnTheLastBuildCellOfTheChunkIsAccepted()
    {
        int last = MapGenerator.BuildIdx(MapGenerator.BuildSide - 1, MapGenerator.BuildSide - 1);

        Assert.IsTrue(_chunk.TryAddObject(last, Info(), default, 2));
        Assert.IsTrue(_chunk.HasLevelAt(last, 1));
        Assert.IsFalse(_chunk.TryAddObject(MapGenerator.BuildCells, Info(), default, 1, out PlacementResult result));
        Assert.AreEqual(PlacementResult.OutOfBounds, result);
    }
}
