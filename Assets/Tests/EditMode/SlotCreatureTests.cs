using System;
using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;
using Random = Unity.Mathematics.Random;

// Creatures at a slot machine: bare hands put a coin in by the verb Put, and the money and the reward follow the law a player spins by.
[Category("Core")]
public class SlotCreatureTests : BuildingWorldFixture
{
    private const int Machine = 60, Rock = 61;
    private const int Gambler = 7;
    private const long Wallet = 100, Bank = 100_000;

    private sealed class StandingMotor : IEntityMotor
    {
        public Vector3 At;
        public Vector3 Position() => At;
        public void BindSlot(int slot) { }
        public void BeginMove(Vector3 target, float speed, float energyCostPerSec, double deadline) { }
        public void BeginMove(Vector3 target, Vector3 control, float speed, float energyCostPerSec, double deadline) { }
        public bool IsMoving => false;
        public MoveResult LastMove => default;
        public float DrainEnergy() => 0;
        public void Stop() { }
    }

    private static readonly float2 Here = new(21f, 21f);
    private readonly byte[] _grids = new byte[SlotLaw.MaxGrids * SlotLaw.Cells];
    private ObjectInfo _machine, _rock;
    private ChunkFoodIndex _food;
    private WorldEconomy _economy;
    private LogType _previousFilter;

    [SetUp]
    public void SetUp()
    {
        _previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Error;
        SimulationClock.Reset();
        Build();
        SetRule("economyEnabled", true);
        SetRule("casinoEnabled", true);
        _machine = Add(Machine, "isSlotMachine", true);
        _rock = Add(Rock, "stoneSize", 1f);
        Registry.Rebuild();
        _food = new ChunkFoodIndex(Map, Registry);
        _economy = new WorldEconomy(Colonies, Rules);
        _economy.Accounts.Mint(MoneyAccounts.Vault, Bank);
        Lay(Machine, 20, 20);
    }

    [TearDown]
    public void TearDown()
    {
        Debug.unityLogger.filterLogType = _previousFilter;
        ChunkData.SetFoodTable(null);
        Release();
        BlueprintFixtures.Destroy(_machine);
        BlueprintFixtures.Destroy(_rock);
        SimulationClock.Reset();
    }

    private ObjectInfo Add(ushort id, string field, object value)
    {
        ObjectInfo info = BlueprintFixtures.MakeObject(id, buildGrid: false);
        typeof(ObjectInfo).GetField(field, Private).SetValue(info, value);
        Registry.objectInfos.Add(info);
        return info;
    }

