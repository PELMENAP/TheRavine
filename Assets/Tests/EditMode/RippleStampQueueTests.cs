using NUnit.Framework;
using UnityEngine;

[Category("Core")]
public class RippleStampQueueTests
{
    private const float Window = 96f;
    private const float Inv = 1f / Window;
    private const float Half = Window * 0.5f - 8f * (Window / 512f);

    private static RippleStampData Data(float worldX, float worldZ, float strength = 1f) => new RippleStampData
    {
        center = RippleStampQueue.WrapUv(worldX, worldZ, Inv),
        invRadius = 4f,
        strength = strength
    };

    private static int Drain(RippleStampQueue queue, float centerX, float centerZ, RippleStampData[] output)
        => queue.Drain(new Vector2(centerX, centerZ), Half, output);

    [Test]
    [Category("Performance")]
    public void WetStampsWakeAndDecayButDryWindowsDiscardActivity()
    {
        const float damping = 0.985f;
        int steps = RippleEffect.RemainingSteps(0, false, 1, damping);
        Assert.Greater(steps, 1);
        Assert.Greater(RippleEffect.SettlingSteps(0.998f), steps);
        Assert.AreEqual(0, RippleEffect.RemainingSteps(steps, true, 1, damping));
        Assert.AreEqual(steps, RippleEffect.RemainingSteps(1, false, 1, damping));
        for (int i = steps; i > 0; i--)
            Assert.AreEqual(i - 1, RippleEffect.RemainingSteps(i, false, 0, damping));
        Assert.AreEqual(0, RippleEffect.RemainingSteps(0, false, 0, damping));
        AllocationAssert.Zero(() => RippleEffect.RemainingSteps(1, false, 1, damping), 64, "ripple wake");
    }

    [Test]
    public void AWholeWindowShiftWrapsToTheSameCoordinateButIsRejected()
    {
        Vector2 atOrigin = RippleStampQueue.WrapUv(0f, 0f, Inv);
        Vector2 atShifted = RippleStampQueue.WrapUv(Window, 0f, Inv);
        Assert.AreEqual(atOrigin.x, atShifted.x, 1e-5f);
        Assert.AreEqual(atOrigin.y, atShifted.y, 1e-5f);

        var queue = new RippleStampQueue(8);
        queue.Add(new Vector2(0f, 0f), Data(0f, 0f));
        var output = new RippleStampData[8];

        Assert.AreEqual(0, Drain(queue, Window, 0f, output));
        Assert.AreEqual(0, queue.Count);
    }

    [Test]
    public void ShiftsInBothDirectionsRejectTheOldStamp()
    {
        var output = new RippleStampData[8];
        foreach (float shift in new[] { Window, -Window })
        {
            var queue = new RippleStampQueue(8);
            queue.Add(new Vector2(0f, 0f), Data(0f, 0f));
            Assert.AreEqual(0, Drain(queue, shift, 0f, output), "shift " + shift);
        }
    }

    [Test]
    public void APartialShiftKeepsOverlappingStampsAndRejectsTheRest()
    {
        var queue = new RippleStampQueue(8);
        queue.Add(new Vector2(10f, 0f), Data(10f, 0f, 1f));
        queue.Add(new Vector2(-40f, 0f), Data(-40f, 0f, 2f));
        queue.Add(new Vector2(0f, 30f), Data(0f, 30f, 3f));
        var output = new RippleStampData[8];

        int count = Drain(queue, 20f, 0f, output);

        Assert.AreEqual(2, count);
        Assert.AreEqual(1f, output[0].strength);
        Assert.AreEqual(3f, output[1].strength);
        Assert.AreEqual(0, queue.Count);
    }

    [Test]
    public void TheWindowEdgeIsInclusiveAndBeyondItIsOutside()
    {
        Assert.IsTrue(RippleStampQueue.InWindow(new Vector2(Half, -Half), Vector2.zero, Half));
        Assert.IsFalse(RippleStampQueue.InWindow(new Vector2(Half + 0.01f, 0f), Vector2.zero, Half));
        Assert.IsFalse(RippleStampQueue.InWindow(new Vector2(0f, -Half - 0.01f), Vector2.zero, Half));
    }

    [Test]
    public void NegativeCoordinatesWrapIntoTheUnitRange()
    {
        Vector2 uv = RippleStampQueue.WrapUv(-24f, -96f, Inv);
        Assert.AreEqual(0.75f, uv.x, 1e-5f);
        Assert.AreEqual(0f, uv.y, 1e-5f);

        Vector2 left = RippleStampQueue.WrapUv(-1f, -1f, Inv);
        Vector2 right = RippleStampQueue.WrapUv(Window - 1f, Window - 1f, Inv);
        Assert.AreEqual(left.x, right.x, 1e-5f);
        Assert.AreEqual(left.y, right.y, 1e-5f);
        Assert.GreaterOrEqual(left.x, 0f);
        Assert.Less(left.x, 1f);
    }

