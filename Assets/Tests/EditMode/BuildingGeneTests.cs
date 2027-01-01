using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using UnityEngine;

[Category("Core")]
public class BuildingGeneTests
{
    private const int First = GeneticParameters.IdxBuildRadius;
    private const int Last = GeneticParameters.IdxBuildMaterial;

    private static void Extremes(out GeneticParameters low, out GeneticParameters high)
    {
        low = default;
        high = default;
        var a = GeneticParameters.AsSpan(ref low);
        var b = GeneticParameters.AsSpan(ref high);
        for (int i = 0; i < a.Length; i++)
        {
            a[i] = GeneticParameters.ParameterRanges[i].min;
            b[i] = GeneticParameters.ParameterRanges[i].max;
        }
        low.MutationChance = 0f;
        high.MutationChance = 0f;
        low.RecombinationRate = 0.5f;
        high.RecombinationRate = 0.5f;
    }

    [Test]
    public void BuildingGenesFormOneLinkageGroup()
    {
        int found = 0;
        foreach (var group in GeneticParameters.LinkageGroups)
        {
            bool has = System.Array.IndexOf(group, First) >= 0;
            if (!has) continue;
            found++;
            Assert.AreEqual(Last - First + 1, group.Length);
            for (int g = First; g <= Last; g++) CollectionAssert.Contains(group, g);
        }
        Assert.AreEqual(1, found);
    }

    [Test]
    public void BuildingGenesArePhenotypicAndInRange()
    {
        var d = GeneticParameters.Default;
        var span = GeneticParameters.AsReadOnlySpan(in d);
        for (int g = First; g <= Last; g++)
        {
            Assert.IsTrue(GeneticParameters.IsPhenotypic(g), $"gene {g}");
            Assert.GreaterOrEqual(span[g], GeneticParameters.ParameterRanges[g].min);
            Assert.LessOrEqual(span[g], GeneticParameters.ParameterRanges[g].max);
        }
    }

    [Test]
    public void CrossoverTakesEveryBuildingGeneFromAParent()
    {
        Extremes(out var low, out var high);
        var seenLow = new bool[Last + 1];
        var seenHigh = new bool[Last + 1];
        for (int n = 0; n < 200; n++)
        {
            GeneticParameters.Crossover(in low, in high, out var child);
            var s = GeneticParameters.AsReadOnlySpan(in child);
            for (int g = First; g <= Last; g++)
            {
                float lo = GeneticParameters.ParameterRanges[g].min, hi = GeneticParameters.ParameterRanges[g].max;
                Assert.IsTrue(s[g] == lo || s[g] == hi, $"gene {g}");
                if (s[g] == lo) seenLow[g] = true; else seenHigh[g] = true;
            }
        }
        for (int g = First; g <= Last; g++) Assert.IsTrue(seenLow[g] && seenHigh[g], $"gene {g} never came from both parents");
    }

    [Test]
    public void LinkedCrossoverInheritsTheBuildingGenes()
    {
        Extremes(out var low, out var high);
        var rng = new XorShift32(12345u);
        bool fromLow = false, fromHigh = false;
        for (int n = 0; n < 200; n++)
        {
            GeneticParameters.LinkedCrossover(in low, in high, out var child, ref rng);
            var s = GeneticParameters.AsReadOnlySpan(in child);
            for (int g = First; g <= Last; g++)
            {
                float lo = GeneticParameters.ParameterRanges[g].min, hi = GeneticParameters.ParameterRanges[g].max;
                Assert.IsTrue(s[g] == lo || s[g] == hi, $"gene {g}");
                fromLow |= s[g] == lo;
                fromHigh |= s[g] == hi;
            }
        }
        Assert.IsTrue(fromLow && fromHigh);
    }

    [Test]
    public void MutationKeepsTheBuildingGenesInRange()
    {
        var p = GeneticParameters.Neutral;
        p.MutationChance = 1f;
        for (int n = 0; n < 500; n++)
        {
            GeneticParameters.Mutate(ref p);
            var s = GeneticParameters.AsReadOnlySpan(in p);
            for (int g = First; g <= Last; g++)
            {
                Assert.GreaterOrEqual(s[g], GeneticParameters.ParameterRanges[g].min, $"gene {g}");
                Assert.LessOrEqual(s[g], GeneticParameters.ParameterRanges[g].max, $"gene {g}");
            }
        }
    }

    [Test]
    public void BuildingGenesRoundTripThroughACheckpoint()
    {
        var genes = GeneticParameters.Neutral;
        var span = GeneticParameters.AsSpan(ref genes);
        for (int g = First; g <= Last; g++)
        {
            var range = GeneticParameters.ParameterRanges[g];
            span[g] = range.min + (range.max - range.min) * (0.1f + 0.07f * (g - First));
        }

        var snapshot = new PopulationSnapshot
        {
            Seed = 22, WorldCreated = 33, Captured = 44, LastEntityId = 90, LastColonyId = 80,
            Colonies = new[] { new PopulationSnapshot.Colony
            {
                Id = 65, Leader = 7, X = -80, Z = 400, Hunger = 0.25f, Storage = 230,
                Arm = (byte)ColonyArm.SpeechMuted, Crossover = (byte)CrossoverMode.Linked, LearningRate = 0.1f, GradientNorm = 2, Entropy = 0.2f, ElectionRemaining = 31
            } },
            Agents = new[] { new PopulationSnapshot.Agent
            {
                Id = 7, ColonyId = 65, Parent = 3, Mate = 5, MateLoci = 0x80000005u, Age = 130, Health = 8, Energy = 12, Stomach = 5, Carrying = 2,
                Position = new Vector3(-20, 31, 42), Caste = (byte)Caste.Scout, Fixed = true, AttackRemaining = 0.75, ReviewRemaining = 3.25,
                Stress = 0.55f, LonelySeconds = 42.5f, StressLevel = 1,
                Genes = GeneticParameters.AsReadOnlySpan(in genes).ToArray()
            } }
        };

        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, snapshot);
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, snapshot.Seed, snapshot.WorldCreated);
        CollectionAssert.AreEqual(snapshot.Agents[0].Genes, loaded.Agents[0].Genes);
        Assert.AreEqual(GeneticParameters.GeneCount, loaded.Agents[0].Genes.Length);
    }
}
