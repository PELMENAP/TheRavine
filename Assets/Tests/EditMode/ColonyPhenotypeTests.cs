using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class ColonyPhenotypeTests
{
    private static readonly float3 Luma = new(0.2126f, 0.7152f, 0.0722f);

    private static float Chroma(float3 c) => math.cmax(c) - math.cmin(c);

    [Test]
    public void PaletteHasAtLeastEightPigmentsAndIsDeterministic()
    {
        Assert.GreaterOrEqual(ColonyPhenotype.PaletteSize, 8);
        for (int id = 0; id < 40; id++)
        {
            Assert.AreEqual(ColonyPhenotype.Mineral(id), ColonyPhenotype.Mineral(id));
            Assert.AreEqual(ColonyPhenotype.Hex(id), ColonyPhenotype.Hex(id));
        }
    }

    [Test]
    public void PaletteRepeatsAfterItsLengthAndNeverReturnsTheStoneFallback()
    {
        int n = ColonyPhenotype.PaletteSize;
        for (int id = 1; id < 30; id++)
        {
            Assert.AreEqual(ColonyPhenotype.Mineral(id), ColonyPhenotype.Mineral(id + n));
            Assert.AreNotEqual(ColonyPhenotype.Stone, ColonyPhenotype.Mineral(id));
        }
    }

    [Test]
    public void NoColonyFallsBackToStone()
    {
        Assert.AreEqual(ColonyPhenotype.Stone, ColonyPhenotype.Mineral(ColonyPhenotype.NoColony));
        Assert.AreEqual(ColonyPhenotype.Stone, ColonyPhenotype.Mineral(-7));
        Assert.AreEqual(ColonyPhenotype.Hex(-1), ColonyPhenotype.Hex(-7));
        Assert.AreEqual(ColonyPhenotype.Stone, ColonyPhenotype.Tint(ColonyPhenotype.NoColony, 0f));
    }

    [Test]
    public void EarlyColonyIdsGiveDistinctColours()
    {
        int n = ColonyPhenotype.PaletteSize;
        for (int a = 1; a <= n; a++)
        {
            Assert.Greater(math.distance(ColonyPhenotype.Mineral(a), ColonyPhenotype.Stone), 0.1f, "stone vs " + a);
            for (int b = a + 1; b <= n; b++)
            {
                Assert.Greater(math.distance(ColonyPhenotype.Mineral(a), ColonyPhenotype.Mineral(b)), 0.1f, a + " vs " + b);
                Assert.AreNotEqual(ColonyPhenotype.Hex(a), ColonyPhenotype.Hex(b), a + " vs " + b);
            }
        }
    }

    [Test]
    public void PigmentsAreMutedAndOfSimilarLuminance()
    {
        float lowest = float.MaxValue;
        float highest = float.MinValue;
        for (int id = 1; id <= ColonyPhenotype.PaletteSize; id++)
        {
            float3 c = ColonyPhenotype.Mineral(id);
            float luminance = math.dot(c, Luma);
            lowest = math.min(lowest, luminance);
            highest = math.max(highest, luminance);
            Assert.That(luminance, Is.InRange(0.5f, 0.68f), "luminance " + id);
            Assert.LessOrEqual(Chroma(c), 0.5f, "chroma " + id);
            Assert.LessOrEqual(math.cmax(c), 0.9f, "brightest channel " + id);
        }
        Assert.LessOrEqual(highest - lowest, 0.12f);
    }

    [Test]
    public void YoungBodiesKeepTheirPigmentExactly()
    {
        for (int id = 1; id <= ColonyPhenotype.PaletteSize; id++)
        {
            float3 c = ColonyPhenotype.Mineral(id);
            Assert.AreEqual(c, ColonyPhenotype.Weather(c, 0f));
            Assert.AreEqual(c, ColonyPhenotype.Weather(c, ColonyPhenotype.WeatherStart));
        }
    }

    [Test]
    public void WeatheringMovesMonotonicallyTowardAshSlate()
    {
        for (int id = 1; id <= ColonyPhenotype.PaletteSize; id++)
        {
            float3 c = ColonyPhenotype.Mineral(id);
            float previous = float.MaxValue;
            for (int i = 0; i <= 100; i++)
            {
                float distance = math.distance(ColonyPhenotype.Weather(c, i / 100f), ColonyPhenotype.AshSlate);
                Assert.LessOrEqual(distance, previous + 1e-5f, id + " at " + i);
                previous = distance;
            }
            Assert.LessOrEqual(previous, 0.06f, "end " + id);
        }
    }

    [Test]
    public void WeatheringStartsSoftlyAndIsClearlyReadableByOldAge()
    {
        for (int id = 1; id <= ColonyPhenotype.PaletteSize; id++)
        {
            float3 c = ColonyPhenotype.Mineral(id);
            float chroma = Chroma(c);
            Assert.GreaterOrEqual(Chroma(ColonyPhenotype.Weather(c, 0.40f)), 0.9f * chroma, "soft " + id);
            Assert.LessOrEqual(Chroma(ColonyPhenotype.Weather(c, 0.70f)), 0.65f * chroma, "readable " + id);
            Assert.LessOrEqual(Chroma(ColonyPhenotype.Weather(c, 1f)), 0.35f * chroma, "old " + id);
        }
    }

    [Test]
    public void ElderOfAnyColonyReadsAsAgedAgainstItsYoungKin()
    {
        for (int id = 1; id <= ColonyPhenotype.PaletteSize; id++)
            Assert.Greater(math.distance(ColonyPhenotype.Tint(id, 0.1f), ColonyPhenotype.Tint(id, 0.9f)), 0.12f, "colony " + id);
    }

    [Test]
    public void OutOfRangeAndNonFiniteAgesAreSafe()
    {
        float3 c = ColonyPhenotype.Mineral(3);
        Assert.AreEqual(c, ColonyPhenotype.Weather(c, float.NaN));
        Assert.AreEqual(c, ColonyPhenotype.Weather(c, -2f));
        Assert.AreEqual(ColonyPhenotype.Weather(c, 1f), ColonyPhenotype.Weather(c, 5f));
        Assert.AreEqual(0, ColonyPhenotype.AgeBucket(float.NaN));
        Assert.AreEqual(ColonyPhenotype.AgeSteps - 1, ColonyPhenotype.AgeBucket(3f));
    }

    [Test]
    public void TintKeyChangesOnlyOnColonyOrAgeBucket()
    {
        int steps = ColonyPhenotype.AgeSteps;
        Assert.AreEqual(ColonyPhenotype.TintKey(4, 0.51f / steps), ColonyPhenotype.TintKey(4, 0.99f / steps));
        Assert.AreNotEqual(ColonyPhenotype.TintKey(4, 0.99f / steps), ColonyPhenotype.TintKey(4, 1.01f / steps));
        Assert.AreNotEqual(ColonyPhenotype.TintKey(4, 0.3f), ColonyPhenotype.TintKey(5, 0.3f));
        Assert.AreNotEqual(ColonyPhenotype.TintKey(-1, 0.3f), ColonyPhenotype.TintKey(0, 0.3f));
    }

    [Test]
    public void TintKeyRoundTripsColonyAndAgeBucket()
    {
        for (int id = -1; id < 70; id++)
        {
            for (int bucket = 0; bucket < ColonyPhenotype.AgeSteps; bucket++)
            {
                int key = ColonyPhenotype.TintKey(id, ColonyPhenotype.AgeOfBucket(bucket));
                Assert.AreEqual(id, ColonyPhenotype.KeyColony(key));
                Assert.AreEqual(ColonyPhenotype.AgeOfBucket(bucket), ColonyPhenotype.KeyAge(key), 1e-6f);
                Assert.AreEqual(bucket, ColonyPhenotype.AgeBucket(ColonyPhenotype.KeyAge(key)));
            }
        }
    }

    [Test]
    public void CodesAreTwoDigitsAndFallBackForNoColony()
    {
        Assert.AreEqual("02", ColonyPhenotype.Code(2));
        Assert.AreEqual("00", ColonyPhenotype.Code(0));
        Assert.AreEqual("99", ColonyPhenotype.Code(99));
        Assert.AreEqual("100", ColonyPhenotype.Code(100));
        Assert.AreEqual("--", ColonyPhenotype.Code(-1));
    }

    [Test]
    public void HexColoursAreSevenCharacterRgb()
    {
        for (int id = -1; id < 20; id++)
        {
            string hex = ColonyPhenotype.Hex(id);
            Assert.AreEqual(7, hex.Length, hex);
            Assert.AreEqual('#', hex[0]);
        }
    }

    [Test]
    [Category("Performance")]
    public void TintLookupsAllocateNothing()
    {
        float sink = 0f;
        int id = 0;
        AllocationAssert.Zero(() =>
        {
            id = (id + 1) % 40;
            float age = (id % 20) / 20f;
            int key = ColonyPhenotype.TintKey(id, age);
            float3 rgb = ColonyPhenotype.Tint(ColonyPhenotype.KeyColony(key), ColonyPhenotype.KeyAge(key));
            sink += rgb.x + ColonyPhenotype.Hex(id).Length + ColonyPhenotype.Code(id).Length;
        }, 400, "ColonyPhenotype tint lookups");
        Assert.Greater(sink, 0f);
    }
}
