using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.ViewControl;

[Category("Core")]
public class SunReachTests
{
    private const float Limit = 4.5f * SunReach.BlockWorld;

    private static SunReach At(float elevationDegrees)
    {
        math.sincos(math.radians(elevationDegrees), out float s, out float c);
        return SunReach.From(new float3(0f, s, c), 100f, 0f, Limit);
    }

    [Test]
    public void ALowSunReachesFartherAndOnlyTowardItself()
    {
        Assert.IsTrue(At(2f).Contains(0, 4));
        Assert.IsFalse(At(2f).Contains(0, -4));
        Assert.IsFalse(At(2f).Contains(4, 0));
        Assert.IsFalse(At(45f).Contains(0, 4));
        Assert.IsTrue(At(45f).Contains(0, 1));
    }

    [Test]
    public void ASunJustBelowTheHorizonReachesAsFarAsOneAboveIt() => Assert.IsTrue(At(2f).Equals(At(-2f)));

    [Test]
    public void ASunOverheadAndNoSunCastNothingFromOutside()
    {
        Assert.IsFalse(SunReach.From(new float3(0f, 1f, 0f), 100f, 0f, Limit).Contains(0, 1));
        Assert.IsFalse(default(SunReach).Contains(0, 0));
    }

    [Test]
    public void AppendAddsEachCastingBlockOutsideTheWedgeOnce()
    {
        const int rings = 4;
        var blocks = new ViewBlock[SunReach.BlocksInRings(rings)];
        SunReach reach = At(2f);
        for (int s = 0; s < ViewSector.Count; s++)
        {
            ViewSector sector = ViewSector.FromIndex(s);
            int visible = ViewWedge.Collect(sector, rings, blocks);
            int count = reach.Append(sector, rings, blocks, visible);

            int expected = 0;
            for (int bz = -rings; bz <= rings; bz++)
            for (int bx = -rings; bx <= rings; bx++)
                if (!ViewWedge.Contains(sector, bx, bz) && reach.Contains(bx, bz)) expected++;
            Assert.AreEqual(expected, count - visible, $"sector {s}");
            for (int i = visible; i < count; i++)
                Assert.IsFalse(ViewWedge.Contains(sector, blocks[i].X, blocks[i].Z));
        }
    }
}
