using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.TestTools;

[Category("Regression")]
public class PopulationCheckpointTests
{
    private readonly string world = Guid.NewGuid().ToString("N");

    private static PopulationSnapshot Example()
    {
        var genes = GeneticParameters.Neutral;
        return new PopulationSnapshot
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
                Help = new[]
                {
                    new PopulationSnapshot.HelpRecord { Partner = 12, Balance = 3.5f, ComfortAccum = 0.25f, BalanceAge = 4f, ComfortAge = 8f, GaveAge = -1f, ReceivedAge = 4f, MetAge = 4f },
                    new PopulationSnapshot.HelpRecord { Partner = -5, Balance = -1f, ComfortAccum = 0f, BalanceAge = 30f, ComfortAge = -1f, GaveAge = 30f, ReceivedAge = -1f, MetAge = 30f },
                },
                Genes = GeneticParameters.AsReadOnlySpan(in genes).ToArray()
            } }
        };
    }

    [Test]
    public void DaughterPatternSurvivesASettlementCheckpoint()
    {
        var s = Example();
        s.Settlements = new Dictionary<long, int>();
        s.Colonies[0].PatternCode = 112;
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        var copy = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
        Assert.AreEqual(112, copy.Colonies[0].PatternCode);
    }

    [Test]
    public void FuelSitesRoundTripAndRejectInvalidAmounts()
    {
        var s = Example();
        s.Settlements = new Dictionary<long, int>();
        s.FuelSites = new Dictionary<long, float> { [-1L] = 4f, [1L << 32] = 8f };
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        var copy = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
        CollectionAssert.AreEquivalent(s.FuelSites, copy.FuelSites);
        copy.FuelSites[-1L] = float.NaN;
        Assert.Throws<InvalidDataException>(() => copy.Validate(s.Seed, s.WorldCreated));
    }

    [Test]
    public void PersonalGeographyRoundTripsAndRejectsTruncation()
    {
        var s = Example();
        ref var agent = ref s.Agents[0];
        agent.RegionSize = 4;
        agent.Regions = new[] { new PopulationSnapshot.Region { X = -2, SeenAge = 17, Strength = 0.6f, Links = 3, Visits = 5 } };
        agent.Landmarks = new[] { new PopulationSnapshot.Landmark { Z = 27, Kind = 1, Age = 300, Amount = 0.7f } };
        agent.Blockages = new[] { new PopulationSnapshot.Blockage { X = -1, Dz = -1, Age = 4, Obstacle = true } };
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        Assert.AreEqual(15, System.BitConverter.ToInt32(stream.ToArray(), 4));
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
        CollectionAssert.AreEqual(agent.Regions, loaded.Regions);
        CollectionAssert.AreEqual(agent.Landmarks, loaded.Landmarks);
        CollectionAssert.AreEqual(agent.Blockages, loaded.Blockages);
        stream.SetLength(stream.Length - 1);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(stream, s.Seed, s.WorldCreated));
        agent.Regions[0].Cost = float.NaN;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    private LogType _previousFilter;

    [SetUp]
    public void MuteInfoLogs()
    {
        _previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Warning;
    }

    [TearDown]
    public void Clean()
    {
        Debug.unityLogger.filterLogType = _previousFilter;
        string directory = WorldRegistry.GetWorldDirectory(world);
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    [Test]
    public void MissingPopulatedAndEmptyAreDistinct()
    {
        var s = Example();
        Assert.IsNull(PopulationRepository.Load(world, s.Seed, s.WorldCreated));
        PopulationRepository.Save(world, s, s.Seed, s.WorldCreated);
        var loaded = PopulationRepository.Load(world, s.Seed, s.WorldCreated);
        Assert.AreEqual(s.Colonies, loaded.Colonies);
        var agent = loaded.Agents[0];
        CollectionAssert.AreEqual(s.Agents[0].Genes, agent.Genes);
        agent.Genes = s.Agents[0].Genes;
        CollectionAssert.AreEqual(s.Agents[0].Help, agent.Help);
        agent.Help = s.Agents[0].Help;
        Assert.AreEqual(s.Agents[0], agent);
        Assert.AreEqual(s.LastEntityId, loaded.LastEntityId);
        Assert.AreEqual(s.LastColonyId, loaded.LastColonyId);
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Load(world, s.Seed + 1, s.WorldCreated));
        s.Agents = Array.Empty<PopulationSnapshot.Agent>();
        PopulationRepository.Save(world, s, s.Seed, s.WorldCreated);
        Assert.IsEmpty(PopulationRepository.Load(world, s.Seed, s.WorldCreated).Agents);
    }

    [Test]
    public void EveryColonyArmSurvivesTheRoundTrip()
    {
        var s = Example();
        for (byte arm = 0; arm < (byte)ColonyArm.Count; arm++)
        {
            s.Colonies[0].Arm = arm;
            using var stream = new MemoryStream();
            PopulationRepository.Write(stream, s);
            stream.Position = 0;
            var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
            Assert.AreEqual(arm, loaded.Colonies[0].Arm);
        }
    }

    [TestCase((byte)ColonyArm.Count)]
    [TestCase(byte.MaxValue)]
    public void UnknownColonyArmIsRejectedOnLoad(byte arm)
    {
        var s = Example();
        s.Colonies[0].Arm = arm;
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(stream, s.Seed, s.WorldCreated));
    }

    [Test]
    public void StressStateSurvivesTheRoundTrip()
    {
        var s = Example();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
        Assert.AreEqual(0.55f, loaded.Agents[0].Stress);
        Assert.AreEqual(42.5f, loaded.Agents[0].LonelySeconds);
        Assert.AreEqual(1, loaded.Agents[0].StressLevel);
    }

    [Test]
    public void HelpLogSurvivesTheRoundTripAndAgentsWithoutEntriesStayEmpty()
    {
        var s = Example();
        s.Agents[0].Help = null;
        using var empty = new MemoryStream();
        PopulationRepository.Write(empty, s);
        empty.Position = 0;
        Assert.IsEmpty(PopulationRepository.Read(empty, s.Seed, s.WorldCreated).Agents[0].Help);

        s = Example();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        var help = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0].Help;
        Assert.AreEqual(2, help.Length);
        Assert.AreEqual(12, help[0].Partner);
        Assert.AreEqual(3.5f, help[0].Balance);
        Assert.AreEqual(-1f, help[0].GaveAge);
        Assert.AreEqual(-5, help[1].Partner);
    }

    [Test]
    public void HeldObjectSurvivesCheckpointAndInvalidStockIsRejected()
    {
        var s = Example();
        s.Agents[0].HeldPrefabId = 12;
        s.Agents[0].HeldAmount = 3;
        s.Agents[0].HeldOrigin = -123;
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        var agent = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
        Assert.AreEqual(12, agent.HeldPrefabId);
        Assert.AreEqual(3, agent.HeldAmount);
        Assert.AreEqual(-123, agent.HeldOrigin);
        s.Agents[0].HeldAmount = 0;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    private static PopulationSnapshot ExampleWithHeldFood()
    {
        var s = Example();
        ref var a = ref s.Agents[0];
        a.HeldPrefabId = 12;
        a.HeldAmount = 1;
        a.HeldOrigin = HeldOriginMark;
        a.HeldEnergy = 13.5f;
        a.HeldMaturity = 200;
        a.HeldInfected = true;
        a.HeldFruit = true;
        a.HeldStrainId = 77UL;
        a.HeldLineageId = 78UL;
        a.HeldCodons = new ushort[] { 4, 5, 6 };
        return s;
    }

    private const long HeldOriginMark = 0x1122334455667788L;

    [Test]
    public void HeldFoodKeepsItsStateInTheCheckpoint()
    {
        var s = ExampleWithHeldFood();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        var agent = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
        Assert.AreEqual(13.5f, agent.HeldEnergy);
        Assert.AreEqual(200, agent.HeldMaturity);
        Assert.IsTrue(agent.HeldInfected);
        Assert.IsTrue(agent.HeldFruit);
        Assert.AreEqual(77UL, agent.HeldStrainId);
        Assert.AreEqual(78UL, agent.HeldLineageId);
        CollectionAssert.AreEqual(s.Agents[0].HeldCodons, agent.HeldCodons);
    }

    [Test]
    public void AVersion7CheckpointLoadsWithNoStateOfHeldFood()
    {
        const int HeldFoodBytes = sizeof(float) + 3 + 2 * sizeof(ulong) + 1;
        var s = ExampleWithHeldFood();
        s.Agents[0].HeldCodons = null;
        using var written = new MemoryStream();
        PopulationRepository.Write(written, s);
        var bytes = new System.Collections.Generic.List<byte>(written.ToArray());
        byte[] mark = BitConverter.GetBytes(HeldOriginMark);
        int at = -1;
        for (int i = 0; i + mark.Length <= bytes.Count && at < 0; i++)
        {
            int k = 0;
            while (k < mark.Length && bytes[i + k] == mark[k]) k++;
            if (k == mark.Length) at = i + mark.Length;
        }
        Assert.Greater(at, 0);
        bytes.RemoveRange(at, HeldFoodBytes);
        DropCraft(bytes);
        DropRecipes(bytes);
        DropNewGenes(bytes);
        byte[] old = bytes.ToArray();
        BitConverter.GetBytes(7).CopyTo(old, 4);

        using var stream = new MemoryStream(old);
        var agent = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
        Assert.AreEqual(12, agent.HeldPrefabId);
        Assert.AreEqual(HeldOriginMark, agent.HeldOrigin);
        Assert.AreEqual(0f, agent.HeldEnergy);
        Assert.AreEqual(0, agent.HeldMaturity);
        Assert.IsFalse(agent.HeldInfected);
        Assert.IsNull(agent.HeldCodons);
        AssertOldGenesKept(s.Agents[0].Genes, agent.Genes);
    }

    // The last agent ends with its genes and its formula, here none: one byte. A file of one agent loses both from its end.
    private static void DropNewGenes(System.Collections.Generic.List<byte> bytes)
    {
        bytes.RemoveAt(bytes.Count - 1);
        int drop = sizeof(float) * (PopulationSnapshot.GeneCount - PopulationSnapshot.GeneCountV8);
        bytes.RemoveRange(bytes.Count - drop, drop);
    }

    [Test]
    public void LargeBuildSiteKeepsItsCellCountAndNextIndex()
    {
        var snapshot = Example();
        var cells = new PopulationSnapshot.SiteCell[PopulationSnapshot.MaxSiteCells];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = new PopulationSnapshot.SiteCell
            {
                X = (sbyte)(i % 8), Y = (sbyte)(i / 8 % 8), Level = (byte)(i / 64),
                ObjectId = 1, RepairAge = i
            };
        snapshot.Colonies[0].Sites = new[]
        {
            new PopulationSnapshot.Site { Height = 8, HalfX = 7, HalfY = 7, Next = (ushort)cells.Length, Cells = cells }
        };
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, snapshot);
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, snapshot.Seed, snapshot.WorldCreated);
        var site = loaded.Colonies[0].Sites[0];
        Assert.Greater(cells.Length, byte.MaxValue);
        Assert.AreEqual(cells.Length, site.Next);
        CollectionAssert.AreEqual(cells, site.Cells);
        CollectionAssert.AreEqual(snapshot.Agents[0].Genes, loaded.Agents[0].Genes);
    }

    [Test]
    public void Version12BuildSiteReadsSingleByteCounts()
    {
        var snapshot = Example();
        snapshot.Agents = Array.Empty<PopulationSnapshot.Agent>();
        snapshot.Colonies[0].Leader = 0;
        using var written = new MemoryStream();
        PopulationRepository.Write(written, snapshot);
        var bytes = new System.Collections.Generic.List<byte>(written.ToArray());
        bytes.RemoveRange(44 + 47 + sizeof(ulong) + CraftBestBytes, V14ColonyBytes);
        using var stream = new MemoryStream();
        stream.Write(bytes.ToArray(), 0, bytes.Count);
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            stream.Position = sizeof(uint);
            writer.Write(12);
            // The empty site list of the only colony is the last byte.
            stream.Position = stream.Length - 1;
            writer.Write((byte)1);
            writer.Write(0L);
            writer.Write((byte)1); // Next
            writer.Write(new byte[] { 1, 1, 1, 4, 2 });
            writer.Write((ushort)9);
            writer.Write(0.25f);
            writer.Write((byte)1); // Cells
            writer.Write(new byte[] { 0, 0, 0 });
            writer.Write((ushort)7);
            writer.Write(3.5f);
        }
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, snapshot.Seed, snapshot.WorldCreated);
        var site = loaded.Colonies[0].Sites[0];
        Assert.AreEqual(1, site.Next);
        Assert.AreEqual(1, site.Cells.Length);
        Assert.AreEqual(7, site.Cells[0].ObjectId);
        Assert.AreEqual(3.5f, site.Cells[0].RepairAge);
    }

    private const int CraftBestBytes = PopulationSnapshot.MaxRecipes;
    private const int V14ColonyBytes = sizeof(short) + sizeof(byte);

    // What versions 12 and 14 added to a whole file of one colony and one agent without a formula: the best matches after the recipes,
    // the brain slot and stage at the end of the colony fields, and the quality of the held thing before the genes.
    private static void DropCraft(System.Collections.Generic.List<byte> bytes)
    {
        bytes.RemoveRange(bytes.Count - 1 - sizeof(float) * PopulationSnapshot.GeneCount - 2, 2);
        bytes.RemoveRange(44 + 47 + sizeof(ulong) + CraftBestBytes, V14ColonyBytes);
        bytes.RemoveRange(44 + 47 + sizeof(ulong), CraftBestBytes);
    }

    // The recipes of the only colony lie after the header of 44 bytes and the 47 bytes of its older fields.
    private static void DropRecipes(System.Collections.Generic.List<byte> bytes) => bytes.RemoveRange(44 + 47, sizeof(ulong));

    [Test]
    public void TheRecipesOfAColonyAreKeptAndAVersion10CheckpointLoadsWithNone()
    {
        const ulong Known = 1UL << 63 | 1UL << 4 | 1UL;
        var s = Example();
        s.Colonies[0].Recipes = Known;
        using var written = new MemoryStream();
        PopulationRepository.Write(written, s);
        written.Position = 0;
        Assert.AreEqual(Known, PopulationRepository.Read(written, s.Seed, s.WorldCreated).Colonies[0].Recipes);

        var bytes = new System.Collections.Generic.List<byte>(written.ToArray());
        DropCraft(bytes);
        DropRecipes(bytes);
        byte[] old = bytes.ToArray();
        BitConverter.GetBytes(10).CopyTo(old, 4);
        using var stream = new MemoryStream(old);
        var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
        Assert.AreEqual(0UL, loaded.Colonies[0].Recipes);
        Assert.AreEqual(s.Colonies[0].ElectionRemaining, loaded.Colonies[0].ElectionRemaining);
        CollectionAssert.AreEqual(s.Agents[0].Genes, loaded.Agents[0].Genes);
    }

    [Test]
    public void TheQualityOfAHeldThingAndTheBestMatchesAreKeptAndAVersion11CheckpointLoadsWithNone()
    {
        var s = ExampleWithHeldFood();
        s.Agents[0].HeldFlaw = 20;
        s.Agents[0].HeldDefect = 3;
        s.Colonies[0].Recipes = 5UL;
        s.Colonies[0].CraftBest = new byte[PopulationSnapshot.MaxRecipes];
        s.Colonies[0].CraftBest[2] = 96;
        s.Colonies[0].CraftBest[63] = 100;
        using var written = new MemoryStream();
        PopulationRepository.Write(written, s);
        written.Position = 0;
        var loaded = PopulationRepository.Read(written, s.Seed, s.WorldCreated);
        Assert.AreEqual(20, loaded.Agents[0].HeldFlaw);
        Assert.AreEqual(3, loaded.Agents[0].HeldDefect);
        CollectionAssert.AreEqual(s.Colonies[0].CraftBest, loaded.Colonies[0].CraftBest);

        var bytes = new System.Collections.Generic.List<byte>(written.ToArray());
        DropCraft(bytes);
        byte[] old = bytes.ToArray();
        BitConverter.GetBytes(11).CopyTo(old, 4);
        using var stream = new MemoryStream(old);
        loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
        Assert.AreEqual(0, loaded.Agents[0].HeldFlaw);
        Assert.AreEqual(0, loaded.Agents[0].HeldDefect);
        Assert.IsNull(loaded.Colonies[0].CraftBest);
        Assert.AreEqual(5UL, loaded.Colonies[0].Recipes);
        Assert.AreEqual(13.5f, loaded.Agents[0].HeldEnergy);
        CollectionAssert.AreEqual(s.Agents[0].Genes, loaded.Agents[0].Genes);
    }

    [TestCase(20, 0)]
    [TestCase(0, 3)]
    [TestCase(100, 3)]
    [TestCase(20, 13)]
    public void AnImpossibleQualityIsRejected(int flaw, int defect)
    {
        var s = ExampleWithHeldFood();
        s.Agents[0].HeldFlaw = (byte)flaw;
        s.Agents[0].HeldDefect = (byte)defect;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    private static void AssertOldGenesKept(float[] saved, float[] loaded)
    {
        Assert.AreEqual(GeneticParameters.GeneCount, loaded.Length);
        for (int i = 0; i < PopulationSnapshot.GeneCountV8; i++) Assert.AreEqual(saved[i], loaded[i], $"gene {i}");
        Assert.AreEqual(1f, loaded[GeneticParameters.IdxObedience]);
        Assert.AreEqual(0f, loaded[GeneticParameters.IdxHandleBias]);
    }

    [Test]
    public void AVersion8CheckpointLoadsWithNeutralNewGenes()
    {
        Assert.AreEqual(GeneticParameters.GeneCount, PopulationSnapshot.GeneCount);
        Assert.AreEqual(GeneticParameters.IdxObedience, PopulationSnapshot.GeneCountV8);
        var s = ExampleWithHeldFood();
        using var written = new MemoryStream();
        PopulationRepository.Write(written, s);
        var bytes = new System.Collections.Generic.List<byte>(written.ToArray());
        var shorter = new System.Collections.Generic.List<byte>(bytes);
        DropNewGenes(shorter);
        byte[] withoutGenes = shorter.ToArray();
        DropCraft(bytes);
        DropNewGenes(bytes);
        DropRecipes(bytes);
        byte[] old = bytes.ToArray();
        BitConverter.GetBytes(8).CopyTo(old, 4);

        using var stream = new MemoryStream(old);
        var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
        Assert.AreEqual(13.5f, loaded.Agents[0].HeldEnergy);
        CollectionAssert.AreEqual(s.Agents[0].HeldCodons, loaded.Agents[0].HeldCodons);
        AssertOldGenesKept(s.Agents[0].Genes, loaded.Agents[0].Genes);
        Assert.DoesNotThrow(() => EntityManager.ValidatePopulationGenes(loaded));

        using var shortened = new MemoryStream(withoutGenes);
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(shortened, s.Seed, s.WorldCreated), "a new file must hold every gene");
    }

    [Test]
    public void AVersion9CheckpointLoadsWithoutFormulas()
    {
        var s = ExampleWithHeldFood();
        using var written = new MemoryStream();
        PopulationRepository.Write(written, s);
        var bytes = new System.Collections.Generic.List<byte>(written.ToArray());
        DropCraft(bytes);
        bytes.RemoveAt(bytes.Count - 1);
        DropRecipes(bytes);
        byte[] old = bytes.ToArray();
        BitConverter.GetBytes(9).CopyTo(old, 4);

        using var stream = new MemoryStream(old);
        var agent = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
        CollectionAssert.AreEqual(s.Agents[0].Genes, agent.Genes);
        Assert.IsNull(agent.BeliefOps);
        Assert.IsNull(agent.BeliefArgs);
        Assert.AreEqual(0, agent.BeliefDepth);
    }

    private static PopulationSnapshot ExampleWithBelief()
    {
        var s = Example();
        s.Agents[0].BeliefOps   = new[] { KnowledgeMath.OpVar, KnowledgeMath.OpConst, KnowledgeMath.OpMul };
        s.Agents[0].BeliefArgs  = new[] { 4f, -1.5f, 0f };
        s.Agents[0].BeliefDepth = 3;
        return s;
    }

    private static PopulationSnapshot.Agent RoundTrip(PopulationSnapshot s)
    {
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        return PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
    }

    [Test]
    public void ABeliefPredictsTheSameAfterTheRoundTrip()
    {
        Assert.AreEqual(KnowledgeMath.MaxNodes, PopulationSnapshot.MaxBeliefNodes);
        var s = ExampleWithBelief();
        var agent = RoundTrip(s);
        var before = new KnowledgeSystem(1);
        var after  = new KnowledgeSystem(1);
        Assert.IsTrue(before.TryRestore(0, s.Agents[0].BeliefOps, s.Agents[0].BeliefArgs, s.Agents[0].BeliefDepth));
        Assert.IsTrue(after.TryRestore(0, agent.BeliefOps, agent.BeliefArgs, agent.BeliefDepth));
        var x = new float[KnowledgeSystem.Features];
        x[4] = 0.7f;
        Assert.AreEqual(-1.05f, after.Predict(0, x), 1e-5f);
        Assert.AreEqual(before.Predict(0, x), after.Predict(0, x));
        Assert.AreEqual(3, after.Depth(0));

        Assert.IsTrue(after.TryCopyBest(0, out var ops, out var args));
        CollectionAssert.AreEqual(s.Agents[0].BeliefOps, ops);
        CollectionAssert.AreEqual(s.Agents[0].BeliefArgs, args);
    }

    [TestCase("operation")]
    [TestCase("feature")]
    [TestCase("constant")]
    [TestCase("shape")]
    public void ACorruptedBeliefIsDroppedAndTheAgentLoads(string fault)
    {
        var s = ExampleWithBelief();
        if (fault == "operation") s.Agents[0].BeliefOps[2] = 200;
        if (fault == "feature") s.Agents[0].BeliefArgs[0] = KnowledgeSystem.Features;
        if (fault == "constant") s.Agents[0].BeliefArgs[1] = float.NaN;
        if (fault == "shape") s.Agents[0].BeliefOps[0] = KnowledgeMath.OpAdd;
        var agent = RoundTrip(s);
        Assert.AreEqual(7, agent.Id);
        var system = new KnowledgeSystem(1);
        Assert.IsFalse(system.TryRestore(0, agent.BeliefOps, agent.BeliefArgs, agent.BeliefDepth));
        Assert.AreEqual(0, system.BestNodes(0));
        Assert.AreEqual(Unity.Mathematics.float3.zero, system.Belief(0));
    }

    [Test]
    public void ANodeCountBeyondTheLimitIsRefusedBeforeReading()
    {
        var s = ExampleWithBelief();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        byte[] bytes = stream.ToArray();
        int nodes = s.Agents[0].BeliefOps.Length;
        int at = bytes.Length - nodes * (sizeof(byte) + sizeof(float)) - sizeof(ushort) - 1;
        Assert.AreEqual(nodes, bytes[at]);
        foreach (byte count in new byte[] { PopulationSnapshot.MaxBeliefNodes + 1, 255, 4 })
        {
            bytes[at] = count;
            using var bad = new MemoryStream(bytes);
            Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(bad, s.Seed, s.WorldCreated), $"count {count}");
        }
        s.Agents[0].BeliefArgs = new float[2];
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    [TestCase("energy")]
    [TestCase("codons")]
    [TestCase("nothing held")]
    public void RefusesInvalidHeldFood(string fault)
    {
        var s = ExampleWithHeldFood();
        if (fault == "energy") s.Agents[0].HeldEnergy = float.NaN;
        if (fault == "codons") s.Agents[0].HeldCodons = new ushort[PopulationSnapshot.MaxHeldCodons + 1];
        if (fault == "nothing held") s.Agents[0].HeldPrefabId = s.Agents[0].HeldAmount = 0;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    [Test]
    public void MateYoungerThanChildIsRefused()
    {
        var s = Example();
        s.Agents[0].Mate = s.Agents[0].Id;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    [TestCase("count")]
    [TestCase("partner")]
    [TestCase("age")]
    [TestCase("balance")]
    public void RefusesInvalidHelpEntries(string fault)
    {
        var s = Example();
        if (fault == "count") s.Agents[0].Help = new PopulationSnapshot.HelpRecord[PopulationSnapshot.MaxHelpEntries + 1];
        if (fault == "partner") s.Agents[0].Help[0].Partner = 0;
        if (fault == "age") s.Agents[0].Help[0].MetAge = -3f;
        if (fault == "balance") s.Agents[0].Help[0].Balance = float.NaN;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    [Test]
    public void TruncatedHelpRecordsAreRefused()
    {
        var s = Example();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.SetLength(stream.Length - 5);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(stream, s.Seed, s.WorldCreated));
    }

    [TestCase(1.5f, 0f, (byte)0)]
    [TestCase(float.NaN, 0f, (byte)0)]
    [TestCase(0.5f, -1f, (byte)0)]
    [TestCase(0.5f, 0f, (byte)3)]
    public void RefusesInvalidStressState(float stress, float lonely, byte level)
    {
        var s = Example();
        s.Agents[0].Stress = stress;
        s.Agents[0].LonelySeconds = lonely;
        s.Agents[0].StressLevel = level;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    [TestCase(1)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    public void OlderVersionsAreRefusedWhole(int version)
    {
        var s = Example();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 4;
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) writer.Write(version);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(stream, s.Seed, s.WorldCreated));
    }

    [Test]
    public void EveryCrossoverModeSurvivesTheRoundTrip()
    {
        var s = Example();
        for (byte mode = 0; mode < (byte)CrossoverMode.Count; mode++)
        {
            s.Colonies[0].Crossover = mode;
            using var stream = new MemoryStream();
            PopulationRepository.Write(stream, s);
            stream.Position = 0;
            var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated);
            Assert.AreEqual(mode, loaded.Colonies[0].Crossover);
        }
    }

    [TestCase((byte)CrossoverMode.Count)]
    [TestCase(byte.MaxValue)]
    public void UnknownCrossoverModeIsRejectedOnLoad(byte mode)
    {
        var s = Example();
        s.Colonies[0].Crossover = mode;
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(stream, s.Seed, s.WorldCreated));
    }

    [Test]
    public void GenesOfTheOldShapeAreRefused()
    {
        var s = Example();
        s.Agents[0].Genes = new float[PopulationSnapshot.GeneCount - 1];
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }

    [TestCase("duplicate")]
    [TestCase("orphan")]
    [TestCase("nan")]
    [TestCase("highwater")]
    public void InvalidReplacementPreservesPreviousCheckpoint(string fault)
    {
        var s = Example();
        PopulationRepository.Save(world, s, s.Seed, s.WorldCreated);
        if (fault == "duplicate") s.Agents = new[] { s.Agents[0], s.Agents[0] };
        if (fault == "orphan") s.Agents[0].ColonyId++;
        if (fault == "nan") s.Agents[0].Genes[2] = float.NaN;
        if (fault == "highwater") s.LastEntityId = 4;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Save(world, s, s.Seed, s.WorldCreated));
        Assert.AreEqual(7, PopulationRepository.Load(world, s.Seed, s.WorldCreated).Agents[0].Id);
    }

    [TestCase(4, 4)]
    [TestCase(36, -1)]
    [TestCase(40, int.MaxValue)]
    [TestCase(40, 0)]
    public void RefusesCorruptHeaderBeforeReadingRecords(int offset, int value)
    {
        var s = Example();
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        stream.Position = offset;
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        writer.Write(value);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PopulationRepository.Read(stream, s.Seed, s.WorldCreated));
    }

    [Test]
    public void ChecksSceneCapacityAndGeneRangesBeforeRegistration()
    {
        var s = Example();
        EntityManager.ValidateRuntimePopulation(s, 1, 0);
        Assert.Throws<InvalidDataException>(() => EntityManager.ValidateRuntimePopulation(s, 0, 1));
        s.Agents[0].Genes[0] = float.MaxValue;
        Assert.Throws<InvalidDataException>(() => EntityManager.ValidateRuntimePopulation(s, 1, 0));
    }

    [UnityTest]
    public IEnumerator ProfileSessionsBelongToWorldAndFlushBeforeSwitch() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var registry = new WorldRegistry(storage, new RavineLogger(null, "profile-checkpoint-test.log"));
        string other = "other_" + world.Substring(0, 20);
        string otherDirectory = WorldRegistry.GetWorldDirectory(other);
        try
        {
            Assert.IsTrue(await registry.CreateWorldAsync(world));
            Assert.IsTrue(await registry.CreateWorldAsync(other));
            Assert.IsTrue(await registry.LoadWorldAsync(world));
            var sessions = registry.ProfilesForCurrentWorld();
            Assert.AreSame(sessions, registry.ProfilesForCurrentWorld());
            Assert.IsTrue(sessions.TryIssue(1, out var profile, out byte[] token));
            Assert.IsFalse(await registry.LoadWorldAsync(other));
            Assert.IsFalse(await registry.UnloadWorldAsync());
            Assert.AreSame(sessions, registry.ProfilesForCurrentWorld());
            profile.Inventory = new[] { new SerializableInventorySlot { title = "stone", amount = 3, isEmpty = false } };
            Assert.IsTrue(sessions.DeferSaveAndDetach(1));
            Assert.IsTrue(await registry.LoadWorldAsync(other));
            Assert.AreNotSame(sessions, registry.ProfilesForCurrentWorld());
            Assert.IsTrue(await registry.LoadWorldAsync(world));
            Assert.IsTrue(registry.ProfilesForCurrentWorld().TryAttach(2, profile.Id, token, out var loaded));
            Assert.AreEqual(3, loaded.Inventory[0].amount);
        }
        finally
        {
            if (Directory.Exists(otherDirectory)) Directory.Delete(otherDirectory, true);
        }
    });

    [UnityTest]
    public IEnumerator OrderedCheckpointsAndSwitchKeepTheOwningWorld() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var registry = new WorldRegistry(storage, new RavineLogger(null, "population-checkpoint-test.log"));
        const string other = "population-test-other";
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.CreateWorldAsync(other));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        int capture = 0;
        registry.RegisterPopulation(() =>
        {
            var s = Example();
            s.Agents[0].Energy = ++capture;
            return s;
        });
        registry.UpdateState(s => { s.currency = 45; s.codex = new CodexSave { version = 1 }; });
        storage.PauseNextWrite();
        var first = registry.SaveCurrentWorldAsync();
        var second = registry.SaveCurrentWorldAsync();
        var change = registry.LoadWorldAsync(other);
        Assert.AreEqual(1, capture);
        storage.Resume();
        Assert.IsTrue(await first);
        Assert.IsTrue(await second);
        Assert.IsTrue(await change);
        Assert.IsNull(registry.LoadedPopulation);
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        Assert.AreEqual(3, registry.LoadedPopulation.Agents[0].Energy);
        Assert.AreEqual(45, registry.GetCurrentState().currency);
        Assert.AreEqual(1, registry.GetCurrentState().codex.version);
    });

    [UnityTest]
    public IEnumerator DedicatedLaunchRequiresTheSameLoadedWorldThroughActivation() => UniTask.ToCoroutine(async () =>
    {
        var manager = Type.GetType("NetworkConnectionManager, Assembly-CSharp", true);
        var check = manager.GetMethod("TryRequireLoadedWorld");
        Assert.IsNotNull(check);
        using var logger = new RavineLogger(null, "dedicated-start-test.log");
        using var registry = new WorldRegistry(new MemoryStorage(), logger);
        Assert.IsTrue(ServiceLocator.Services.Register(registry));
        try
        {
            var args = new object[1];
            Assert.AreEqual(false, check.Invoke(null, args));
            Assert.IsNotNull(args[0]);
            Assert.IsTrue(await registry.CreateWorldAsync(world));
            Assert.AreEqual(false, check.Invoke(null, args));
            Assert.IsTrue(await registry.LoadWorldAsync(world));
            object selected = registry.WorldSession;
            Assert.AreEqual(true, check.Invoke(null, args));
            Assert.IsNull(args[0]);
            Assert.IsTrue(registry.OwnsSession(selected));
            await registry.ReleaseSessionAsync();
            Assert.AreEqual(false, check.Invoke(null, args));
            Assert.IsTrue(await registry.LoadWorldAsync(world));
            Assert.IsFalse(registry.OwnsSession(selected));
            Assert.IsTrue(registry.OwnsSession(registry.WorldSession));
        }
        finally { ServiceLocator.Services.Unregister(registry); }
    });

    [UnityTest]
    public IEnumerator ReturningToMenuReleasesWorldButKeepsCatalogueAndAutosaveOwner() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "session-test.log");
        using var registry = new WorldRegistry(storage, logger);
        using var periodic = new AutosaveCoordinator(registry, logger);
        string other = "next_" + world.Substring(0, 20);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.CreateWorldAsync(other));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        int calls = 0;
        using var hook = periodic.SubscribeBeforeSave(() => calls++);
        registry.UpdateState(s => s.currency = 37);
        Assert.IsTrue(await registry.SaveCurrentWorldAsync());
        periodic.Start();
        await periodic.EndSessionAsync();
        await registry.ReleaseSessionAsync();
        Assert.IsFalse(periodic.IsEnabled);
        Assert.IsFalse(registry.HasLoadedWorld);
        Assert.IsNull(registry.LoadedPopulation);
        Assert.IsTrue(registry.AvailableWorlds.Contains(world));
        Assert.IsTrue(await registry.LoadWorldAsync(other));
        Assert.IsTrue(await registry.SaveCurrentWorldAsync());
        Assert.AreEqual(1, calls);
        await registry.ReleaseSessionAsync();
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        Assert.AreEqual(37, registry.GetCurrentState().currency);
    });

    [UnityTest]
    public IEnumerator PeriodicSaveCapturesAndDisposedOwnerCannotPublish() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        var logger = new RavineLogger(null, "population-periodic-test.log");
        using var registry = new WorldRegistry(storage, logger);
        using var periodic = new AutosaveCoordinator(registry, logger);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        int captures = 0;
        Func<PopulationSnapshot> capture = () =>
        {
            var s = Example();
            s.Agents[0].Energy = ++captures;
            return s;
        };
        registry.RegisterPopulation(capture);
        periodic.SetInterval(1);
        periodic.Start();
        double deadline = Time.realtimeSinceStartupAsDouble + 8;
        while (registry.LoadedPopulation == null && Time.realtimeSinceStartupAsDouble < deadline)
            await UniTask.Yield();
        periodic.Stop();
        Assert.IsNotNull(registry.LoadedPopulation);
        Assert.AreEqual(1, captures);
        var config = registry.GetCurrentConfig();
        var state = registry.GetCurrentState();
        storage.PauseNextWrite();
        var save = registry.SaveCurrentWorldAsync();
        Assert.AreEqual(2, captures);
        registry.ReleasePopulation(capture);
        storage.Resume();
        Assert.IsFalse(await save);
        var existing = PopulationRepository.Load(world, state.seed, config.createdTime);
        Assert.AreEqual(1, existing.Agents[0].Energy);
    });

    [UnityTest]
    public IEnumerator CorruptCheckpointFailsWorldLoadAndKeepsBytes() => UniTask.ToCoroutine(async () =>
    {
        using var registry = new WorldRegistry(new MemoryStorage(), new RavineLogger(null, "population-corrupt-test.log"));
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        string directory = WorldRegistry.GetWorldDirectory(world);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "population.bin");
        var corrupt = new byte[] { 1, 2, 3 };
        File.WriteAllBytes(path, corrupt);
        LogAssert.Expect(LogType.Error, "[ERROR] [WorldRegistry] World load failed: Population: invalid file size");
        Assert.IsFalse(await registry.LoadWorldAsync(world));
        Assert.IsFalse(registry.HasLoadedWorld);
        CollectionAssert.AreEqual(corrupt, File.ReadAllBytes(path));
    });

    [Test]
    public void WorldCaptureDetachesInventoryCacheAndReadsPreviousSchema()
    {
        var slot = new SerializableInventorySlot { title = "stone", amount = 5, isEmpty = false };
        var snapshot = new WorldState { inventory = new[] { slot } }.Clone();
        slot.SetEmpty();
        Assert.AreEqual(5, snapshot.inventory[0].amount);
        byte[] previous = SaveCodec.Serialize(snapshot);
        previous[SaveArchive.HeaderBytes] = 19;
        Array.Resize(ref previous, previous.Length - sizeof(int));
        var old = SaveCodec.Deserialize<WorldState>(previous);
        Assert.IsNull(old.populationDigest);
        Assert.AreEqual(5, old.inventory[0].amount);
    }

    [UnityTest]
    public IEnumerator CancelledCaptureDrainsBeforeFinalSaveEvenWithIntervalZero() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "exit-checkpoint-test.log");
        using var registry = new WorldRegistry(storage, logger);
        using var periodic = new AutosaveCoordinator(registry, logger);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        registry.BeginScene();
        Assert.IsFalse(await registry.SaveCurrentWorldAsync());
        registry.MarkSceneReady();
        periodic.SetInterval(0);
        using var token = new CancellationTokenSource();
        storage.PauseNextWrite();
        var saving = registry.SaveCurrentWorldAsync(token.Token);
        registry.UpdateState(s => s.currency = 81);
        token.Cancel();
        var final = periodic.SaveForExitAsync();
        storage.Resume();
        Assert.IsFalse(await saving);
        Assert.IsTrue(await final);
        registry.SealScene();
        Assert.IsFalse(await registry.SaveCurrentWorldAsync());
        await registry.ReleaseSessionAsync();
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        Assert.AreEqual(81, registry.GetCurrentState().currency);
    });

    [UnityTest]
    public IEnumerator ReplicaNeverCapturesAndFailedExitResumesAutosave() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "replica-checkpoint-test.log");
        using var registry = new WorldRegistry(storage, logger);
        using var periodic = new AutosaveCoordinator(registry, logger);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        int captures = 0;
        using var hook = periodic.SubscribeBeforeSave(() => captures++);
        WorldAuthority.SetReplicaSession(true);
        try
        {
            Assert.IsFalse(await registry.SaveCurrentWorldAsync());
            Assert.IsTrue(await periodic.SaveForExitAsync());
            Assert.AreEqual(0, captures);
        }
        finally { WorldAuthority.SetReplicaSession(false); }
        periodic.Start();
        storage.FailOnce = "_config";
        ExpectFailure("Checkpoint failed");
        Assert.IsFalse(await periodic.SaveForExitAsync());
        Assert.IsTrue(periodic.IsEnabled);
        Assert.IsTrue(await periodic.SaveForExitAsync());
        Assert.IsFalse(periodic.IsEnabled);
    });

    private static void ExpectFailure(string message) =>
        LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("WorldRegistry.*" + message));

    [UnityTest]
    public IEnumerator StarterRetryAndInterruptedPublicationRecoverOneGeneration() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "starter-replay-test.log");
        using var registry = new WorldRegistry(storage, logger);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        registry.RegisterPopulation(Example);
        var slots = new[] { new SerializableInventorySlot { title = "stone", amount = 2, isEmpty = false } };
        Assert.IsTrue(registry.PrepareStarterInventory(slots));
        storage.FailOnce = "_files";
        ExpectFailure("Checkpoint failed");
        Assert.IsFalse(await registry.SaveCurrentWorldAsync());
        Assert.IsTrue(registry.StarterSavePending);
        Assert.IsFalse(registry.PrepareStarterInventory(Array.Empty<SerializableInventorySlot>()));
        Assert.IsNull(PopulationRepository.Load(world, registry.GetCurrentState().seed, registry.GetCurrentConfig().createdTime));
        registry.UpdateState(s => s.currency = 37);
        storage.FailOnce = "world_data_" + world;
        ExpectFailure("Checkpoint failed");
        Assert.IsFalse(await registry.SaveCurrentWorldAsync());
        using var reopened = new WorldRegistry(storage, logger);
        Assert.IsTrue(await reopened.LoadWorldAsync(world));
        Assert.AreEqual(37, reopened.GetCurrentState().currency);
        Assert.AreEqual(2, reopened.GetCurrentState().inventory[0].amount);
        Assert.IsFalse(reopened.PrepareStarterInventory(slots));
        Assert.AreEqual(8, reopened.LoadedPopulation.Agents[0].Health);
        var other = Example();
        other.Agents[0].Health = 3;
        other.Seed = reopened.GetCurrentState().seed;
        other.WorldCreated = reopened.GetCurrentConfig().createdTime;
        PopulationRepository.Save(world, other, other.Seed, other.WorldCreated);
        await reopened.ReleaseSessionAsync();
        ExpectFailure("Population generation mismatch");
        Assert.IsFalse(await reopened.LoadWorldAsync(world));
    });

    [UnityTest]
    public IEnumerator RenameRollbackKeepsSourceAndNeverConsumesDestination() => UniTask.ToCoroutine(async () =>
    {
        string source = WorldRegistry.GetWorldDirectory(world);
        string other = "new_" + world.Substring(0, 20);
        string target = WorldRegistry.GetWorldDirectory(other);
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "catalogue-test.log");
        using var registry = new WorldRegistry(storage, logger);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        string identity = registry.GetCurrentState().worldIdentity;
        var store = new PlayerProfileStore(world);
        var profile = store.Issue(out var token);
        Directory.CreateDirectory(Path.Combine(source, "chunks"));
        File.WriteAllText(Path.Combine(source, "chunks", "keep"), "original");
        Assert.IsFalse(await registry.RenameWorldAsync(world, world.ToUpperInvariant()));
        Assert.IsFalse(await registry.RenameWorldAsync(world, "../invalid"));
        Assert.IsFalse(Directory.Exists(target));
        Directory.CreateDirectory(target);
        try
        {
            File.WriteAllText(Path.Combine(target, "keep"), "unrelated");
            Assert.IsFalse(await registry.RenameWorldAsync(world, other));
            Assert.AreEqual("unrelated", File.ReadAllText(Path.Combine(target, "keep")));
            Directory.Delete(target, true);
            storage.FailOnce = "worlds_list";
            ExpectFailure("Rename failed");
            Assert.IsFalse(await registry.RenameWorldAsync(world, other));
            Assert.IsTrue(store.Authenticate(profile.Id, token, out _));
            Assert.IsFalse(Directory.Exists(target));
            Assert.IsTrue(await registry.RenameWorldAsync(world, other));
            Assert.AreEqual("original", File.ReadAllText(Path.Combine(target, "chunks", "keep")));
            Assert.IsTrue(new PlayerProfileStore(other).Authenticate(profile.Id, token, out _));
            Assert.IsTrue(await registry.UnloadWorldAsync());
            Assert.IsTrue(await registry.LoadWorldAsync(other));
            Assert.AreEqual(identity, registry.GetCurrentState().worldIdentity);
            Assert.IsTrue(await registry.UnloadWorldAsync());
            Assert.IsTrue(await registry.DeleteWorldAsync(other));
            Assert.IsFalse(Directory.Exists(target));
        }
        finally { if (Directory.Exists(target)) Directory.Delete(target, true); }
    });

    [UnityTest]
    public IEnumerator TenSessionsAlternateWorldsWithoutSharingCapturesOrPopulation() => UniTask.ToCoroutine(async () =>
    {
        string other = Guid.NewGuid().ToString("N");
        using var logger = new RavineLogger(null, "alternating-worlds-test.log");
        using var registry = new WorldRegistry(new MemoryStorage(), logger);
        using var autosave = new AutosaveCoordinator(registry, logger);
        int captures = 0;
        try
        {
            Assert.IsTrue(await registry.CreateWorldAsync(world));
            Assert.IsTrue(await registry.CreateWorldAsync(other));
            for (int i = 0; i < 10; i++)
            {
                Assert.IsTrue(await registry.LoadWorldAsync(i % 2 == 0 ? world : other));
                registry.BeginScene();
                Assert.IsFalse(registry.CanWriteSession);
                Assert.IsFalse(registry.HasPopulationProvider);
                if (i >= 2)
                {
                    Assert.AreEqual(i - 1, registry.GetCurrentState().currency);
                    Assert.AreEqual(i - 1, registry.LoadedPopulation.Agents[0].Health);
                }
                var snapshot = Example();
                snapshot.Agents[0].Health = i + 1;
                registry.RegisterPopulation(() => snapshot);
                registry.MarkSceneReady();
                registry.UpdateState(state => state.currency = i + 1);
                autosave.SubscribeBeforeSave(() => { captures++; });
                Assert.IsTrue(await autosave.SaveForExitAsync());
                Assert.AreEqual(i + 1, captures);
                registry.SealScene();
                await autosave.EndSessionAsync();
                await registry.ReleaseSessionAsync();
                Assert.IsFalse(registry.HasLoadedWorld);
                Assert.IsFalse(registry.InScene);
            }
        }
        finally
        {
            string path = WorldRegistry.GetWorldDirectory(other);
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
    });

    [UnityTest]
    public IEnumerator ExitCancelsRunningAutosaveAndCapturesLatestState() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "autosave-drain-test.log");
        using var registry = new WorldRegistry(storage, logger);
        using var periodic = new AutosaveCoordinator(registry, logger);
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        storage.PauseNextWrite();
        periodic.SetInterval(1);
        periodic.Start();
        double deadline = Time.realtimeSinceStartupAsDouble + 8;
        while (!storage.Paused && Time.realtimeSinceStartupAsDouble < deadline) await UniTask.Yield();
        try
        {
            Assert.IsTrue(storage.Paused);
            registry.UpdateState(s => s.currency = 93);
            var exit = periodic.SaveForExitAsync();
            Assert.IsFalse(periodic.IsEnabled);
            storage.Resume();
            Assert.IsTrue(await exit);
            await registry.ReleaseSessionAsync();
            Assert.IsTrue(await registry.LoadWorldAsync(world));
            Assert.AreEqual(93, registry.GetCurrentState().currency);
        }
        finally { storage.Resume(); }
    });

    [UnityTest]
    public IEnumerator FailedCreateAndDeleteDoNotPublishPartialCatalogue() => UniTask.ToCoroutine(async () =>
    {
        var storage = new MemoryStorage();
        using var logger = new RavineLogger(null, "catalogue-retry-test.log");
        using var registry = new WorldRegistry(storage, logger);
        storage.FailOnce = "world_data_" + world;
        ExpectFailure("Ошибка создания мира");
        Assert.IsFalse(await registry.CreateWorldAsync(world));
        Assert.IsFalse(await registry.ExistsAsync(world));
        Assert.IsTrue(await registry.CreateWorldAsync(world));
        string root = WorldRegistry.GetWorldDirectory(world);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "keep"), "original");
        storage.FailOnce = "worlds_list";
        ExpectFailure("Delete failed");
        Assert.IsFalse(await registry.DeleteWorldAsync(world));
        Assert.AreEqual("original", File.ReadAllText(Path.Combine(root, "keep")));
        Assert.IsTrue(await registry.LoadWorldAsync(world));
        registry.BeginScene();
        Assert.IsFalse(await registry.RenameWorldAsync(world, "busy"));
        Assert.IsFalse(await registry.DeleteWorldAsync(world));
        Assert.IsFalse(await registry.UnloadWorldAsync());
        await registry.ReleaseSessionAsync();
        Assert.IsTrue(await registry.DeleteWorldAsync(world));
    });

    private sealed class MemoryStorage : IAsyncPersistentStorage
    {
        private readonly Dictionary<string, object> data = new();
        private UniTaskCompletionSource gate;
        private bool pause;
        public string FailOnce;
        public bool Paused { get; private set; }
        public void PauseNextWrite() { gate = new UniTaskCompletionSource(); pause = true; }
        public void Resume() => gate.TrySetResult();

        public async UniTask SaveAsync<T>(string key, T value, CancellationToken ct = default)
        {
            if (pause) { pause = false; Paused = true; await gate.Task; Paused = false; }
            if (FailOnce != null && key.EndsWith(FailOnce, StringComparison.Ordinal))
            {
                FailOnce = null;
                throw new IOException("Injected write failure");
            }
            data[key] = value;
        }

        public UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default)
            => UniTask.FromResult(data.TryGetValue(key, out var value) ? (T)value : default);
        public UniTask<bool> ExistsAsync(string key, CancellationToken ct = default) => UniTask.FromResult(data.ContainsKey(key));
        public UniTask DeleteAsync(string key, CancellationToken ct = default)
        {
            data.Remove(key);
            return UniTask.CompletedTask;
        }
    }

    [Test]
    public void VersionSixteenPreservesDirectedConnectionRecords()
    {
        var s = Example();
        ref var a = ref s.Agents[0];
        a.RegionSize = 4;
        a.Regions = new[] { new PopulationSnapshot.Region(), new PopulationSnapshot.Region { X = 4 } };
        a.Connections = new[] { new PopulationSnapshot.Connection { Direction = 4, Strength = 137, Cost = 2f, Age = 314f } };
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, s);
        Assert.AreEqual(16, System.BitConverter.ToInt32(stream.ToArray(), 4));
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, s.Seed, s.WorldCreated).Agents[0];
        CollectionAssert.AreEqual(a.Connections, loaded.Connections);
        a.Connections[0].Origin = 5;
        Assert.Throws<InvalidDataException>(() => s.Validate(s.Seed, s.WorldCreated));
    }
}
