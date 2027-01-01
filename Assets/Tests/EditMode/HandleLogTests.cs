using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using Unity.Mathematics;

[Category("Core")]
public class HandleLogTests
{
    [Test]
    public void EachPutIsAnsweredOnceByWhoTookIt()
    {
        var stats = new ColonyStats();
        var log = new HandleLog();
        log.NotePut(1L, 7, stats, 10f);
        log.NotePut(2L, 7, stats, 30f);
        log.NotePut(3L, 7, stats, 20f);
        Assert.AreEqual(3, stats.ThingsPut);
        Assert.AreEqual(60.0, stats.ThingsMovedDistance, 1e-4);

        log.NoteTaken(1L, 7);
        log.NoteTaken(2L, 8);
        log.NoteCritter(3L);
        log.NoteTaken(1L, 8);
        log.NoteCritter(4L);
        Assert.AreEqual(1, stats.ThingsRetakenSelf);
        Assert.AreEqual(1, stats.ThingsRetakenOther);
        Assert.AreEqual(1, stats.PilesEatenCritter);
    }

    [Test]
    [Category("Performance")]
    public void TheOldestPutIsForgottenFirstAndNothingIsAllocated()
    {
        var stats = new ColonyStats();
        var log = new HandleLog();
        for (int i = 0; i <= HandleLog.Capacity; i++) log.NotePut(100 + i, 1, stats, 0f);
        log.NoteTaken(100L, 1);
        Assert.AreEqual(0, stats.ThingsRetakenSelf);
        log.NoteTaken(101L, 1);
        Assert.AreEqual(1, stats.ThingsRetakenSelf);
        AllocationAssert.Zero(() => log.NotePut(5L, 1, stats, 1f), 300, "HandleLog.NotePut");
    }

    [Test]
    public void ThePlayerLearnsFromAThingBroughtFarEnoughOnly()
    {
        var hands = new PlayerHandling();
        hands.NotePicked(9, 1, Position2Int.Pack(0, 0));
        Assert.IsFalse(hands.TryPut(9, new float2(5f, 0f), 20f, out bool moved));
        Assert.IsFalse(moved);

        hands.NotePicked(9, 2, Position2Int.Pack(0, 0));
        Assert.IsTrue(hands.TryPut(9, new float2(25f, 0f), 20f, out moved));
        Assert.IsTrue(moved);
        Assert.IsFalse(hands.TryPut(9, new float2(5f, 0f), 20f, out _));

        Assert.IsTrue(hands.TryPut(9, new float2(5f, 0f), 20f, out moved), "a thing that was made has no origin");
        Assert.IsFalse(moved);
    }
}
