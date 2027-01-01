using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class BuildingSiteTests : BuildingWorldFixture
{
    [SetUp]
    public void SetUp() => Build();

    [TearDown]
    public void TearDown() => Release();

    private BuildingWorks.Outcome Work(BuildSite site, StatsComponent body, EnergyLedger ledger, int stock, double now)
        => BuildingWorks.Work(site, body, ledger, Colony.Stats, new Stock(stock), Map, Registry, Self, 20f, in SimulationRules.Frame, now, out _);

    private int BuildAll(BuildSite site, StatsComponent body, EnergyLedger ledger, double now)
    {
        int placed = 0;
        for (int i = 0; i < 200 && site.Missing > 0; i++)
            if (Work(site, body, ledger, 100, now) == BuildingWorks.Outcome.Placed) placed++;
        return placed;
    }

    [Test]
    public void FarConstructionKeepsFractionsAndExcludesTimeInActiveRange()
    {
        SetRule("farColonyTickInterval", 5f);
        SetRule("farColonySiteBuildRate", 0.1f);
        var site = StartFlat(WalledGenes());
        Colony.Count((int)Caste.Worker, 1);
        Colony.Nest.Storage = 1000;
        Colony.Nest.Stone = 2;
        Colony.Fuel = 1000f;
        ColonyApproximator.UpdateRange(Colony, true, 10d, Rules, null);
        ColonyApproximator.UpdateRange(Colony, true, 15d, Rules, null);
        Assert.AreEqual(0, site.Standing);
        ColonyApproximator.UpdateRange(Colony, true, 20d, Rules, null);
        Assert.AreEqual(1, site.Standing);
        ColonyApproximator.UpdateRange(Colony, true, 25d, Rules, null);
        Assert.AreEqual(20d, site.RepairedAt(0));
        ColonyApproximator.UpdateRange(Colony, false, 27d, Rules, null);
        Assert.AreEqual(27d, site.RepairedAt(0));
        ColonyApproximator.UpdateRange(Colony, true, 1000d, Rules, null);
        Assert.AreEqual(1, site.Standing);
        ColonyApproximator.UpdateRange(Colony, false, 1003d, Rules, null);
        Assert.Zero(Colony.Nest.Stone);
        Assert.AreEqual(2, site.Standing);
    }

    [Test]
    public void MissingCellSearchReturnsToEarlierGapsAndSurvivesRemoval()
    {
        var site = StartFlat(WalledGenes());
        Assert.Greater(site.Plan.CellCount, 3);
        site.MarkStanding(0, 1d);
        site.MarkStanding(1, 1d);
        Assert.IsTrue(site.TryNextMissing(out var index));
        Assert.AreEqual(2, index);
        site.MarkGone(0);
        Assert.IsTrue(site.TryNextMissing(out index));
        Assert.AreEqual(0, index);
        site.MarkStanding(0, 2d);
        Assert.IsTrue(site.TryNextMissing(out index));
        Assert.AreEqual(2, index);
        site.Drop(1);
        Assert.IsTrue(site.TryNextMissing(out index));
        Assert.AreEqual(1, index);
    }

    [Test]
    public void MaterializationWaitsForStreamingAndPlacesEachCellOnce()
    {
        var site = StartFlat(WalledGenes());
        site.MarkStanding(0, 1d);
        long key = MapGenerator.WorldToChunk(site.CellPos(0));
        Assert.IsTrue(Map.TestChunks.TryRemove(key, out var chunk));
        try
        {
            Assert.AreEqual(0, ColonyDevelopment.MaterializeSites(Colony, Map, Registry, 2d));
            Assert.IsFalse(Map.HasChunk(key));
            Assert.IsTrue(Colony.PendingSites);
            Assert.AreEqual(Map.ChunkSetVersion, Colony.WaitingForChunkVersion);
        }
        finally
        {
            Map.TestChunks[key] = chunk;
            Map.NotifyTestChunksChanged();
        }
        Assert.AreNotEqual(Map.ChunkSetVersion, Colony.WaitingForChunkVersion);
        Assert.AreEqual(1, ColonyDevelopment.MaterializeSites(Colony, Map, Registry, 3d));
        Assert.IsFalse(Colony.PendingSites);
        Assert.IsNull(Colony.WaitingForChunkVersion);
        Assert.IsTrue(Stands(site, 0));
        Assert.AreEqual(0, ColonyDevelopment.MaterializeSites(Colony, Map, Registry, 4d));
    }

    [Test]
    public void ACellCostsMaterialEnergyAndBooksTheFlow()
    {
        var site = StartFlat(WalledGenes());
        var body = Body(100f);
        var ledger = new EnergyLedger();
        float cost = SimulationRules.Frame.BuildingEnergyPerCell;

        Assert.AreEqual(BuildingWorks.Outcome.NoMaterial, Work(site, body, ledger, 0, 1d));
        Assert.AreEqual(BuildingWorks.Outcome.Placed, Work(site, body, ledger, 1, 1d));
        Assert.AreEqual(100f - cost, body.En, 1e-4f);
        Assert.AreEqual(cost, ledger.Flows.Build, 1e-4f);
        Assert.AreEqual(1, Colony.Stats.CellsPlaced);
        Assert.AreEqual(1, site.Standing);
        Assert.IsTrue(Stands(site, 0));

        Assert.AreEqual(BuildingWorks.Outcome.NoEnergy, Work(site, Body(cost * 0.5f), ledger, 1, 1d));
        Assert.AreEqual(cost, ledger.Flows.Build, 1e-4f);
    }

    [Test]
    public void ASiteIsBuiltCellByCellAndKeepsItsOrder()
    {
        var site = StartFlat(WalledGenes());
        int cells = site.Plan.CellCount;
        Assert.AreEqual(cells, BuildAll(site, Body(1000f), new EnergyLedger(), 1d));
        Assert.AreEqual(0, site.Missing);
        for (int i = 0; i < cells; i++) Assert.IsTrue(Stands(site, i), $"cell {i}");
        Assert.AreEqual(BuildingWorks.Outcome.NoSite, Work(site, Body(1000f), new EnergyLedger(), 1, 1d));
    }

    [Test]
    public void ABoardHoldsOnlyTheConfiguredNumberOfSites()
    {
        SetRule("buildSitesPerColony", 1);
        StartFlat(WalledGenes());
        Assert.IsFalse(Colony.Sites.TryAcquire(SimulationRules.Frame.BuildSitesPerColony, out _));
    }

    [Test]
    public void AnUnmaintainedSiteLosesItsCellsInFiniteTime()
    {
        var site = StartFlat(WalledGenes());
        int cells = site.Plan.CellCount;
        BuildAll(site, Body(1000f), new EnergyLedger(), 0d);
        ref readonly var r = ref SimulationRules.Frame;

        Assert.AreEqual(0, BuildingUpkeep.Sweep(Colonies, Map, r.BuildingDecaySeconds * 0.5, in r));
        Assert.AreEqual(cells, site.Standing);

        double now = r.BuildingDecaySeconds + 1d;
        for (int i = 0; i < cells && site.Active; i++) BuildingUpkeep.Sweep(Colonies, Map, now, in r);
        Assert.AreEqual(cells, Colony.Stats.CellsDecayed);
        Assert.IsFalse(site.Active);
        Assert.AreEqual(0, Colony.Sites.Living);
    }

    [Test]
    public void AMaintainedSiteKeepsItsCells()
    {
        var site = StartFlat(WalledGenes());
        int cells = site.Plan.CellCount;
        var body = Body(1000f);
        var ledger = new EnergyLedger();
        BuildAll(site, body, ledger, 0d);
        ref readonly var r = ref SimulationRules.Frame;

        for (int step = 1; step <= 6; step++)
        {
            double now = step * r.BuildingDecaySeconds * 0.4;
            for (int i = 0; i < cells * 2 && site.NeedsWork(now, BuildingWorks.StaleAfter(in r)); i++)
                Assert.AreEqual(BuildingWorks.Outcome.Repaired, Work(site, body, ledger, 0, now));
            BuildingUpkeep.Sweep(Colonies, Map, now, in r);
        }

        Assert.AreEqual(0, Colony.Stats.CellsDecayed);
        Assert.AreEqual(cells, site.Standing);
        for (int i = 0; i < cells; i++) Assert.IsTrue(Stands(site, i), $"cell {i}");
    }

    [Test]
    public void MendingCostsEnergyButNoMaterial()
    {
        var site = StartFlat(WalledGenes());
        var body = Body(1000f);
        var ledger = new EnergyLedger();
        BuildAll(site, body, ledger, 0d);
        float before = ledger.Flows.Build;
        double late = SimulationRules.Frame.BuildingDecaySeconds * 0.6;
        Assert.AreEqual(BuildingWorks.Outcome.Repaired, Work(site, body, ledger, 0, late));
        Assert.AreEqual(before + SimulationRules.Frame.BuildingEnergyPerCell, ledger.Flows.Build, 1e-4f);
    }

    [Test]
    public void TakingACellOfAnotherColonyIsARaid()
    {
        var site = StartFlat(WalledGenes());
        BuildAll(site, Body(1000f), new EnergyLedger(), 0d);
        var other = Colonies.Add(new float2(300f, 300f), null, 4);
        ref readonly var r = ref SimulationRules.Frame;
        long pos = site.CellPos(0);
        int level = site.Plan.CellAt(0).Level;

        BuildingWorks.NoteTaken(Colonies, pos, level, other.ColonyId, in r);
        Assert.AreEqual(1, Colony.Stats.CellsTaken);
        Assert.IsFalse(site.IsStanding(0));
        Assert.AreEqual(0, other.Stats.CellsTaken);
    }

    [Test]
    public void TakingACellOfYourOwnColonyIsNoRaid()
    {
        var site = StartFlat(WalledGenes());
        BuildAll(site, Body(1000f), new EnergyLedger(), 0d);
        ref readonly var r = ref SimulationRules.Frame;

        BuildingWorks.NoteTaken(Colonies, site.CellPos(0), site.Plan.CellAt(0).Level, Colony.ColonyId, in r);
        Assert.AreEqual(0, Colony.Stats.CellsTaken);
        Assert.IsFalse(site.IsStanding(0));
        BuildingWorks.NoteTaken(Colonies, site.CellPos(0), site.Plan.CellAt(0).Level, ColonyState.PhenotypeId(null), in r);
        Assert.AreEqual(0, Colony.Stats.CellsTaken);
    }

    [Test]
    public void AgentAndPlayerGetTheSameResultFromTheSameBuildRequest()
    {
        var genes = WalledGenes();
        var agentStats = Body(100f);
        var agentLedger = new EnergyLedger();
        ref readonly var r = ref SimulationRules.Frame;

        var site = StartFlat(in genes, 3u);
        var agent = BuildingWorks.Work(site, agentStats, agentLedger, Colony.Stats, new Stock(5), Map, Registry, Self, 20f, in r, 1d, out int agentObject);
        long first = site.CellPos(0);
        Assert.IsTrue(WorldEdits.Remove(Map, first, site.Plan.CellAt(0).Level, Material, true));
        site.MarkGone(0);

        var playerStats = Body(100f);
        var body = new PlayerBody();
        var mortality = new MortalityComponent(playerStats);
        body.Configure(in genes, 0f, 0u, playerStats, mortality, null, SimulationRules.Active);
        body.SetColony(Colony);
        var budget = new RateBudget();
        var playerLedger = new EnergyLedger();
        var player = PlayerBuilding.Try(ref budget, 0d, 10f, 10f, body, null, new Stock(5), Map, Registry, playerLedger, Self, 20f, in r);

        Assert.AreEqual(BuildingWorks.Outcome.Placed, agent);
        Assert.AreEqual(PlayerBuildResult.Placed, player);
        Assert.AreEqual(agentObject, Material);
        Assert.AreEqual(agentStats.En, playerStats.En, 1e-4f);
        Assert.AreEqual(agentLedger.Flows.Build, playerLedger.Flows.Build, 1e-4f);
        Assert.IsTrue(Stands(site, 0));
    }

    [Test]
    public void ThePlayerStartsASiteFromItsOwnGenes()
    {
        var genes = WalledGenes(0f, 3f);
        var stats = Body(100f);
        var body = new PlayerBody();
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        body.SetColony(Colony);
        var budget = new RateBudget();
        ref readonly var r = ref SimulationRules.Frame;

        var none = PlayerBuilding.Try(ref budget, 0d, 10f, 10f, body, null, new Stock(0), Map, Registry, new EnergyLedger(), Self, 20f, in r);
        Assert.AreEqual(PlayerBuildResult.NoMaterial, none);
        Assert.AreEqual(0, Colony.Sites.Active);
    }

    [Test]
    public void ARateBudgetStopsARepeatedRequest()
    {
        var genes = WalledGenes();
        var stats = Body(100f);
        var body = new PlayerBody();
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        body.SetColony(Colony);
        var budget = new RateBudget();
        ref readonly var r = ref SimulationRules.Frame;
        var first = PlayerBuilding.Try(ref budget, 0d, 1f, 1f, body, null, new Stock(0), Map, Registry, new EnergyLedger(), Self, 20f, in r);
        var second = PlayerBuilding.Try(ref budget, 0d, 1f, 1f, body, null, new Stock(0), Map, Registry, new EnergyLedger(), Self, 20f, in r);
        var third = PlayerBuilding.Try(ref budget, 0d, 1f, 1f, body, null, new Stock(0), Map, Registry, new EnergyLedger(), Self, 20f, in r);
        Assert.AreNotEqual(PlayerBuildResult.Rate, first);
        Assert.AreNotEqual(PlayerBuildResult.Rate, second);
        Assert.AreEqual(PlayerBuildResult.Rate, third);
    }

    [Test]
    public void SitesRoundTripThroughACheckpoint()
    {
        var site = StartFlat(WalledGenes());
        BuildAll(site, Body(1000f), new EnergyLedger(), 100d);
        site.MarkGone(1);
        double now = 400d;

        var snapshot = new PopulationSnapshot
        {
            Seed = 22, WorldCreated = 33, Captured = 44, LastEntityId = 1, LastColonyId = 1,
            Colonies = new[] { new PopulationSnapshot.Colony { Id = Colony.ColonyId, X = 20, Z = 20, LearningRate = 0.1f, GradientNorm = 2, Entropy = 0.2f } },
            Agents = System.Array.Empty<PopulationSnapshot.Agent>(),
        };
        Colony.Sites.Capture(now, out snapshot.Colonies[0].Sites);
        Assert.AreEqual(1, snapshot.Colonies[0].Sites.Length);

        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, snapshot);
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, snapshot.Seed, snapshot.WorldCreated);
        var saved = loaded.Colonies[0].Sites;
        Assert.AreEqual(1, saved.Length);

        var restored = new BuildSiteBoard();
        var limits = BuildingLimits.From(in SimulationRules.Frame);
        restored.Restore(saved, in limits, now);
        var back = restored.Slots[0];
        Assert.IsTrue(back.Active);
        Assert.AreEqual(site.Anchor, back.Anchor);
        Assert.AreEqual(site.Plan.CellCount, back.Plan.CellCount);
        Assert.AreEqual(site.Standing, back.Standing);
        for (int i = 0; i < site.Plan.CellCount; i++)
        {
            Assert.AreEqual(site.IsStanding(i), back.IsStanding(i), $"cell {i}");
            Assert.AreEqual(site.Plan.CellAt(i).Offset, back.Plan.CellAt(i).Offset);
            Assert.AreEqual(site.Plan.CellAt(i).Level, back.Plan.CellAt(i).Level);
            Assert.AreEqual(site.Plan.CellAt(i).ObjectId, back.Plan.CellAt(i).ObjectId);
            if (site.IsStanding(i)) Assert.AreEqual(400d - site.RepairedAt(i), 400d - back.RepairedAt(i), 1e-3);
        }
        Assert.AreEqual(site.Plan.Ring, back.Plan.Ring);
        Assert.AreEqual(site.Plan.Walls, back.Plan.Walls);
    }
}
