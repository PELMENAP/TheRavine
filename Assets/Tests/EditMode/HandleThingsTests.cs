using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

// Taking any thing, putting it anywhere: what a body sees, what it can lift, and what becomes of it on the ground.
[Category("Core")]
public class HandleThingsTests : BuildingWorldFixture
{
    private const int Branch = 50, Rock = 51, Berry = 52, Inert = 53, Meat = 54, Boulder = 55;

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
    private readonly List<ObjectInfo> _things = new();
    private ChunkFoodIndex _food;
    private SkillGraphStore _skills;
    private LogType _previousFilter;

    [SetUp]
    public void SetUp()
    {
        _previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Error;
        Build();
        Add(Branch, ("objectCanBurn", true));
        Add(Rock, ("stoneSize", 1f));
        Add(Berry, ("isFood", true), ("foodKind", FoodKind.Plant), ("objectCanBurn", true));
        Add(Inert);
        Add(Meat, ("isFood", true), ("foodKind", FoodKind.Meat));
        Add(Boulder, ("stoneSize", 4f));
        Registry.Rebuild();
        _food = new ChunkFoodIndex(Map, Registry);
    }

    [TearDown]
    public void TearDown()
    {
        Debug.unityLogger.filterLogType = _previousFilter;
        WorldAuthority.SetReplicaSession(false);
        _skills?.Dispose();
        _skills = null;
        foreach (ObjectInfo info in _things) BlueprintFixtures.Destroy(info);
        _things.Clear();
        ChunkData.SetFoodTable(null);
        Release();
    }

    private void Add(ushort id, params (string field, object value)[] fields)
    {
        ObjectInfo info = BlueprintFixtures.MakeObject(id, buildGrid: false);
        foreach (var (field, value) in fields) typeof(ObjectInfo).GetField(field, Private).SetValue(info, value);
        _things.Add(info);
        Registry.objectInfos.Add(info);
    }