    private void Lay(int id, int x, int z)
        => Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(Map, Registry, new float2(x, z), 1f, Position2Int.Pack(x, z), 0, id, 1, 1, false, out _));

    private void Clear(int x, int z)
        => Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPickUp(Map, Registry, new float2(x, z), 1f, Position2Int.Pack(x, z), 0, true, false, out _, out _));

    private static void Set(EntityModel agent, string field, object value) => typeof(EntityModel).GetField(field, Private).SetValue(agent, value);
    private static void SetProperty(EntityModel agent, string name, object value) => typeof(EntityModel).GetProperty(name).SetValue(agent, value);

    private long Balance(int account) => _economy.Accounts.BalanceOf(account);

    private EntityModel Creature(long money = Wallet)
    {
        var agent = new EntityModel();
        SetProperty(agent, "Motor", new StandingMotor { At = new Vector3(Here.x, 0f, Here.y) });
        SetProperty(agent, "EntityId", Gambler);
        SetProperty(agent, "Colony", Colony);
        Set(agent, "_map", Map);
        Set(agent, "_objectRegistry", Registry);
        Set(agent, "_foodIndex", _food);
        Set(agent, "_economy", _economy);
        if (money > 0) _economy.Accounts.Mint(Gambler, money);
        Look(agent);
        return agent;
    }

    private static void Look(EntityModel agent)
        => typeof(EntityModel).GetMethod("ScanObject", Private).Invoke(agent, new object[] { agent.Position2D, SimulationRules.Frame });

    private static void MoveBody(EntityModel agent, float2 at) => ((StandingMotor)agent.Motor).At = new Vector3(at.x, 0f, at.y);

    private static void Face(EntityModel agent, float2 dir)
        => typeof(EntityModel).GetMethod("SetDirection", Private).Invoke(agent, new object[] { DirectionKind.Frontier, dir, 1f });

    private static readonly BrainDecision PutHere = new((int)EntityAction.Put, 0, 0, SharedHierarchicalBrain.Goal.Forage, 0f, 1f, float2.zero,
        plan: PlanKind.Handle, direction: (byte)DirectionKind.Frontier);

    private void AssertNothingMoved(long money = Wallet)
    {
        Assert.AreEqual(money, Balance(Gambler));
        Assert.AreEqual(0, Colony.Stats.SlotSpins);
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));
    }

    // A roll whose spin wins, or one that wins nothing.
    private Random Roll(bool wins)
    {
        SlotSet set = Rules.Slot;
        for (uint seed = 1; seed < 10_000; seed++)
        {
            Random rng = new(seed), probe = rng;
            if (SlotLaw.Play(SlotLaw.MinLines, SlotLaw.MinCoins, in set, ref probe, _grids, out _) > 0 == wins) return rng;
        }
        Assert.Fail("no such roll");
        return default;
    }

    [Test]
    public void BareHandsPutOneCoinInAndWorkTheTimeOfASpin()
    {
        EntityModel agent = Creature();
        Assert.IsTrue(agent.CanSpin);
        Assert.IsTrue(agent.CanPutThing, "the hint of the brain says so");

        var command = new PutCommand(agent);
        Assert.IsTrue(command.CanExecute(in PutHere));
        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in PutHere, CommandSource.Brain));
        SimulationClock.Advance(Rules.SlotSpinSeconds * .5f);
        Assert.AreEqual(EntityCommandStatus.Running, command.Tick(.1f));
        AssertNothingMoved();

        SimulationClock.Advance(Rules.SlotSpinSeconds);
        Assert.AreEqual(EntityCommandStatus.Completed, command.Tick(.1f));
        long net = Balance(Gambler) - Wallet;
        Assert.GreaterOrEqual(net, -1);
        Assert.AreEqual(Bank - net, Balance(MoneyAccounts.Vault), "the machine stands in no nest with members");
        Assert.AreEqual(1, Colony.Stats.SlotSpins);
        Assert.AreEqual(net, Colony.Stats.SlotNet);
        Assert.AreEqual(Math.Sign(net), Math.Sign(command.Reward));
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));
        Assert.IsTrue(Map.TryGetObject(Position2Int.Pack(20, 20), out ObjectInstInfo inst) && inst.PrefabID == Machine, "the machine stays");
    }

    [Test]
    public void TheColonyOfTheNestIsTheHouse()
    {
        Colony.AddMember(new EntityModel());
        int house = WorldEconomy.AccountOf(Colony);
        EntityModel agent = Creature();
        Assert.IsFalse(agent.CanSpin, "the colony has no money to cover the win");

        _economy.Accounts.Mint(house, 1000);
        Assert.IsTrue(agent.TryBeginSpin(out long cell, out float2 at));
        Random rng = Roll(false);
        Assert.IsTrue(agent.TryFinishSpin(cell, in at, ref rng, out _));
        Assert.AreEqual(Wallet - 1, Balance(Gambler));
        Assert.AreEqual(1001, Balance(house));
        Assert.AreEqual(Bank, Balance(MoneyAccounts.Vault));
    }

    [Test]
    public void ALossTeachesAgainstItAndAWinForIt()
    {
        EntityModel agent = Creature();
        Assert.IsTrue(agent.TryBeginSpin(out long cell, out float2 at));

        Random rng = Roll(false);
        Assert.IsTrue(agent.TryFinishSpin(cell, in at, ref rng, out float worth));
        Assert.AreEqual(-Rules.BountyRewardPerCoin, worth, 1e-6f);

        rng = Roll(true);
        long before = Balance(Gambler);
        Assert.IsTrue(agent.TryFinishSpin(cell, in at, ref rng, out worth));
        long net = Balance(Gambler) - before;
        Assert.Greater(net, 0);
        Assert.AreEqual(math.min(net * Rules.BountyRewardPerCoin, Rules.BountyRewardCap), worth, 1e-6f);
        Assert.AreEqual(2, Colony.Stats.SlotSpins);
        Assert.AreEqual(net - 1, Colony.Stats.SlotNet);

        SetRule("bountyRewardPerCoin", 10f);
        rng = Roll(false);
        Assert.IsTrue(agent.TryFinishSpin(cell, in at, ref rng, out worth));
        Assert.AreEqual(-Rules.BountyRewardCap, worth, 1e-6f);
        rng = Roll(true);
        Assert.IsTrue(agent.TryFinishSpin(cell, in at, ref rng, out worth));
        Assert.AreEqual(Rules.BountyRewardCap, worth, 1e-6f);
    }

    [Test]
    public void AnEmptyWalletHasNothingToPutIn()
    {
        EntityModel agent = Creature(0);
        Assert.IsFalse(agent.CanSpin);
        Assert.IsFalse(agent.CanPutThing);
        Assert.IsFalse(new PutCommand(agent).CanExecute(in PutHere));
        Assert.AreEqual(EntityCommandStatus.Failed, new PutCommand(agent).Begin(in PutHere, CommandSource.Brain));
        AssertNothingMoved(0);
    }

    [Test]
    public void AHouseThatCannotCoverTheTopWinTakesNoCoin()
    {
        EntityModel agent = Creature();
        // The smallest house of a stake of one coin holds 200 with the start values.
        _economy.Accounts.TryTransfer(MoneyAccounts.Vault, 901, Bank - 199, MoneyReason.Casino);
        Assert.IsFalse(agent.CanSpin);
        _economy.Accounts.TryTransfer(901, MoneyAccounts.Vault, 1, MoneyReason.Casino);
        Assert.IsTrue(agent.CanSpin);
    }

    [Test]
    public void OnlyAMachineThatIsNearestAndWithinReachIsPlayed()
    {
        EntityModel agent = Creature();
        MoveBody(agent, new float2(21f, 21f + SimulationRules.Frame.EatRange + .5f));
        Look(agent);
        Assert.IsTrue(agent.CachedObjectValid, "it is seen");
        Assert.IsFalse(agent.CanSpin, "and out of reach");

        MoveBody(agent, new float2(22.5f, 21f));
        Look(agent);
        Assert.IsTrue(agent.CanSpin);
        Lay(Rock, 22, 20);
        Look(agent);
        Assert.IsFalse(agent.CanSpin, "a rock is nearer");
        Clear(22, 20);
        Clear(20, 20);
        Look(agent);
        Assert.IsFalse(agent.CanSpin, "nothing stands there");
    }

    [TestCase("casinoEnabled")]
    [TestCase("economyEnabled")]
    [TestCase("handleEnabled")]
    public void ARuleThatIsOffClosesTheMachine(string rule)
    {
        EntityModel agent = Creature();
        SetRule(rule, false);
        Assert.IsFalse(agent.CanSpin);
        Assert.IsFalse(agent.CanPutThing);
    }

    [Test]
    public void FullHandsStillPlaceWhatTheyHold()
    {
        EntityModel agent = Creature();
        SetProperty(agent, "HeldObject", Rock);
        SetProperty(agent, "HeldAmount", 1);
        Assert.IsFalse(agent.CanSpin);
        Assert.IsTrue(agent.CanPutThing);

        Face(agent, new float2(1f, 0f));
        Assert.AreEqual(EntityCommandStatus.Completed, new PutCommand(agent).Begin(in PutHere, CommandSource.Brain));
        Assert.IsFalse(agent.HasHeldObject);
        Assert.IsTrue(Map.TryGetObject(Position2Int.Pack(22, 20), out ObjectInstInfo inst) && inst.PrefabID == Rock);
        AssertNothingMoved();
    }

    [Test]
    public void ALoadIsStillLeftOnTheGround()
    {
        if (Map.TestChunks.TryGetValue(Position2Int.Pack(0, 0), out ChunkData chunk))
            for (int i = 0; i < chunk.HeightRaw.Length; i++) chunk.HeightRaw[i] = 10f;
        ObjectInfo meat = BlueprintFixtures.MakeObject(54, buildGrid: false);
        try
        {
            typeof(ObjectInfo).GetField("isFood", Private).SetValue(meat, true);
            typeof(ObjectInfo).GetField("foodKind", Private).SetValue(meat, FoodKind.Meat);
            Registry.objectInfos.Add(meat);
            Registry.Rebuild();
            EntityModel agent = Creature();
            agent.Carry(12f);
            Assert.IsFalse(agent.CanSpin);
            Face(agent, new float2(1f, 0f));
            Assert.AreEqual(EntityCommandStatus.Completed, new PutCommand(agent).Begin(in PutHere, CommandSource.Brain));
            Assert.AreEqual(0f, agent.Carrying);
            _food.SumEnergy(out _, out float piles, out _);
            Assert.AreEqual(12f, piles, 1e-4f);
            AssertNothingMoved();
        }
        finally
        {
            Registry.objectInfos.Remove(meat);
            BlueprintFixtures.Destroy(meat);
        }
    }

    [Test]
    public void ASpinBrokenOffOrAMachineThatIsGoneCostsNothing()
    {
        EntityModel agent = Creature();
        var command = new PutCommand(agent);
        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in PutHere, CommandSource.Brain));
        command.Cancel();
        AssertNothingMoved();

        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in PutHere, CommandSource.Brain));
        Clear(20, 20);
        SimulationClock.Advance(Rules.SlotSpinSeconds + .01f);
        Assert.AreEqual(EntityCommandStatus.Failed, command.Tick(.1f), "somebody carried it away");
        AssertNothingMoved();
    }

    [Test]
    public void ABodyPushedOutOfReachDoesNotFinishItsSpin()
    {
        EntityModel agent = Creature();
        var command = new PutCommand(agent);
        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in PutHere, CommandSource.Brain));
        MoveBody(agent, Here + new float2(SimulationRules.Frame.EatRange + 1f, 0f));
        SimulationClock.Advance(Rules.SlotSpinSeconds + .01f);
        Assert.AreEqual(EntityCommandStatus.Failed, command.Tick(.1f));
        AssertNothingMoved();
    }

    [Test]
    public void ADeathInTheMiddleMakesNoMoneyAndLosesNone()
    {
        EntityModel agent = Creature();
        long stock = _economy.Accounts.Stock;
        var command = new PutCommand(agent);
        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in PutHere, CommandSource.Brain));
        command.Cancel();
        _economy.CreatureDied(Gambler, Colony);

        Assert.AreEqual(0, Balance(Gambler));
        Assert.AreEqual(Bank + Wallet, Balance(MoneyAccounts.Vault));
        Assert.AreEqual(stock, _economy.Accounts.Stock);
        AssertNothingMoved(0);
    }

    [Test]
    [Category("Performance")]
    public void NeitherTheCheckNorTheSpinAllocates()
    {
        EntityModel agent = Creature(10_000);
        bool can = false;
        AllocationAssert.Zero(() => can = agent.CanPutThing, 200, "CanPutThing");
        Assert.IsTrue(can);

        var command = new PutCommand(agent);
        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in PutHere, CommandSource.Brain));
        AllocationAssert.Zero(() => command.Tick(.1f), 200, "PutCommand.Tick");
        command.Cancel();

        Assert.IsTrue(agent.TryBeginSpin(out long cell, out float2 at));
        AllocationAssert.Zero(() => agent.TryFinishSpin(cell, in at, out _), 200, "TryFinishSpin");
        Assert.Greater(Colony.Stats.SlotSpins, 200);
    }

    [Test]
    public void TheLogCountsSpinsAndNetMoney()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            var stats = registry.Add(float2.zero, null, 8).Stats;
            stats.RecordSpin(-1);
            stats.RecordSpin(-1);
            stats.RecordSpin(-1);
            stats.RecordSpin(2);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].TrimEnd('\r').Split(',');
            var row = lines[1].TrimEnd('\r').Split(',');
            Assert.AreEqual(header.Length, row.Length);
            Assert.AreEqual("4", row[Array.IndexOf(header, "slot_spins")]);
            Assert.AreEqual("-1", row[Array.IndexOf(header, "slot_net")]);
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }
}
