using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntityControl;
using TheRavine.Generator;

public class PlacementPreviewTests
{
    [Test]
    public void NothingPlaceableHidesThePreview()
    {
        Assert.AreEqual(PlacementPreviewState.Hidden, PlacementPreviewRules.Resolve(false, WorldEditResult.Ok, true));
        Assert.AreEqual(PlacementPreviewState.Hidden, PlacementPreviewRules.Resolve(false, WorldEditResult.Rejected, false));
    }

    [Test]
    public void FreeCellInReachIsFree()
    {
        Assert.AreEqual(PlacementPreviewState.Free, PlacementPreviewRules.Resolve(true, WorldEditResult.Ok, true));
    }

    [Test]
    public void RefusalOrDistanceIsBlocked()
    {
        Assert.AreEqual(PlacementPreviewState.Blocked, PlacementPreviewRules.Resolve(true, WorldEditResult.Ok, false));
        Assert.AreEqual(PlacementPreviewState.Blocked, PlacementPreviewRules.Resolve(true, WorldEditResult.Rejected, true));
        Assert.AreEqual(PlacementPreviewState.Blocked, PlacementPreviewRules.Resolve(true, WorldEditResult.NotPlaceable, true));
        Assert.AreEqual(PlacementPreviewState.Blocked, PlacementPreviewRules.Resolve(true, WorldEditResult.Refused, true));
    }

    [Test]
    public void ReachUsesCrosshairDistancePlusTolerance()
    {
        float2 from = new float2(10f, 10f);
        Assert.IsTrue(PlacementPreviewRules.InReach(from, new float2(14f, 10f), 2f, 2f));
        Assert.IsFalse(PlacementPreviewRules.InReach(from, new float2(14.5f, 10f), 2f, 2f));
        Assert.IsTrue(PlacementPreviewRules.InReach(from, from, 0f, 0f));
        Assert.IsFalse(PlacementPreviewRules.InReach(from, new float2(10f, 10.1f), -1f, -1f));
    }

    [Test]
    public void CanAddAgreesWithTryAddObjectAndWritesNothing()
    {
        using var chunk = new ChunkData();
        var info = new ObjectInstInfo(Vector3.zero, 1, 1);
        Assert.IsTrue(chunk.TryAddObject(10, in info, new[] { 11 }, 1, 0, out _));

        int version = chunk.Version;
        int objects = chunk.Objects.Length;

        var cases = new (int primary, int[] extra, int levels, int baseLevel)[]
        {
            (12, new int[0], 1, 0),
            (10, new int[0], 1, 0),
            (12, new[] { 11 }, 1, 0),
            (-1, new int[0], 1, 0),
            (12, new int[0], 0, 0),
            (12, new int[0], 2, 0),
        };

        foreach (var c in cases)
        {
            PlacementResult probe = chunk.CanAdd(c.primary, c.extra, c.levels, c.baseLevel);
            Assert.AreEqual(version, chunk.Version);
            Assert.AreEqual(objects, chunk.Objects.Length);
            Assert.AreEqual(0, chunk.Occupancy[12]);

            using var copy = new ChunkData();
            Assert.IsTrue(copy.TryAddObject(10, in info, new[] { 11 }, 1, 0, out _));
            bool added = copy.TryAddObject(c.primary, in info, c.extra, c.levels, c.baseLevel, out PlacementResult real);
            Assert.AreEqual(real, probe);
            Assert.AreEqual(added, probe == PlacementResult.Ok);
        }
    }

    [Test]
    public void CanAddReportsBlockedAbove()
    {
        using var chunk = new ChunkData();
        var info = new ObjectInstInfo(Vector3.zero, 1, 1);
        Assert.IsTrue(chunk.TryAddObject(20, in info, default, 2, 0, out _));

        Assert.AreEqual(PlacementResult.UpperLevelOccupied, chunk.CanAdd(20, default, 1, 1));
        Assert.AreEqual(PlacementResult.Occupied, chunk.CanAdd(20, default, 1, 0));
        Assert.AreEqual(PlacementResult.Ok, chunk.CanAdd(21, default, 1, 0));
    }
}
