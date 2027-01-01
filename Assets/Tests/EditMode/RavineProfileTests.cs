using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.Generator;

[Category("Core")]
public class RavineProfileTests
{
    private const float HalfWidth = 10000f;
    private const float Run = 100f;
    private const float Height = 5000f;

    private static RavineProfile Profile() => new(HalfWidth, Run, Height);

    [Test]
    public void EqualRelativeCrestsHaveTheSameClearanceOnBothFloors()
    {
        var profile = new RavineProfile(HalfWidth, Run, Height);
        Assert.AreEqual(1f, MapGenerator.AboveWater(profile, 5f, 0f, 4f));
        Assert.AreEqual(1f, MapGenerator.AboveWater(profile, Height + 5f, HalfWidth + Run * 2f, 4f));
    }

    [Test]
    public void ProfileIsSymmetricInZ()
    {
        RavineProfile p = Profile();
        float[] zs = { 0f, 5000f, HalfWidth, HalfWidth + 1f, HalfWidth + 37.5f, HalfWidth + Run, HalfWidth + Run + 500f };
        foreach (float z in zs)
        {
            Assert.AreEqual(p.Blend(z), p.Blend(-z), 1e-6f);
            Assert.AreEqual(p.Elevation(z), p.Elevation(-z), 1e-3f);
        }
    }

    [Test]
    public void ValleyHasNoElevation()
    {
        RavineProfile p = Profile();
        Assert.AreEqual(0f, p.Elevation(0f));
        Assert.AreEqual(0f, p.Elevation(HalfWidth * 0.5f));
        Assert.AreEqual(0f, p.Elevation(HalfWidth));
        Assert.IsTrue(RavineProfile.IsValley(p.Blend(HalfWidth - 1f)));
        Assert.IsFalse(RavineProfile.IsWall(p.Blend(HalfWidth - 1f)));
    }

    [Test]
    public void PlateauHasFullHeight()
    {
        RavineProfile p = Profile();
        Assert.AreEqual(Height, p.Elevation(HalfWidth + Run), 1e-2f);
        Assert.AreEqual(Height, p.Elevation(HalfWidth + Run + 1f), 1e-2f);
        Assert.AreEqual(Height, p.Elevation(-(HalfWidth + Run * 30f)), 1e-2f);
        Assert.IsTrue(RavineProfile.IsPlateau(p.Blend(HalfWidth + Run + 1f)));
        Assert.IsFalse(RavineProfile.IsWall(p.Blend(HalfWidth + Run + 1f)));
    }

    [Test]
    public void WallSlopeIsHeightOverRun()
    {
        RavineProfile p = Profile();
        float slope = Height / Run;
        for (float z = HalfWidth + 10f; z < HalfWidth + Run - 10f; z += 10f)
        {
            Assert.IsTrue(RavineProfile.IsWall(p.Blend(z)));
            float dz = 2f;
            Assert.AreEqual(slope, (p.Elevation(z + dz) - p.Elevation(z)) / dz, 0.05f);
            Assert.AreEqual(-slope, (p.Elevation(-z + dz) - p.Elevation(-z)) / dz, 0.05f);
        }
    }

    [Test]
    public void ZeroHeightIsFlatEverywhere()
    {
        var p = new RavineProfile(HalfWidth, Run, 0f);
        float[] zs = { 0f, HalfWidth, HalfWidth + Run * 0.5f, HalfWidth + Run, -HalfWidth - Run * 10f, 1e6f };
        foreach (float z in zs)
        {
            Assert.AreEqual(0f, p.Elevation(z));
            Assert.AreEqual(0f, p.Blend(z));
            Assert.IsTrue(RavineProfile.IsValley(p.Blend(z)));
        }
        Assert.AreEqual(float2.zero, p.ElevationRange(-1e6f, 1e6f));
    }

    [Test]
    public void ElevationRangeCoversBlock()
    {
        RavineProfile p = Profile();
        Assert.AreEqual(new float2(0f, 0f), p.ElevationRange(-500f, 500f));
        float2 wall = p.ElevationRange(HalfWidth - 100f, HalfWidth + 300f);
        Assert.AreEqual(0f, wall.x, 1e-3f);
        Assert.AreEqual(Height, wall.y, 1e-2f);
        float2 across = p.ElevationRange(-HalfWidth - 300f, HalfWidth + 300f);
        Assert.AreEqual(0f, across.x, 1e-3f);
        Assert.AreEqual(Height, across.y, 1e-2f);
        float2 plateau = p.ElevationRange(HalfWidth + Run, HalfWidth + Run + 384f);
        Assert.AreEqual(plateau.x, plateau.y, 1e-2f);
    }

    [Test]
    public void RidgeJoinsValleyAndPlateau()
    {
        ChunkGenerationSettings settings = RidgeSettings();
        using var ridge = new RavineRidge(settings, 16);
        RavineProfile p = RavineProfile.From(settings).With(ridge);
        float run = 1f / p.InvRun;
        for (float x = -3000f; x < 3000f; x += 137f)
        {
            Assert.AreEqual(0f, p.Surface(x, p.HalfWidth + 0.5f), 0.5f);
            Assert.AreEqual(0f, p.Surface(x, -p.HalfWidth - 0.5f), 0.5f);
            Assert.AreEqual(p.Height, p.Surface(x, p.HalfWidth + run - 0.5f), 0.5f);
            Assert.AreEqual(p.Height, p.Surface(x, p.HalfWidth + run + 500f), 1e-2f);
        }
        Assert.Greater(ridge.Top, p.Height);
    }

    [Test]
    public void RidgeStaysInsideElevationRange()
    {
        ChunkGenerationSettings settings = RidgeSettings();
        using var ridge = new RavineRidge(settings, 16);
        RavineProfile p = RavineProfile.From(settings).With(ridge);
        const float block = 384f;
        for (float z = p.HalfWidth - block; z < p.HalfWidth + 1f / p.InvRun + block; z += block)
        {
            float2 range = p.ElevationRange(z, z + block);
            for (float x = 0f; x < RavineRidge.Period; x += 911f)
            for (float dz = 0f; dz <= block; dz += 48f)
            {
                float h = p.Surface(x, z + dz);
                Assert.GreaterOrEqual(h, range.x - 0.1f);
                Assert.LessOrEqual(h, range.y + 0.1f);
            }
        }
    }

    // Nobody walks up to the plateau: every line across the range meets the rock face under the crest.
    [Test]
    public void RockFaceUnderTheCrestIsTooSteepToWalk()
    {
        ChunkGenerationSettings settings = RidgeSettings();
        float limit = math.tan(math.radians(MapGenerator.MaxWalkableSlope));
        foreach (int seed in new[] { 1, 16, 12345 })
        {
            using var ridge = new RavineRidge(settings, seed);
            RavineProfile p = RavineProfile.From(settings).With(ridge);
            float edge = p.HalfWidth + 1f / p.InvRun;
            for (float x = 0f; x < RavineRidge.Period; x += 16f)
            {
                float steepest = 0f;
                for (float z = edge - 2600f; z < edge; z += MapGenerator.TerrainScale)
                    steepest = math.max(steepest, (p.Surface(x, z + MapGenerator.TerrainScale) - p.Surface(x, z)) / MapGenerator.TerrainScale);
                Assert.Greater(steepest, limit, $"seed {seed}, x {x}");
            }
        }
    }

    private static ChunkGenerationSettings RidgeSettings() => new();
}