    private void Lay(int id, int x, int z)
        => Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(Map, Registry, new float2(x, z), 1f, Position2Int.Pack(x, z), 0, id, 1, 1, false, out _));

    private int At(int x, int z) => Map.TryGetObject(Position2Int.Pack(x, z), out ObjectInstInfo inst) ? inst.PrefabID : 0;

    private static void Set(EntityModel agent, string field, object value) => typeof(EntityModel).GetField(field, Private).SetValue(agent, value);
    private static void SetProperty(EntityModel agent, string name, object value) => typeof(EntityModel).GetProperty(name).SetValue(agent, value);

    private EntityModel Body(float2 at, bool ofColony = false)
    {
        var agent = new EntityModel();
        SetProperty(agent, "Motor", new StandingMotor { At = new Vector3(at.x, 0f, at.y) });
        Set(agent, "_map", Map);
        Set(agent, "_objectRegistry", Registry);
        Set(agent, "_foodIndex", _food);
        if (!ofColony) return agent;
        SetProperty(agent, "Colony", Colony);
        SetProperty(agent, "Nest", Colony.Nest);
        return agent;
    }

    private static void MoveBody(EntityModel agent, float2 at) => ((StandingMotor)agent.Motor).At = new Vector3(at.x, 0f, at.y);

    private static void Look(EntityModel agent)
        => typeof(EntityModel).GetMethod("ScanObject", Private).Invoke(agent, new object[] { agent.Position2D, SimulationRules.Frame });

    private static void Face(EntityModel agent, DirectionKind kind, float2 dir)
        => typeof(EntityModel).GetMethod("SetDirection", Private).Invoke(agent, new object[] { kind, dir, 1f });

    private static BrainDecision Handle(EntityAction action, DirectionKind side)
        => new((int)action, 0, 0, SharedHierarchicalBrain.Goal.Forage, 0f, 1f, float2.zero, plan: PlanKind.Handle, direction: (byte)side);

    private static EntityCommandStatus Take(EntityModel agent)
        => new TakeCommand(agent).Begin(Handle(EntityAction.Take, DirectionKind.Object), CommandSource.Brain);

    private static EntityCommandStatus Put(EntityModel agent, DirectionKind side, out float reward)
    {
        var command = new PutCommand(agent);
        var status = command.Begin(Handle(EntityAction.Put, side), CommandSource.Brain);
        reward = command.Reward;
        return status;
    }

    [Test]
    public void TraitsAreReadOffTheCatalogue()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var branch = ObjectTraitsTable.Of(Registry, Branch);
        var rock   = ObjectTraitsTable.Of(Registry, Rock);
        var berry  = ObjectTraitsTable.Of(Registry, Berry);
        var inert  = ObjectTraitsTable.Of(Registry, Inert);

        Assert.AreEqual(r.ObjectFuelHeatPerUnit, branch.Burn);
        Assert.AreEqual(0f, branch.Nutrition);
        Assert.AreEqual(0f, rock.Burn);
        Assert.Greater(rock.Weight, inert.Weight);
        Assert.AreEqual(r.EatEnergyFood, berry.Nutrition);
        Assert.AreEqual(0f, berry.Burn, "one energy is not given out twice");
        Assert.AreEqual(0f, inert.Burn);
        Assert.AreEqual(0f, inert.Nutrition);
        Assert.AreEqual(r.ObjectWeightPerCell, inert.Weight, 1e-5f);
        Assert.AreEqual(0f, ObjectTraitsTable.Of(Registry, 999).Weight);
    }

    [Test]
    public void ASetWeightReplacesTheDerivedOne()
    {
        typeof(ObjectInfo).GetField("weight", Private).SetValue(Registry.Get(Inert), 2.5f);
        Registry.Rebuild();
        Assert.AreEqual(2.5f, ObjectTraitsTable.Of(Registry, Inert).Weight);
    }

    [Test]
    public void AWildBodySeesAnyThingAndSoDoOneWithFullHands()
    {
        Lay(Inert, 24, 20);
        var agent = Body(Here);
        Look(agent);
        Assert.IsTrue(agent.CachedObjectValid);
        Assert.AreEqual(4f, agent.CachedObjectDistance, 1e-4f);

        SetProperty(agent, "HeldObject", Branch);
        Look(agent);
        Assert.IsTrue(agent.CachedObjectValid);
    }

    [Test]
    public void AThingTooHeavyIsNotSeen()
    {
        Lay(Boulder, 22, 20);
        Lay(Rock, 24, 20);
        ObjectSensor.Scan(Map, Registry, Here, 3, SimulationRules.Frame.HandleMaxWeight, false, false, 0L, out var thing, out var forNest);
        Assert.AreEqual(Rock, thing.PrefabId);
        Assert.IsFalse(forNest.Valid);
        ObjectSensor.Scan(Map, Registry, Here, 3, 1000f, false, false, 0L, out thing, out _);
        Assert.AreEqual(Boulder, thing.PrefabId);
    }

    [Test]
    public void TheNestStillGetsWhatItHasAUseForPastANearerThing()
    {
        Lay(Inert, 22, 20);
        Lay(Branch, 24, 20);
        ObjectSensor.Scan(Map, Registry, Here, 3, SimulationRules.Frame.HandleMaxWeight, true, false, 0L, out var thing, out var forNest);
        Assert.AreEqual(Inert, thing.PrefabId);
        Assert.AreEqual(Branch, forNest.PrefabId);
    }

    [Test]
    [Category("Performance")]
    public void TheScanAllocatesNothing()
    {
        Lay(Inert, 24, 20);
        ObjectSighting thing = default, forNest = default;
        AllocationAssert.Zero(() => ObjectSensor.Scan(Map, Registry, Here, 3, 4f, true, false, 0L, out thing, out forNest), 200, "ObjectSensor.Scan");
        Assert.IsTrue(thing.Valid);
    }

    [Test]
    public void AThingThatIsNoFuelIsTakenAndPutOnOpenGround()
    {
        Lay(Inert, 22, 20);
        var agent = Body(Here);
        Look(agent);
        Assert.AreEqual(EntityCommandStatus.Completed, Take(agent));
        Assert.AreEqual(Inert, agent.HeldObject);
        Assert.IsFalse(agent.HeldIsFuel);
        Assert.AreEqual(0, At(22, 20));

        MoveBody(agent, new float2(31f, 21f));
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Frontier, out float reward));
        Assert.AreEqual(0f, reward);
        Assert.IsFalse(agent.HasHeldObject);
        Assert.AreEqual(Inert, At(32, 20));

        Look(agent);
        Assert.IsFalse(agent.CachedObjectValid, "its own put cell is overlooked for a while");
    }

    [TestCase(20.1f, 1f)]
    [TestCase(21.9f, 1f)]
    [TestCase(20.1f, -1f)]
    [TestCase(21.9f, -1f)]
    public void EverySideOfTheBodyIsWithinReach(float x, float side)
    {
        var agent = Body(new float2(x, 21f));
        SetProperty(agent, "HeldObject", Inert);
        SetProperty(agent, "HeldAmount", 1);
        Face(agent, DirectionKind.Frontier, new float2(side, 0f));
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Frontier, out _));
        Assert.AreEqual(Inert, At(side > 0f ? 22 : 18, 20));
        Assert.AreEqual(0, At(20, 20), "never on the one who puts it");
    }

    [Test]
    public void AnOccupiedCellRefuses()
    {
        Lay(Rock, 22, 20);
        var agent = Body(Here);
        SetProperty(agent, "HeldObject", Inert);
        SetProperty(agent, "HeldAmount", 1);
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));
        Assert.AreEqual(EntityCommandStatus.Failed, Put(agent, DirectionKind.Frontier, out _));
        Assert.AreEqual(Inert, agent.HeldObject);
        Assert.AreEqual(Rock, At(22, 20));
    }

    [Test]
    public void AReplicaNeitherTakesNorPuts()
    {
        Lay(Inert, 22, 20);
        var agent = Body(Here);
        Look(agent);
        WorldAuthority.SetReplicaSession(true);
        Assert.AreEqual(EntityCommandStatus.Failed, Take(agent));
        Assert.AreEqual(Inert, At(22, 20));

        SetProperty(agent, "HeldObject", Inert);
        SetProperty(agent, "HeldAmount", 1);
        Face(agent, DirectionKind.Frontier, new float2(-1f, 0f));
        Assert.AreEqual(EntityCommandStatus.Failed, Put(agent, DirectionKind.Frontier, out _));
        Assert.AreEqual(Inert, agent.HeldObject);
    }

    [Test]
    public void AtTheNestTheSideOfTheNestDepositsAndAnyOtherPutsOnTheGround()
    {
        var agent = Body(Here, true);
        SetProperty(agent, "IsAtNest", true);
        Face(agent, DirectionKind.Nest, new float2(-1f, 0f));
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));

        SetProperty(agent, "HeldObject", Rock);
        SetProperty(agent, "HeldAmount", 1);
        float stone = Colony.Nest.Stone;
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Frontier, out float reward));
        Assert.AreEqual(0f, reward);
        Assert.AreEqual(stone, Colony.Nest.Stone);
        Assert.AreEqual(Rock, At(22, 20));

        SetProperty(agent, "HeldObject", Rock);
        SetProperty(agent, "HeldAmount", 1);
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Nest, out _));
        Assert.Greater(Colony.Nest.Stone, stone);
        Assert.IsFalse(agent.HasHeldObject);
    }

    [Test]
    public void AnInertThingGivesTheNestNoHeat()
    {
        var agent = Body(Here, true);
        SetProperty(agent, "IsAtNest", true);
        SetProperty(agent, "HeldObject", Inert);
        SetProperty(agent, "HeldAmount", 1);
        Assert.IsFalse(agent.HeldIsFuel);
        Assert.AreEqual(0f, agent.DepositObject());
        Assert.AreEqual(Inert, agent.HeldObject);
    }

    [Test]
    public void AHeavierThingSlowsMore()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var agent = Body(Here);
        Assert.AreEqual(1f, agent.HeldSpeedMul(in r));
        SetProperty(agent, "HeldObject", Inert);
        float light = agent.HeldSpeedMul(in r);
        SetProperty(agent, "HeldObject", Rock);
        Assert.AreEqual(r.HeldObjectSpeedMul, light, 1e-4f);
        Assert.Less(agent.HeldSpeedMul(in r), light);
        SetRule("handleEnabled", false);
        Assert.AreEqual(r.HeldObjectSpeedMul, agent.HeldSpeedMul(in SimulationRules.Frame), 1e-5f);
    }

    [Test]
    public void WithTheRuleOffTheHandsServeTheNestOnly()
    {
        SetRule("handleEnabled", false);
        Lay(Inert, 22, 20);
        var agent = Body(Here);
        Look(agent);
        Assert.IsFalse(agent.CachedObjectValid);
        Assert.IsFalse(agent.CanTakeThing);
        SetProperty(agent, "HeldObject", Inert);
        Assert.IsFalse(agent.CanPutThing);
    }

    [Test]
    public void ThePlanIsOpenOnlyToHandsThatCanDoIt()
    {
        int take = 1 << (int)EntityAction.Take, put = 1 << (int)EntityAction.Put;
        Assert.AreEqual(0, PlanCatalog.EntryMask(PlanKind.Handle, 0));
        Assert.AreEqual(take, PlanCatalog.EntryMask(PlanKind.Handle, PlanHint.CanTake));
        Assert.AreEqual(take | put, PlanCatalog.EntryMask(PlanKind.Handle, PlanHint.CanTake | PlanHint.CanPut));
        Assert.AreEqual(1 << (int)EntityAction.Craft, PlanCatalog.EntryMask(PlanKind.Handle, PlanHint.CanCraft));

        var p = new PlanProgress { Kind = PlanKind.Handle };
        PlanCatalog.Init(ref p);
        Assert.AreEqual(PlanCatalog.Complete, PlanCatalog.Next(ref p, PlanHint.CanPut, EntityCommandStatus.Completed, (int)EntityAction.Put));
        Assert.IsFalse(p.Achieved, "nothing is achieved, so nothing is rewarded");
    }

    private double WorldEnergy(EntityModel agent, DigestionComponent digestion)
    {
        _food.SumEnergy(out float plants, out float piles, out _);
        return plants + piles + agent.HeldEnergy + agent.Carrying + digestion.Stomach;
    }

    [Test]
    public void InterruptedReservationDecaysOnceWithoutFitnessOrInstantIntake()
    {
        var agent = Body(Here);
        var ledger = new EnergyLedger();
        Set(agent, "_ledger", ledger);
        var gut = new DigestionComponent();
        gut.Configure(10f);
        SetProperty(agent, "Digestion", gut);
        var command = new EatCommand(agent);
        agent.MealPending = 8f;
        command.Cancel();
        command.Cancel();
        Assert.AreEqual(0f, gut.Stomach);
        Assert.AreEqual(0f, agent.MealPending);
        Assert.AreEqual(8f, ledger.Flows.CancelledFood);
        Assert.AreEqual(8f, ledger.Flows.SoilReturn + ledger.Flows.DeathLoss, 1e-5f);
        Assert.AreEqual(0, agent.FoodEaten);
    }

    [Test]
    public void FailedMealsNeverEarnFoodCredit()
    {
        var agent = Body(Here);
        Set(agent, "_ledger", new EnergyLedger());
        var command = new EatCommand(agent);
        for (int i = 0; i < 3; i++)
            Assert.AreEqual(EntityCommandStatus.Failed, command.Begin(Handle(EntityAction.Eat, DirectionKind.Food), CommandSource.Brain));
        Assert.AreEqual(3f, agent.Ledger.Flows.Attempts);
        Assert.AreEqual(0, agent.FoodEaten);
        Assert.AreEqual(0f, agent.Ledger.Flows.Accepted);
    }

    [Test]
    public void TwoClaimsForOnePlantYieldOneMeal()
    {
        Lay(Berry, 22, 20);
        long cell = ChunkFoodIndex.CellOf(22f, 20f);
        Assert.IsTrue(_food.TryClaim(cell, Body(Here), 0d, out var first));
        Assert.Greater(first.Energy, 0f);
        Assert.IsFalse(_food.TryClaim(cell, Body(Here), 0d, out _));
    }

    [Test]
    public void ARipeItemKeepsItsNutritionAndTheEnergyOfTheWorldThroughTakePutAndEat()
    {
        Lay(Berry, 22, 20);
        long from = ChunkFoodIndex.CellOf(22f, 20f), to = ChunkFoodIndex.CellOf(32f, 20f);
        var ripe = new FoodThing { Energy = 1f, Maturity = 200, Origin = FruitOrigin.None };
        Assert.IsTrue(_food.SettleThing(from, ref ripe));

        var digestion = new DigestionComponent();
        digestion.Configure(1000f);
        var agent = Body(Here);
        double before = WorldEnergy(agent, digestion);

        Look(agent);
        Assert.AreEqual(EntityCommandStatus.Completed, Take(agent));
        float held = agent.HeldEnergy;
        Assert.Greater(held, 0f);
        Assert.AreEqual(200, agent.HeldFood.Maturity);
        Assert.AreEqual(before, WorldEnergy(agent, digestion), 1e-3);

        MoveBody(agent, new float2(31f, 21f));
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));
        Set(agent, "_putUntil", double.NegativeInfinity);
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Frontier, out _));
        Assert.AreEqual(0f, agent.HeldEnergy);
        Assert.AreEqual(before, WorldEnergy(agent, digestion), 1e-3);

        Assert.IsTrue(_food.TryLiftThing(to, out FoodThing there));
        Assert.AreEqual(held, there.Energy, 1e-4f);
        Assert.AreEqual(200, there.Maturity);

        Set(agent, "_putUntil", double.NegativeInfinity);
        Look(agent);
        Assert.AreEqual(EntityCommandStatus.Completed, Take(agent));
        Assert.IsTrue(agent.TakeHeldFood(out FoodThing eaten, out FoodKind kind));
        Assert.AreEqual(FoodKind.Plant, kind);
        digestion.Ingest(eaten.Energy);
        Assert.IsFalse(agent.HasHeldObject);
        Assert.AreEqual(before, WorldEnergy(agent, digestion), 1e-3);
    }

    [Test]
    public void ALoadPutOnOpenGroundIsAPileOfTheSameEnergy()
    {
        if (Map.TestChunks.TryGetValue(Position2Int.Pack(0, 0), out ChunkData chunk))
            for (int i = 0; i < chunk.HeightRaw.Length; i++) chunk.HeightRaw[i] = 10f;
        var agent = Body(Here);
        agent.Carry(12f);
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Frontier, out float reward));
        Assert.AreEqual(0f, reward);
        Assert.AreEqual(0f, agent.Carrying);
        _food.SumEnergy(out _, out float piles, out _);
        Assert.AreEqual(12f, piles, 1e-4f);
        Assert.IsTrue(_food.TryGetKind(_food.LastCorpseCell, out FoodKind kind, out _));
        Assert.AreEqual(FoodKind.Meat, kind);
    }

    [Test]
    public void HeldFoodWithNoGroundLeavesNoEnergyInTheHands()
    {
        var agent = Body(Here);
        var ledger = new EnergyLedger();
        Set(agent, "_ledger", ledger);
        SetProperty(agent, "HeldObject", Berry);
        SetProperty(agent, "HeldAmount", 1);
        Set(agent, "_heldFood", new FoodThing { Energy = 10f, Origin = FruitOrigin.None });
        Lay(Rock, 20, 20);
        double before = ledger.Flows.SoilReturn + ledger.Flows.DeathLoss;
        Set(agent, "_heldOrigin", Position2Int.Pack(20, 20));
        agent.DropHeldObject(Here);
        Assert.IsFalse(agent.HasHeldObject);
        Assert.AreEqual(10.0, ledger.Flows.SoilReturn + ledger.Flows.DeathLoss - before, 1e-3);
    }

    private float LearnedLevels()
    {
        float sum = 0f;
        for (int s = 0; s < SkillAtlas.Active.Count; s++) sum += _skills.Level(0, s);
        return sum;
    }

    private EntityModel Pupil()
    {
        var agent = Body(Here, true);
        _skills = new SkillGraphStore(1, SkillAtlas.Active.Count);
        var genes = GeneticParameters.Neutral;
        _skills.Reset(0, in genes, Colony.SkillTopology, SkillAtlas.Active);
        Set(agent, "_skills", _skills);
        SetProperty(agent, "ManagerIndex", 0);
        return agent;
    }

    private void Carry(EntityModel agent, float2 to)
    {
        Set(agent, "_putUntil", double.NegativeInfinity);
        Look(agent);
        Assert.AreEqual(EntityCommandStatus.Completed, Take(agent));
        agent.AwardSkillXp((int)EntityAction.Take);
        MoveBody(agent, to);
        Assert.AreEqual(EntityCommandStatus.Completed, Put(agent, DirectionKind.Frontier, out _));
        agent.AwardSkillXp((int)EntityAction.Put);
    }

    [Test]
    public void AHundredTakesAndPutsOnOneSpotTeachNothing()
    {
        Lay(Inert, 22, 20);
        var agent = Pupil();
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));
        float before = LearnedLevels();
        for (int i = 0; i < 100; i++) Carry(agent, Here);
        Assert.AreEqual(before, LearnedLevels());
    }

    [Test]
    public void AThingBroughtFarEnoughTeaches()
    {
        Lay(Inert, 22, 20);
        var agent = Pupil();
        Face(agent, DirectionKind.Frontier, new float2(1f, 0f));
        using var expected = new SkillGraphStore(1, SkillAtlas.Active.Count);
        var genes = GeneticParameters.Neutral;
        expected.Reset(0, in genes, Colony.SkillTopology, SkillAtlas.Active);
        ref readonly var r = ref SimulationRules.Frame;
        SkillGraphXp.Award(expected, 0, (int)EntityAction.Take, SimulationClock.Time, Colony.SkillTopology, SkillAtlas.Active, in r);
        SkillGraphXp.Award(expected, 0, (int)EntityAction.Put, SimulationClock.Time, Colony.SkillTopology, SkillAtlas.Active, in r);

        Carry(agent, Here + new float2(r.HandleXpMinDistance + 4f, 0f));
        for (int s = 0; s < SkillAtlas.Active.Count; s++)
            Assert.AreEqual(expected.Level(0, s), _skills.Level(0, s), 1e-5f, $"skill {s}: one take and one put");
    }
}
