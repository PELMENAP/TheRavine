using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.Extensions;
using UnityEngine;

[Category("Core")]
public class FireMathTests
{
    [Test]
    public void WorldSnapshotRejectsOldSubscriptionAndOldRevision()
    {
        Assert.IsTrue(WorldSnapshotStream.AcceptWorldSnapshot(2, 2, 3, true, 2));
        Assert.IsFalse(WorldSnapshotStream.AcceptWorldSnapshot(1, 2, 4, true, 2));
        Assert.IsFalse(WorldSnapshotStream.AcceptWorldSnapshot(2, 2, 1, true, 2));
        Assert.IsFalse(WorldSnapshotStream.AcceptWorldSnapshot(0, 0, 3, false, 0));
    }
    private static FireRules Rules() => new()
    {
        defaultSize = 1f,
        minSize = 0.25f,
        maxSize = 8f,
        burnSeconds = 6f,
        burnSizeExponent = 0.5f,
        heatRadiusPerSize = 0.5f,
        spreadReachPerSize = 1.5f,
        spreadMaxReach = 6f,
        spreadAttemptsPerSize = 8f,
        spreadMaxAttempts = 32,
    };

    [Test]
    public void SizeIsShapeHeightOrDefault()
    {
        FireRules r = Rules();
        Assert.AreEqual(1f, FireMath.Size(default, r), 1e-6f);
        Assert.AreEqual(3f, FireMath.Size(CollisionShape.Cylinder(0.5f, 3f), r), 1e-6f);
        Assert.AreEqual(2f, FireMath.Size(CollisionShape.Box(new float2(1f, 1f), 2f), r), 1e-6f);
        Assert.AreEqual(8f, FireMath.Size(CollisionShape.Cylinder(0.5f, 40f), r), 1e-6f);
        Assert.AreEqual(0.25f, FireMath.Size(CollisionShape.Cylinder(0.5f, 0.01f), r), 1e-6f);
    }

    [Test]
    public void LargerFiresBurnLongerAndSpreadFurther()
    {
        FireRules r = Rules();
        Assert.AreEqual(6f, FireMath.BurnSeconds(1f, r), 1e-5f);
        Assert.AreEqual(12f, FireMath.BurnSeconds(4f, r), 1e-4f);

        Assert.AreEqual(1.5f, FireMath.SpreadReach(1f, r), 1e-6f);
        Assert.AreEqual(1f, FireMath.SpreadReach(0.25f, r), 1e-6f);
        Assert.AreEqual(6f, FireMath.SpreadReach(8f, r), 1e-6f);

        Assert.AreEqual(8, FireMath.SpreadAttempts(1f, r));
        Assert.AreEqual(2, FireMath.SpreadAttempts(0.25f, r));
        Assert.AreEqual(32, FireMath.SpreadAttempts(8f, r));

        Assert.Greater(FireMath.HeatRadius(4f, r), FireMath.HeatRadius(1f, r));
    }

    [Test]
    public void FalloffAndCoverShrinkWithDistance()
    {
        Assert.Greater(FireMath.SpreadFalloff(1f, 3f), FireMath.SpreadFalloff(3f, 3f));
        Assert.AreEqual(0f, FireMath.SpreadFalloff(10f, 3f), 1e-6f);

        Assert.AreEqual(1f, FireMath.HeatCover(0f, 2f), 1e-6f);
        Assert.AreEqual(0.5f, FireMath.HeatCover(1.5f, 2f), 1e-6f);
        Assert.AreEqual(0f, FireMath.HeatCover(2.5f, 2f), 1e-6f);
    }

    [Test]
    public void WinterStopsIgnition()
    {
        Assert.AreEqual(0f, FireMath.SeasonFactor(1f, true, 0.5f), 1e-6f);
        Assert.AreEqual(1.5f, FireMath.SeasonFactor(1f, false, 0.5f), 1e-6f);
        Assert.AreEqual(0.5f, FireMath.SeasonFactor(-1f, false, 0.5f), 1e-6f);
    }

    [Test]
    public void QuenchNeedGrowsWithSize()
    {
        FireRules r = Rules();
        float previous = 0f;
        for (float size = r.minSize; size <= r.maxSize; size += 0.25f)
        {
            float need = FireMath.QuenchNeed(size, r);
            Assert.Greater(need, previous);
            previous = need;
        }
        Assert.AreEqual(r.quenchPerSize, FireMath.QuenchNeed(1f, r), 1e-6f);
    }

    [Test]
    public void RainDampIsOneWithoutWaterAndZeroAtFullRainOrWetTarget()
    {
        FireRules r = Rules();
        Assert.AreEqual(1f, FireMath.RainDamp(0f, 0f, r), 1e-6f);
        Assert.AreEqual(0f, FireMath.RainDamp(1f, 0f, r), 1e-6f);
        Assert.AreEqual(0f, FireMath.RainDamp(0f, r.wetIgnitionLimit, r), 1e-6f);
        Assert.AreEqual(0f, FireMath.RainDamp(0f, 1f, r), 1e-6f);
        Assert.Greater(FireMath.RainDamp(0.2f, 0f, r), FireMath.RainDamp(0.6f, 0f, r));
        Assert.Greater(FireMath.RainDamp(0f, 0.1f, r), FireMath.RainDamp(0f, 0.5f, r));
    }