    [Test]
    public void ClearDropsEverythingQueued()
    {
        var queue = new RippleStampQueue(8);
        queue.Add(new Vector2(1f, 1f), Data(1f, 1f));
        queue.Add(new Vector2(2f, 2f), Data(2f, 2f));
        queue.Clear();
        Assert.AreEqual(0, queue.Count);
        Assert.AreEqual(0, Drain(queue, 0f, 0f, new RippleStampData[8]));
    }

    [Test]
    public void AFullQueueReplacesOnlyItsWeakestStampForAStrongerOne()
    {
        var queue = new RippleStampQueue(2);
        queue.Add(new Vector2(0f, 0f), Data(0f, 0f, 1f));
        queue.Add(new Vector2(1f, 0f), Data(1f, 0f, -3f));

        queue.Add(new Vector2(2f, 0f), Data(2f, 0f, 0.5f));
        Assert.AreEqual(2, queue.Count);

        queue.Add(new Vector2(3f, 0f), Data(3f, 0f, 2f));

        var output = new RippleStampData[2];
        Assert.AreEqual(2, Drain(queue, 0f, 0f, output));
        Assert.AreEqual(2f, output[0].strength);
        Assert.AreEqual(-3f, output[1].strength);
    }

    [Test]
    public void TheDrainStopsAtTheDestinationSize()
    {
        var queue = new RippleStampQueue(8);
        for (int i = 0; i < 5; i++) queue.Add(new Vector2(i, 0f), Data(i, 0f));
        Assert.AreEqual(3, Drain(queue, 0f, 0f, new RippleStampData[3]));
        Assert.AreEqual(0, queue.Count);
    }

    private static RippleWindowState NewWindow(float centerX = 0f, bool bufferAlive = true)
    {
        var window = new RippleWindowState { HalfLimit = Half };
        window.Publish(new Vector2(centerX, 0f), bufferAlive);
        return window;
    }

    private static bool TryQueue(RippleWindowState window, RippleStampQueue queue, float x, float z)
    {
        var world = new Vector2(x, z);
        if (!window.Accepts(world)) return false;
        queue.Add(world, Data(x, z));
        return true;
    }

    [Test]
    public void ARestartedSystemRecoversTheWindowWithoutAViewerMove()
    {
        var window = NewWindow();
        var queue = new RippleStampQueue(8);
        Assert.IsTrue(TryQueue(window, queue, 0f, 0f));

        window.Invalidate();
        queue.Clear();
        Assert.IsFalse(TryQueue(window, queue, 0f, 0f));
        Assert.AreEqual(0, queue.Count);

        Assert.IsTrue(window.Ensure(Vector2.zero, true));
        Assert.IsFalse(window.Ensure(Vector2.zero, true));
        Assert.IsTrue(TryQueue(window, queue, 0f, 0f));
        Assert.AreEqual(1, queue.Count);
    }

    [Test]
    public void NothingIsQueuedWhileTheBufferIsMissingEvenWhenTheWindowMoves()
    {
        var window = NewWindow();
        window.Invalidate();
        var queue = new RippleStampQueue(8);

        window.Publish(new Vector2(Window, 0f), false);
        Assert.IsFalse(window.Valid);
        Assert.IsFalse(window.Ensure(new Vector2(Window, 0f), false));
        Assert.IsFalse(TryQueue(window, queue, Window, 0f));
        Assert.AreEqual(0, queue.Count);

        Assert.IsTrue(window.Ensure(new Vector2(Window, 0f), true));
        Assert.IsFalse(TryQueue(window, queue, 0f, 0f));
        Assert.IsTrue(TryQueue(window, queue, Window, 0f));
    }

    [Test]
    public void AStampQueuedBeforeADisableDoesNotComeBack()
    {
        var window = NewWindow();
        var queue = new RippleStampQueue(8);
        TryQueue(window, queue, 5f, 5f);

        window.Invalidate();
        queue.Clear();
        window.Ensure(Vector2.zero, true);

        Assert.AreEqual(0, Drain(queue, 0f, 0f, new RippleStampData[8]));
        Assert.IsTrue(TryQueue(window, queue, 5f, 5f));
    }

    [TestCase(Window)]
    [TestCase(-Window)]
    public void AReplacedSystemRestartsAtTheCentreOfTheEffectAfterATeleport(float teleport)
    {
        var replacement = new RippleWindowState { HalfLimit = Half };
        Assert.IsFalse(replacement.Accepts(new Vector2(teleport, 0f)));

        Assert.IsTrue(replacement.Ensure(new Vector2(teleport, 0f), true));
        Assert.IsTrue(replacement.Accepts(new Vector2(teleport + 10f, 0f)));
        Assert.IsFalse(replacement.Accepts(new Vector2(0f, 0f)));
    }
}
