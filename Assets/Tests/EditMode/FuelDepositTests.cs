using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;

[Category("Core")]
public class FuelDepositTests
{
    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private ObjectInfo _fuel;
    private ObjectInfo _food;
    private ObjectInfo _unplaceable;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
        _registry = new ColonyRegistry();
        _fuel = MakeInfo(1, "log", true, false);
        _food = MakeInfo(2, "berry", true, true);
        _unplaceable = MakeInfo(3, "rock", false, false);
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        Object.DestroyImmediate(_fuel.InventoryItemInfo);
        Object.DestroyImmediate(_fuel);
        Object.DestroyImmediate(_food.InventoryItemInfo);
        Object.DestroyImmediate(_food);
        Object.DestroyImmediate(_unplaceable);
        TestRules.Release(_rules);
    }

    private static ObjectInfo MakeInfo(ushort id, string name, bool pickable, bool food)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ObjectInfo).GetField("id", flags).SetValue(info, id);
        typeof(ObjectInfo).GetField("isFood", flags).SetValue(info, food);
        if (!pickable) return info;
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        typeof(InventoryItemInfo).GetField("_isPlaceable", flags).SetValue(item, true);
        typeof(InventoryItemInfo).GetField("_id", flags).SetValue(item, name);
        typeof(ObjectInfo).GetField("inventoryItemInfo", flags).SetValue(info, item);
        typeof(ObjectInfo).GetField("instanceType", flags).SetValue(info, InstanceType.Interactable);
        typeof(ObjectInfo).GetField("objectCanBurn", flags).SetValue(info, true);
        return info;
    }

    private static PlayerBody NewBody(ColonyState colony, out MortalityComponent mortality)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        mortality = new MortalityComponent(stats);
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, 0f, 0u, stats, mortality, null, SimulationRules.Active);
        body.SetColony(colony);
        return body;
    }

    private static PlayerItemLedger Stock(ObjectInfo info, int count)
    {
        var ledger = new PlayerItemLedger();
        ledger.Credit(info.InventoryItemInfo, count);
        return ledger;
    }

    [Test]
    public void DepositAndBurnAreOneExternalTransfer()
    {
        typeof(SimulationRules).GetField("fuelBurnPerSecond", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, 1f);
        SimulationRules.Bind(_rules);
        var field = new WarmthField(1f, 64);
        var ledger = new EnergyLedger();
        ledger.Sample(0, 0, 0, 0, 0, 0);
        float input = CreatureCore.DepositFuel(field, ledger, null, float2.zero, 1, in SimulationRules.Frame);
        Assert.Greater(input, 0f);
        Assert.AreEqual(0f, field.Total);
        ledger.StockFuel = field.Reserve;
        ledger.Sample(0, 0, 0, 0, 0, field.Total);
        Assert.AreEqual(0f, ledger.Residual, 1e-5f);
        ledger.Flows.WarmthEmit = field.Burn(1f);
        ledger.StockFuel = field.Reserve;
        ledger.Sample(0, 0, 0, 0, 0, field.Total);
        Assert.AreEqual(0f, ledger.Last.Inflow);
        Assert.AreEqual(0f, ledger.Residual, 1e-5f);
        Assert.AreEqual(0f, ledger.WarmthResidual, 1e-5f);
        var fed = new StatsComponent();
        var cold = new StatsComponent();
        fed.FillComponent(100f, 100f);
        cold.FillComponent(100f, 100f);
        float Spend(StatsComponent stats, WarmthField shelter)
        {
            CreatureCore.StepWarmth(shelter, float2.zero, stats, new MortalityComponent(stats), 1f, 0f, 1f, 1f,
                in SimulationRules.Frame, out _, out float spent, out _, out _, out _, out _, out _);
            return spent;
        }
        Assert.Less(Spend(fed, field), Spend(cold, new WarmthField(1f, 64)));
        Assert.Greater(field.UsefulFuel, 0f);
        Assert.LessOrEqual(field.UsefulFuel, input);
    }

    [Test]
    public void FuelIsLocalFiniteAndSurvivesRestore()
    {
        var field = new WarmthField(1f, 1);
        int a = field.Index(float2.zero);
        field.Store(a, 8f);
        Assert.AreEqual(0f, field.Total);
        Assert.AreEqual(3f, field.Burn(3f));
        Assert.AreEqual(0f, field.Read(field.Index(new float2(100, 100))));
        field.Decay(math.exp(-math.log(2f)));
        Assert.AreEqual(1.5f, field.Read(a), 1e-5f);
        var copy = new WarmthField(1f, 1);
        copy.RestoreFuel(field.CaptureFuel());
        Assert.AreEqual(5f, copy.Burn(10f));
        Assert.AreEqual(0f, copy.Burn(10f));
        Assert.AreEqual(0f, copy.Reserve);
    }

    [Test]
    public void FuelPredicateOfAnInfoAloneIsTheOneTheInstanceCheckBuildsOn()
    {
        var inst = new ObjectInstInfo(default, 1, 3);
        Assert.IsTrue(ObjectSensor.IsFuel(_fuel));
        Assert.IsTrue(ObjectSensor.IsFuel(_fuel, in inst));
        Assert.IsFalse(ObjectSensor.IsFuel(_food));
        Assert.IsFalse(ObjectSensor.IsFuel(_unplaceable));
        Assert.IsFalse(ObjectSensor.IsFuel(null));
        var empty = new ObjectInstInfo(default, 1, 0);
        Assert.IsFalse(ObjectSensor.IsFuel(_fuel, in empty));
    }

    [Test]
    public void PlayerDepositMakesTheSameHeatAndFlowsAsTheAgentFunction()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var agentColony = _registry.Add(new float2(0f, 0f), null, 8);
        var bodyColony = _registry.Add(new float2(5000f, 0f), null, 8);
        float2 agentAt = agentColony.Nest.Position + new float2(1f, 2f);
        float2 bodyAt = bodyColony.Nest.Position + new float2(1f, 2f);

        var agentField = new WarmthField(4f, 64);
        var agentEnergy = new EnergyLedger();
        float agentHeat = CreatureCore.DepositFuel(agentField, agentEnergy, agentColony.Stats, agentAt, 1, in r);

        var bodyField = new WarmthField(4f, 64);
        var bodyEnergy = new EnergyLedger();
        var body = NewBody(bodyColony, out _);
        var stock = Stock(_fuel, 3);
        var result = PlayerFuelDeposit.Try(body, bodyAt, _fuel, stock, bodyField, bodyEnergy, in r, out float bodyHeat);

        Assert.AreEqual(FuelDepositResult.Ok, result);
        Assert.Greater(agentHeat, 0f);
        Assert.AreEqual(agentHeat, bodyHeat);
        Assert.AreEqual(r.ObjectFuelHeatPerUnit, bodyHeat, 1e-5f);
        Assert.AreEqual(agentField.Read(agentField.Index(agentAt)), bodyField.Read(bodyField.Index(bodyAt)));
        Assert.AreEqual(agentField.Total, bodyField.Total);
        Assert.AreEqual(agentEnergy.Flows.FuelHeat, bodyEnergy.Flows.FuelHeat);
        Assert.AreEqual(agentEnergy.Flows.WarmthEmit, bodyEnergy.Flows.WarmthEmit);
        Assert.AreEqual(bodyHeat, bodyEnergy.Flows.FuelHeat);
        Assert.AreEqual(agentColony.Stats.Interactions[(int)ColonyStats.Interaction.ObjectsPlaced], bodyColony.Stats.Interactions[(int)ColonyStats.Interaction.ObjectsPlaced]);
        Assert.AreEqual(agentColony.Stats.Interactions[(int)ColonyStats.Interaction.ObjectDeliveryEnergy], bodyColony.Stats.Interactions[(int)ColonyStats.Interaction.ObjectDeliveryEnergy]);
        Assert.AreEqual(1d, bodyColony.Stats.Interactions[(int)ColonyStats.Interaction.ObjectsPlaced]);
        Assert.AreEqual(2, stock.Count(_fuel.InventoryItemInfo), "one item debited");
    }

    [Test]
    public void TheHeatFollowsTheYieldOfTheThingAndItsFlaw()
    {
        ref readonly var r = ref SimulationRules.Frame;
        typeof(ObjectInfo).GetField("yieldMul", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_fuel, 1.75f);
        var colony = _registry.Add(new float2(0f, 0f), null, 8);
        var weak = new ItemQuality(40, CraftLaw.DefectOf((int)MaterialAxis.Energy, false));
        var stock = Stock(_fuel, 1);
        stock.Credit(_fuel.InventoryItemInfo, 1, weak);
        var field = new WarmthField(4f, 64);

        Assert.AreEqual(FuelDepositResult.Ok, PlayerFuelDeposit.Try(NewBody(colony, out _), colony.Nest.Position, _fuel, stock, field,
            new EnergyLedger(), in r, out float whole));
        Assert.AreEqual(r.ObjectFuelHeatPerUnit * 1.75f, whole, 1e-4f);
        Assert.AreEqual(FuelDepositResult.Ok, PlayerFuelDeposit.Try(NewBody(colony, out _), colony.Nest.Position, _fuel, stock, field,
            new EnergyLedger(), in r, out float flawed, quality: weak));
        Assert.AreEqual(whole * 0.6f, flawed, 1e-4f);
        Assert.AreEqual(0, stock.Count(_fuel.InventoryItemInfo));
    }

    [Test]
    public void HostWithoutALedgerDepositsWithoutAStockCheck()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var colony = _registry.Add(new float2(0f, 0f), null, 8);
        var field = new WarmthField(4f, 64);
        var result = PlayerFuelDeposit.Try(NewBody(colony, out _), colony.Nest.Position, _fuel, null, field, new EnergyLedger(), in r, out float heat);
        Assert.AreEqual(FuelDepositResult.Ok, result);
        Assert.Greater(heat, 0f);
    }

    [Test]
    public void RefusedDepositsChangeNothing()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var civil = _registry.Add(new float2(0f, 0f), null, 8);
        var wild = _registry.Add(new float2(5000f, 0f), null, 8, true);
        float2 home = civil.Nest.Position;
        float2 away = home + new float2(civil.Nest.Radius * 10f, 0f);

        var field = new WarmthField(4f, 64);
        var energy = new EnergyLedger();
        var stock = Stock(_fuel, 2);
        var dead = NewBody(civil, out var deadMortality);
        deadMortality.NoteHarm(DeathCause.Age, 0f);
        dead.Stats.Hp = 0f;

        var cases = new (string name, FuelDepositResult expected, PlayerBody body, float2 at, ObjectInfo info, PlayerItemLedger ledger, WarmthField warmth)[]
        {
            ("no body", FuelDepositResult.Dead, null, home, _fuel, stock, field),
            ("dead", FuelDepositResult.Dead, dead, home, _fuel, stock, field),
            ("no colony", FuelDepositResult.NoColony, NewBody(null, out _), home, _fuel, stock, field),
            ("wild colony", FuelDepositResult.NoColony, NewBody(wild, out _), wild.Nest.Position, _fuel, stock, field),
            ("not at nest", FuelDepositResult.NotAtNest, NewBody(civil, out _), away, _fuel, stock, field),
            ("food", FuelDepositResult.NotFuel, NewBody(civil, out _), home, _food, stock, field),
            ("not placeable", FuelDepositResult.NotFuel, NewBody(civil, out _), home, _unplaceable, stock, field),
            ("unknown item", FuelDepositResult.NotFuel, NewBody(civil, out _), home, null, stock, field),
            ("no field", FuelDepositResult.NotReady, NewBody(civil, out _), home, _fuel, stock, null),
            ("no stock", FuelDepositResult.NoStock, NewBody(civil, out _), home, _fuel, new PlayerItemLedger(), field),
        };

        foreach (var c in cases)
        {
            var result = PlayerFuelDeposit.Try(c.body, c.at, c.info, c.ledger, c.warmth, energy, in r, out float heat);
            Assert.AreEqual(c.expected, result, c.name);
            Assert.AreEqual(0f, heat, c.name);
        }

        Assert.AreEqual(0f, field.Total);
        Assert.AreEqual(0f, energy.Flows.FuelHeat);
        Assert.AreEqual(0f, energy.Flows.WarmthEmit);
        Assert.AreEqual(2, stock.Count(_fuel.InventoryItemInfo));
        Assert.AreEqual(0d, civil.Stats.Interactions[(int)ColonyStats.Interaction.ObjectsPlaced]);
        Assert.AreEqual(0d, civil.Stats.Interactions[(int)ColonyStats.Interaction.ObjectDeliveryEnergy]);
    }

    [Test]
    public void FoodGoesIntoTheNestStorageAndCompletesTheFoodTask()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var colony = _registry.Add(new float2(0f, 0f), null, 8);
        float2 at = colony.Nest.Position;
        var body = NewBody(colony, out _);
        var stock = Stock(_food, 1);
        Assert.IsTrue(body.TryPostTask(TaskKind.BringFood, at, null, 100d, in r));
        float budget = colony.Tasks.At(0).Budget;
        float before = colony.Nest.Storage;

        Assert.AreEqual(FuelDepositResult.NotFuel, PlayerFuelDeposit.TryFood(body, at, _fuel, stock, in r, out _));
        Assert.AreEqual(FuelDepositResult.NotAtNest,
            PlayerFuelDeposit.TryFood(body, at + new float2(colony.Nest.Radius * 10f, 0f), _food, stock, in r, out _));
        Assert.AreEqual(before, colony.Nest.Storage);

        Assert.AreEqual(FuelDepositResult.Ok, PlayerFuelDeposit.TryFood(body, at, _food, stock, in r, out float stored));
        Assert.AreEqual(PlayerEating.Nutrition(_food.FoodKind, in r), stored);
        Assert.AreEqual(before + stored, colony.Nest.Storage, 1e-4f);
        Assert.AreEqual(0, stock.Count(_food.InventoryItemInfo));
        Assert.Less(colony.Tasks.At(0).Budget, budget);

        Assert.AreEqual(FuelDepositResult.NoStock, PlayerFuelDeposit.TryFood(body, at, _food, stock, in r, out _));
        Assert.AreEqual(before + stored, colony.Nest.Storage, 1e-4f);
    }

    [Test]
    public void RockBecomesBlocksOfTheNestAndIsNoFuel()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var rock = MakeInfo(4, "chunk", true, false);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ObjectInfo).GetField("objectCanBurn", flags).SetValue(rock, false);
        typeof(ObjectInfo).GetField("stoneSize", flags).SetValue(rock, r.StoneGatherMaxSize);
        try
        {
            var colony = _registry.Add(new float2(0f, 0f), null, 8);
            var body = NewBody(colony, out _);
            var stock = Stock(rock, 1);
            Assert.AreEqual(FuelDepositResult.Ok, PlayerFuelDeposit.TryStone(body, colony.Nest.Position, rock, stock, _rules, in r, out float blocks));
            Assert.AreEqual(_rules.StoneBlocks(r.StoneGatherMaxSize), blocks);
            Assert.AreEqual(blocks, colony.Nest.Stone);
            Assert.AreEqual(0, stock.Count(rock.InventoryItemInfo));
            Assert.AreEqual(FuelDepositResult.NoStock, PlayerFuelDeposit.TryStone(body, colony.Nest.Position, rock, stock, _rules, in r, out _));
            Assert.AreEqual(FuelDepositResult.NotFuel, PlayerFuelDeposit.TryStone(body, colony.Nest.Position, _fuel, stock, _rules, in r, out _));
        }
        finally
        {
            Object.DestroyImmediate(rock.InventoryItemInfo);
            Object.DestroyImmediate(rock);
        }
    }

    [Test]
    [Category("Performance")]
    public void DepositAllocatesNothing()
    {
        var colony = _registry.Add(new float2(0f, 0f), null, 8);
        var field = new WarmthField(4f, 64);
        var energy = new EnergyLedger();
        var body = NewBody(colony, out _);
        float2 at = colony.Nest.Position;
        AllocationAssert.Zero(() =>
        {
            PlayerFuelDeposit.Try(body, at, _fuel, null, field, energy, in SimulationRules.Frame, out _);
            PlayerFuelDeposit.Try(body, at + new float2(1000f, 0f), _fuel, null, field, energy, in SimulationRules.Frame, out _);
        }, 64, "PlayerFuelDeposit.Try");
    }
}
