using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.Generator;

public class WildWindMathTests
{
    private const float Bottom = 3000f;
    private const float Top = 4000f;
    private const float Fade = 150f;

    [Test]
    public void BandEdgesAreInclusive()
    {
        Assert.IsTrue(WildWindMath.InBand(Bottom, Bottom, Top));
        Assert.IsTrue(WildWindMath.InBand(Top, Bottom, Top));
        Assert.IsTrue(WildWindMath.InBand(3500f, Bottom, Top));
        Assert.IsFalse(WildWindMath.InBand(Bottom - 0.01f, Bottom, Top));
        Assert.IsFalse(WildWindMath.InBand(Top + 0.01f, Bottom, Top));
    }

    [Test]
    public void FadeRisesOverFadeWidthAtBothEdges()
    {
        Assert.AreEqual(0f, WildWindMath.BandFade(Bottom, Bottom, Top, Fade), 1e-6f);
        Assert.AreEqual(0f, WildWindMath.BandFade(Top, Bottom, Top, Fade), 1e-6f);
        Assert.AreEqual(0.5f, WildWindMath.BandFade(Bottom + Fade * 0.5f, Bottom, Top, Fade), 1e-5f);
        Assert.AreEqual(0.5f, WildWindMath.BandFade(Top - Fade * 0.5f, Bottom, Top, Fade), 1e-5f);
        Assert.AreEqual(1f, WildWindMath.BandFade(Bottom + Fade, Bottom, Top, Fade), 1e-6f);
        Assert.AreEqual(1f, WildWindMath.BandFade(3500f, Bottom, Top, Fade), 1e-6f);
        Assert.AreEqual(1f, WildWindMath.BandFade(Bottom, Bottom, Top, 0f), 1e-6f);
    }

    [Test]
    public void NothingOutsideTheBand()
    {
        Assert.AreEqual(0f, WildWindMath.BandFade(Bottom - 1f, Bottom, Top, Fade));
        Assert.AreEqual(0f, WildWindMath.BandFade(Top + 1f, Bottom, Top, Fade));
        Assert.AreEqual(0f, WildWindMath.BandFade(0f, Bottom, Top, 0f));
        float fade = WildWindMath.BandFade(Top + 1f, Bottom, Top, Fade);
        Assert.AreEqual(0f, WildWindMath.GustDamage(0f, 40f, 15f, fade));
    }

    [Test]
    public void DamageFallsLinearlyToTheGustRadius()
    {
        Assert.AreEqual(1f, WildWindMath.Falloff(0f, 40f), 1e-6f);
        Assert.AreEqual(0.5f, WildWindMath.Falloff(20f, 40f), 1e-6f);
        Assert.AreEqual(0f, WildWindMath.Falloff(40f, 40f), 1e-6f);
        Assert.AreEqual(0f, WildWindMath.Falloff(100f, 40f), 1e-6f);
        Assert.AreEqual(0f, WildWindMath.Falloff(0f, 0f), 1e-6f);

        Assert.AreEqual(15f, WildWindMath.GustDamage(0f, 40f, 15f, 1f), 1e-5f);
        Assert.AreEqual(3.75f, WildWindMath.GustDamage(20f, 40f, 15f, 0.5f), 1e-5f);
        Assert.AreEqual(0f, WildWindMath.GustDamage(41f, 40f, 15f, 1f), 1e-6f);
    }

    [Test]
    public void ActiveOnlyWhenTheSquareReachesTheWall()
    {
        Assert.IsFalse(WildWindMath.Reaches(0f, 2000f, 10000f));
        Assert.IsTrue(WildWindMath.Reaches(8500f, 2000f, 10000f));
        Assert.IsTrue(WildWindMath.Reaches(-8500f, 2000f, 10000f));
    }

    [Test]
    public void GustsSitOnTheWallAndWrapAroundTheSquare()
    {
        var ravine = new RavineProfile(10000f, 100f, 5000f);
        Assert.AreEqual(10070f, WildWindMath.WallZ(in ravine, 3500f, 1f), 1e-2f);
        Assert.AreEqual(-10070f, WildWindMath.WallZ(in ravine, 3500f, -1f), 1e-2f);
        Assert.AreEqual(10100f, WildWindMath.WallZ(in ravine, 6000f, 1f), 1e-2f);

        Assert.AreEqual(-900f, WildWindMath.WrapX(1100f, 0f, 1000f), 1e-3f);
        Assert.AreEqual(900f, WildWindMath.WrapX(-1100f, 0f, 1000f), 1e-3f);
        Assert.AreEqual(500f, WildWindMath.WrapX(500f, 0f, 1000f), 1e-3f);

        float3 step = WildWindMath.StepToward(float3.zero, new float3(100f, 0f, 0f), 30f, 1f);
        Assert.AreEqual(30f, step.x, 1e-4f);
        float3 arrive = WildWindMath.StepToward(float3.zero, new float3(10f, 0f, 0f), 30f, 1f);
        Assert.AreEqual(10f, arrive.x, 1e-4f);
    }

    [TestCase(1)]
    [TestCase(23)]
    [TestCase(24)]
    public void PatrolsFillBothWallsWithEvenSpacingAndStayInTheValley(int count)
    {
        var ravine = new RavineProfile(10000f, 100f, 5000f);
        const float reach = 1000f;
        const float clearance = 48f;

        for (int g = 0; g < count; g++)
        {
            float3 home = WildWindMath.PatrolPosition(in ravine, g, count, 0f, reach, Bottom, Top, clearance);
            float side = (g & 1) == 0 ? 1f : -1f;
            Assert.That(home.z * side, Is.GreaterThan(0f));
            Assert.That(home.y, Is.InRange(Bottom, Top));
            Assert.That(home.x, Is.InRange(-reach, reach));
            Assert.AreEqual(clearance, math.abs(WildWindMath.WallZ(in ravine, home.y, side)) - math.abs(home.z), 0.01f);

            if (g + 2 >= count) continue;
            int lanes = (count + 1 - (g & 1)) >> 1;
            float3 next = WildWindMath.PatrolPosition(in ravine, g + 2, count, 0f, reach, Bottom, Top, clearance);
            Assert.AreEqual(2f * reach / lanes, next.x - home.x, 0.01f);
            Assert.AreNotEqual(home.y, next.y);
        }
    }
}
