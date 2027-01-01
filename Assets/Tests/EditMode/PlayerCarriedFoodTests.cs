using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class PlayerCarriedFoodTests : BuildingWorldFixture
{
    private const ushort MeatId = 54;
    private const string MeatItemId = "Meat";
    private const ulong TestStrain = 42UL;
    private const ulong TestLineage = 7UL;

    private ObjectInfo _meat;
    private InventoryItemInfo _meatItem;
    private ChunkFoodIndex _food;
    private EnergyLedger _energy;
    private PlayerCarriedFood _carried;
    private DigestionComponent _digestion;
    private InfectionService _infection;
    private LogType _previousFilter;

    [SetUp]
    public void SetUp()
    {
        _previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Error;
        SimulationClock.Reset();
        Build();

        if (Map.TestChunks.TryGetValue(Position2Int.Pack(0, 0), out ChunkData chunk))
            for (int i = 0; i < chunk.HeightRaw.Length; i++) chunk.HeightRaw[i] = 10f;

        _meat = BlueprintFixtures.MakeObject(MeatId, buildGrid: false);
        _meatItem = _meat.InventoryItemInfo;
        _meatItem.ConfigureForTests(MeatItemId, stack: 4, placeable: true);
        _meat.ConfigureFoodForTests(FoodKind.Meat, edible: true);
        Registry.objectInfos.Add(_meat);
        Registry.Rebuild();

        _food = new ChunkFoodIndex(Map, Registry);
        _energy = new EnergyLedger();
        _carried = new PlayerCarriedFood();
        _digestion = new DigestionComponent();
        _digestion.Configure(1000f);
        _infection = new InfectionService(12345u);
    }

    [TearDown]
    public void TearDown()
    {
        _carried.DiscardAll(Self, _food, _energy, false);
        _infection?.Dispose();
        Debug.unityLogger.filterLogType = _previousFilter;
        ChunkData.SetFoodTable(null);
        BlueprintFixtures.Destroy(_meat);
        Release();
    }

    private PlayerBody NewBody(out VirologyComponent virology)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var genes = GeneticParameters.Neutral;
        genes.SatedFill = 0.9f;
        virology = CreatureCore.CreateVirology(in genes, null, SimulationRules.Active);
        var body = new PlayerBody();
        body.Configure(in genes, SimulationRules.Frame.JuvenileTime, 0u, stats, new MortalityComponent(stats), virology, SimulationRules.Active);
        body.SetColony(Colony);
        return body;
    }

    private void Sample()
    {
        _food.SumEnergy(out float food, out float corpses, out float soil);
        _energy.Sample(0f, Colony.Nest.Storage, food, corpses, soil, 0f);
    }

    private static ViralPayload MakePayload()
    {
        var payload = new ViralPayload
        {
            Codons = ViralPayloadPool.Rent(),
            Count = 4,
            StrainId = TestStrain,
            LineageId = TestLineage,
        };
        payload.Codons[0] = 1;
        payload.Codons[1] = 2;
        payload.Codons[2] = 3;
        payload.Codons[3] = 4;
        return payload;
    }

    private long SpawnInfectedMeat(float2 at, float energy)
    {
        ViralPayload payload = MakePayload();
        Assert.IsTrue(_food.TryAddCorpse(at, energy, ref payload, true));
        return _food.LastCorpseCell;
    }

    [Test]
    public void PickupCarrySpoilAndDropConserveLedgerAndPreservePayload()
    {
        float2 spawnAt = new(21f, 21f);
        float2 dropAt = new(25f, 21f);
        long dropBuildCell = Position2Int.Pack(25, 21);
        float startEnergy = math.max(20f, SimulationRules.Frame.CorpseMinEnergy * 4f);
        long cell = SpawnInfectedMeat(spawnAt, startEnergy);
        Sample();

        // Pickup transfers state into PlayerCarriedFood and removes corpse energy from ground.
        Assert.IsTrue(_food.TryLiftThing(cell, out FoodThing lifted));
        Assert.AreEqual(startEnergy, lifted.Energy, 1e-4f);
        Assert.IsTrue(lifted.Infected);
        Assert.AreEqual(TestStrain, lifted.Payload.StrainId);
        long buildCell = ChunkFoodIndex.AnchorOf(cell);
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPickUp(Map, Registry, spawnAt, 4f, buildCell, 0, true, false, out int prefab, out _));
        Assert.AreEqual(MeatId, prefab);
        _food.RefreshCell(cell);
        _carried.Push(MeatItemId, ref lifted, FoodKind.Meat, SimulationClock.TimeD, _energy);
        Sample();
        Assert.AreEqual(0f, _energy.Residual, 1e-3f, "pickup residual");
        Assert.AreEqual(0f, _energy.SoilResidual, 1e-3f, "pickup soil residual");
        Assert.AreEqual(0f, _energy.StockCorpses, 1e-4f);

        // Advance time so meat partially spoils while carried.
        float dt = SimulationRules.Frame.CorpseSpoilTau * 0.25f;
        SimulationClock.Advance(dt);
        float expectedEnergy = startEnergy * math.exp(-dt / math.max(SimulationRules.Frame.CorpseSpoilTau, 1e-3f));

        Assert.IsTrue(_carried.TryPop(MeatItemId, SimulationClock.TimeD, dropAt, _food, _energy, in SimulationRules.Frame, out PlayerCarriedFood.Entry entry));
        Assert.AreEqual(expectedEnergy, entry.Thing.Energy, 1e-3f);
        Assert.IsTrue(entry.Thing.Infected);
        Assert.AreEqual(TestStrain, entry.Thing.Payload.StrainId);

        // Drop settles remaining energy and exact viral payload back onto the ground.
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(Map, Registry, dropAt, 4f, dropBuildCell, 0, MeatId, 1, 1, false, out _));
        float settledEnergy = entry.Thing.Energy;
        long dropFoodCell = ChunkFoodIndex.CellOf(25, 21);
        Assert.IsTrue(_food.SettleThing(dropFoodCell, ref entry.Thing));
        _energy.Flows.GutRelease += settledEnergy;
        Sample();
        Assert.AreEqual(0f, _energy.Residual, 1e-3f, "drop residual");
        Assert.AreEqual(0f, _energy.SoilResidual, 1e-3f, "drop soil residual");
        Assert.AreEqual(expectedEnergy, _energy.StockCorpses, 1e-3f);
        Assert.Greater(_energy.StockSoil, 0f, "spoiled meat returned humus to soil");

        // Re-lifting confirms the viral payload survived round-trip.
        Assert.IsTrue(_food.TryLiftThing(dropFoodCell, out FoodThing after));
        Assert.IsTrue(after.Infected);
        Assert.AreEqual(TestStrain, after.Payload.StrainId);
        Assert.AreEqual(TestLineage, after.Payload.LineageId);
        Assert.AreEqual(4, after.Payload.Count);
        Assert.AreEqual(1, after.Payload.Codons[0]);
        Assert.AreEqual(4, after.Payload.Codons[3]);
        ChunkFoodIndex.DiscardThing(_food, ref after);
    }

    [Test]
    public void EatingCarriedMeatConservesLedgerAndTransfersInfection()
    {
        float2 spawnAt = new(21f, 21f);
        float startEnergy = math.max(15f, SimulationRules.Frame.CorpseMinEnergy * 3f);
        long cell = SpawnInfectedMeat(spawnAt, startEnergy);
        Sample();

        Assert.IsTrue(_food.TryLiftThing(cell, out FoodThing lifted));
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPickUp(Map, Registry, spawnAt, 4f, ChunkFoodIndex.AnchorOf(cell), 0, true, false, out _, out _));
        _food.RefreshCell(cell);
        _carried.Push(MeatItemId, ref lifted, FoodKind.Meat, SimulationClock.TimeD, _energy);
        Sample();

        var ledger = new PlayerItemLedger();
        ledger.Credit(_meatItem, 1);
        PlayerBody body = NewBody(out VirologyComponent virology);

        try
        {
            EatResult result = PlayerEating.TryCarried(body, _digestion, _meat, ledger, _carried, spawnAt, _food, _energy, _infection,
                in SimulationRules.Frame, out float taken, out _);
            Sample();

            Assert.AreEqual(EatResult.Ok, result);
            Assert.Greater(taken, 0f);
            Assert.AreEqual(0, ledger.Count(_meatItem));
            Assert.AreEqual(0, _carried.Count);
            Assert.AreEqual(0f, _energy.Residual, 1e-3f, "eat residual");
            Assert.AreEqual(0f, _energy.SoilResidual, 1e-3f, "eat soil residual");
            Assert.Greater(virology.SegmentCount, 0, "viral payload transferred on eating carried meat");
        }
        finally
        {
            virology.Dispose();
        }
    }

    [Test]
    public void TotalSpoilageWhileCarriedReturnsEnergyToSoilAndClosesLedger()
    {
        float2 spawnAt = new(21f, 21f);
        float startEnergy = math.max(10f, SimulationRules.Frame.CorpseMinEnergy * 2f);
        long cell = SpawnInfectedMeat(spawnAt, startEnergy);
        Sample();

        Assert.IsTrue(_food.TryLiftThing(cell, out FoodThing lifted));
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPickUp(Map, Registry, spawnAt, 4f, ChunkFoodIndex.AnchorOf(cell), 0, true, false, out _, out _));
        _food.RefreshCell(cell);
        _carried.Push(MeatItemId, ref lifted, FoodKind.Meat, SimulationClock.TimeD, _energy);
        Sample();

        SimulationClock.Advance(SimulationRules.Frame.CorpseSpoilTau * 20f);
        var lost = new System.Collections.Generic.List<string>();
        Assert.AreEqual(1, _carried.TickSpoilage(SimulationClock.TimeD, spawnAt, _food, _energy, in SimulationRules.Frame, lost));
        Sample();

        Assert.AreEqual(1, lost.Count);
        Assert.AreEqual(MeatItemId, lost[0]);
        Assert.AreEqual(0, _carried.Count);
        Assert.AreEqual(0f, _energy.Residual, 1e-3f, "spoil residual");
        Assert.AreEqual(0f, _energy.SoilResidual, 1e-3f, "spoil soil residual");
        Assert.AreEqual(startEnergy * SimulationRules.Frame.SoilReturnFraction, _energy.StockSoil, 1e-3f);
    }

    [Test]
    public void FullStomachUnpopsCarriedMeatWithoutLosingEnergyOrPayload()
    {
        float2 spawnAt = new(21f, 21f);
        float startEnergy = math.max(15f, SimulationRules.Frame.CorpseMinEnergy * 3f);
        long cell = SpawnInfectedMeat(spawnAt, startEnergy);
        Sample();

        Assert.IsTrue(_food.TryLiftThing(cell, out FoodThing lifted));
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPickUp(Map, Registry, spawnAt, 4f, ChunkFoodIndex.AnchorOf(cell), 0, true, false, out _, out _));
        _food.RefreshCell(cell);
        _carried.Push(MeatItemId, ref lifted, FoodKind.Meat, SimulationClock.TimeD, _energy);
        _digestion.Ingest(990f);

        var ledger = new PlayerItemLedger();
        ledger.Credit(_meatItem, 1);
        PlayerBody body = NewBody(out VirologyComponent virology);

        try
        {
            EatResult result = PlayerEating.TryCarried(body, _digestion, _meat, ledger, _carried, spawnAt, _food, _energy, _infection,
                in SimulationRules.Frame, out float taken, out _);

            Assert.AreEqual(EatResult.Full, result);
            Assert.AreEqual(0f, taken);
            Assert.AreEqual(1, ledger.Count(_meatItem));
            Assert.AreEqual(1, _carried.CountOf(MeatItemId));
            Assert.IsTrue(_carried.TryPeek(MeatItemId, out PlayerCarriedFood.Entry kept));
            Assert.IsTrue(kept.Thing.Infected);
            Assert.AreEqual(TestStrain, kept.Thing.Payload.StrainId);
        }
        finally
        {
            virology.Dispose();
        }
    }

    [Test]
    public void StoringCarriedMeatInNestUsesActualEnergyAndClosesLedger()
    {
        float2 spawnAt = new(21f, 21f);
        float startEnergy = math.max(18f, SimulationRules.Frame.CorpseMinEnergy * 3f);
        long cell = SpawnInfectedMeat(spawnAt, startEnergy);
        Sample();

        Assert.IsTrue(_food.TryLiftThing(cell, out FoodThing lifted));
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPickUp(Map, Registry, spawnAt, 4f, ChunkFoodIndex.AnchorOf(cell), 0, true, false, out _, out _));
        _food.RefreshCell(cell);
        _carried.Push(MeatItemId, ref lifted, FoodKind.Meat, SimulationClock.TimeD, _energy);
        Sample();

        var ledger = new PlayerItemLedger();
        ledger.Credit(_meatItem, 1);
        PlayerBody body = NewBody(out VirologyComponent virology);
        float beforeNest = Colony.Nest.Storage;

        try
        {
            FuelDepositResult result = PlayerFuelDeposit.TryCarriedFood(body, Colony.Nest.Position, _meat, ledger, _carried, _food, _energy,
                in SimulationRules.Frame, out float stored);
            Sample();

            Assert.AreEqual(FuelDepositResult.Ok, result);
            Assert.AreEqual(startEnergy, stored, 1e-4f);
            Assert.AreEqual(beforeNest + startEnergy, Colony.Nest.Storage, 1e-4f);
            Assert.AreEqual(0, _carried.Count);
            Assert.AreEqual(0, ledger.Count(_meatItem));
            Assert.AreEqual(0f, _energy.Residual, 1e-3f, "store residual");
        }
        finally
        {
            virology.Dispose();
        }
    }

    [Test]
    public void PickupStackClampsCorpseAmountToOne()
    {
        Assert.AreEqual(_meatItem, _meat.PickupStack(3, 1f, false, out int max));
        Assert.AreEqual(1, max);
    }
}