    [Test]
    public void RainStretchesBurnTimeButNeverStopsIt()
    {
        FireRules r = Rules();
        Assert.AreEqual(1f, FireMath.BurnRate(0f, r), 1e-6f);
        Assert.Less(FireMath.BurnRate(0.5f, r), 1f);
        Assert.Greater(FireMath.BurnRate(1f, r), 0f);
    }

    [Test]
    public void OneStepOfHeavyRainQuenchesTheSmallestFireButNotTheLargest()
    {
        FireRules r = Rules();
        float rain = 1f;
        float step = r.stepInterval;
        Assert.GreaterOrEqual(rain * step, FireMath.QuenchNeed(r.minSize, r));
        Assert.Less(rain * step, FireMath.QuenchNeed(r.maxSize, r));
        Assert.Greater(FireMath.QuenchNeed(r.maxSize, r) / (0.5f * step), 60f);
    }
    [Test]
    public void SnapshotKeepsExistingFireWhenBurningLimitIsReduced()
    {
        var go = new GameObject("fire limit snapshot test");
        var map = go.AddComponent<MapGenerator>();
        var rules = Rules();
        rules.maxBurning = 1;
        var fire = new FireEvent(null, map, null, rules);
        try
        {
            long chunk = Position2Int.Pack(0, 0);
            var cells = new[]
            {
                new FireSnapshotCell { Cell = Position2Int.Pack(4, 5), Left = 3f, Total = 6f, Size = 1f },
                new FireSnapshotCell { Cell = Position2Int.Pack(5, 5), Left = 4f, Total = 6f, Size = 1f }
            };
            Assert.IsTrue(fire.ApplyChunkSnapshot(chunk, 1, cells, cells.Length));
            Assert.AreEqual(2, fire.BurningCount);
            Assert.IsTrue(fire.ApplyChunkSnapshot(chunk, 2, cells, 0));
            Assert.AreEqual(0, fire.BurningCount);
        }
        finally
        {
            fire.Dispose();
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void SnapshotReplacesOnlyItsChunkAndRejectsLateOrInvalidData()
    {
        var go = new GameObject("fire snapshot test");
        var map = go.AddComponent<MapGenerator>();
        var rules = Rules();
        rules.maxBurning = 8;
        var fire = new FireEvent(null, map, null, rules);
        try
        {
            long chunk = Position2Int.Pack(0, 0);
            long otherChunk = Position2Int.Pack(1, 0);
            long cell = Position2Int.Pack(4, 5);
            long otherCell = Position2Int.Pack(65, 5);
            var first = new[] { new FireSnapshotCell { Cell = cell, Left = 3f, Total = 6f, Size = 1f } };
            var other = new[] { new FireSnapshotCell { Cell = otherCell, Left = 4f, Total = 6f, Size = 1f } };
            Assert.IsTrue(fire.ApplyChunkSnapshot(chunk, 2, first, 1));
            Assert.IsTrue(fire.ApplyChunkSnapshot(otherChunk, 2, other, 1));
            Assert.AreEqual(2, fire.BurningCount);
            Assert.IsTrue(fire.ApplyChunkSnapshot(chunk, 3, first, 0));
            Assert.AreEqual(1, fire.BurningCount);
            Assert.IsFalse(fire.ApplyChunkSnapshot(chunk, 2, first, 1));
            Assert.AreEqual(1, fire.BurningCount);
            first[0].Left = float.NaN;
            Assert.IsFalse(fire.ApplyChunkSnapshot(chunk, 4, first, 1));
            Assert.AreEqual(1, fire.BurningCount);
            var buffer = new FireSnapshotCell[8];
            Assert.AreEqual(1, fire.CopyChunkSnapshot(otherChunk, buffer));
            Assert.AreEqual(otherCell, buffer[0].Cell);
            fire.UnloadSnapshot(otherChunk);
            Assert.AreEqual(0, fire.BurningCount);
            Assert.IsFalse(FireSnapshotStream.ApplyReceivedSnapshot(fire, otherChunk, 1, 2, 1, other, 1));
            Assert.AreEqual(0, fire.BurningCount);
            Assert.IsTrue(FireSnapshotStream.ApplyReceivedSnapshot(fire, otherChunk, 2, 2, 2, other, 1));
            Assert.AreEqual(1, fire.BurningCount);
            var duplicate = new[] { other[0], other[0] };
            Assert.IsFalse(fire.ApplyChunkSnapshot(otherChunk, 3, duplicate, 2));
            Assert.AreEqual(1, fire.BurningCount);
        }
        finally
        {
            fire.Dispose();
            Object.DestroyImmediate(go);
        }
    }

}
