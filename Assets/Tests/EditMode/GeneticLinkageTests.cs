using NUnit.Framework;

[Category("Balance")]
public class GeneticLinkageTests
{
    private const int Children = 10000;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static void Parents(float rate, out GeneticParameters a, out GeneticParameters b)
    {
        a = default;
        b = default;
        var sa = GeneticParameters.AsSpan(ref a);
        var sb = GeneticParameters.AsSpan(ref b);
        for (int i = 0; i < sa.Length; i++)
        {
            sa[i] = GeneticParameters.ParameterRanges[i].min;
            sb[i] = GeneticParameters.ParameterRanges[i].max;
        }
        a.RecombinationRate = rate;
        b.RecombinationRate = rate;
        a.MutationChance = 0f;
        b.MutationChance = 0f;
    }

    private static bool Distinguishable(int gene) => gene != GeneticParameters.IdxMutationChance && gene != GeneticParameters.IdxRecombinationRate;

    private static bool FromA(in GeneticParameters child, in GeneticParameters a, int gene)
        => GeneticParameters.AsReadOnlySpan(in child)[gene] == GeneticParameters.AsReadOnlySpan(in a)[gene];

    [Test]
    public void NeutralGenesAreTheMidpointsOfAllRanges()
    {
        var genes = GeneticParameters.Neutral;
        var values = GeneticParameters.AsReadOnlySpan(in genes);
        for (int i = 0; i < values.Length; i++)
        {
            var (min, max, _) = GeneticParameters.ParameterRanges[i];
            Assert.AreEqual((min + max) * 0.5f, values[i], $"gene {i}");
        }
    }

    [Test]
    public void GroupsArePartitionOfTheGenome()
    {
        var seen = new int[GeneticParameters.GeneCount];
        foreach (var group in GeneticParameters.LinkageGroups)
            foreach (int gene in group) seen[gene]++;
        for (int i = 0; i < seen.Length; i++) Assert.AreEqual(1, seen[i], $"gene {i}");
        Assert.AreEqual(8, GeneticParameters.LinkageGroups.Length);
        Assert.AreEqual(GeneticParameters.IdxRecombinationRate, GeneticParameters.LinkageGroups[0][8]);
    }

    [Test]
    public void RecombinationRateIsAGeneInsideItsRange()
    {
        var range = GeneticParameters.ParameterRanges[GeneticParameters.IdxRecombinationRate];
        Assert.AreEqual(0.02f, range.min);
        Assert.AreEqual(0.5f, range.max);
        Assert.AreEqual(0.05f, range.mutationScale);
        for (int i = 0; i < 200; i++)
        {
            float rate = GeneticParameters.Default.RecombinationRate;
            Assert.GreaterOrEqual(rate, range.min);
            Assert.LessOrEqual(rate, range.max);
        }
    }

    [Test]
    public void LowRateKeepsAdjacentGenesOfAGroupTogether()
    {
        Parents(0.02f, out var a, out var b);
        var rng = new XorShift32(12345u);
        long pairs = 0, same = 0;
        for (int n = 0; n < Children; n++)
        {
            GeneticParameters.LinkedCrossover(in a, in b, out var child, ref rng);
            for (int g = 0; g < GeneticParameters.LinkageGroups.Length - 1; g++)
            {
                var group = GeneticParameters.LinkageGroups[g];
                for (int k = 1; k < group.Length; k++)
                {
                    if (!Distinguishable(group[k - 1]) || !Distinguishable(group[k])) continue;
                    pairs++;
                    if (FromA(in child, in a, group[k - 1]) == FromA(in child, in a, group[k])) same++;
                }
            }
        }
        Assert.AreEqual(0.98, (double)same / pairs, 0.01);
    }

    [Test]
    public void MaximumRateMatchesUniformInsideAGroup()
    {
        Parents(0.5f, out var a, out var b);
        var rng = new XorShift32(777u);
        int gene0 = GeneticParameters.LinkageGroups[1][0], gene1 = GeneticParameters.LinkageGroups[1][1];
        int same = 0;
        for (int n = 0; n < Children; n++)
        {
            GeneticParameters.LinkedCrossover(in a, in b, out var child, ref rng);
            if (FromA(in child, in a, gene0) == FromA(in child, in a, gene1)) same++;
        }
        Assert.AreEqual(0.5, (double)same / Children, 0.03);
    }

    [Test]
    public void GroupsAreInheritedIndependently()
    {
        Parents(0.02f, out var a, out var b);
        var rng = new XorShift32(99u);
        int first = GeneticParameters.LinkageGroups[1][0], second = GeneticParameters.LinkageGroups[2][0];
        int same = 0, fromA = 0;
        for (int n = 0; n < Children; n++)
        {
            GeneticParameters.LinkedCrossover(in a, in b, out var child, ref rng);
            bool x = FromA(in child, in a, first), y = FromA(in child, in a, second);
            if (x == y) same++;
            if (x) fromA++;
        }
        Assert.AreEqual(0.5, (double)same / Children, 0.03);
        Assert.AreEqual(0.5, (double)fromA / Children, 0.03);
    }

    [Test]
    public void PredispositionIsTheParentsMean()
    {
        Parents(0.02f, out var a, out var b);
        var rng = new XorShift32(5u);
        GeneticParameters.LinkedCrossover(in a, in b, out var child, ref rng);
        var sa = GeneticParameters.AsReadOnlySpan(in a);
        var sb = GeneticParameters.AsReadOnlySpan(in b);
        var sc = GeneticParameters.AsReadOnlySpan(in child);
        for (int i = 0; i < GeneticParameters.PredispositionCount; i++)
        {
            int gene = GeneticParameters.IdxPredisposition0 + i;
            Assert.AreEqual(0.5f * (sa[gene] + sb[gene]), sc[gene], 1e-6f);
        }
    }

    [Test]
    [Category("Performance")]
    public void LinkedCrossoverAllocatesNothing()
    {
        Parents(0.1f, out var a, out var b);
        var rng = new XorShift32(1u);
        AllocationAssert.Zero(() => GeneticParameters.LinkedCrossover(in a, in b, out _, ref rng), 100, "LinkedCrossover");
    }
}
