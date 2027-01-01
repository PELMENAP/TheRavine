using System;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

// Creatures that make things: the mix out of the hands and the ground, the attempt, what the colony gains and what the brain is told.
[Category("Core")]
public class CraftCreatureTests : BuildingWorldFixture
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const float Energy = 100f;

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
    private CraftFixtures _things;
    private ChunkFoodIndex _food;
    private EnergyLedger _ledger;

    [SetUp]
    public void SetUp()
    {
        Build();
        _things = new CraftFixtures();
        _food = new ChunkFoodIndex(Map, _things.Registry);
        _ledger = new EnergyLedger();
        // The catalogue of the fixture stands in for the one built from the assets.
        ObjectTraitsTable.For(_things.Registry);
        SetCatalog(_things.Catalog, _things.Registry, ObjectTraitsTable.Version);
    }

    [TearDown]
    public void TearDown()
    {
        SetCatalog(null, null, -1);
        ChunkData.SetFoodTable(null);
        Release();
        _things.Destroy();
    }

    private static void SetCatalog(CraftCatalog catalog, ObjectInfoRegistry registry, int version)
    {
        typeof(CraftCatalog).GetField("_current", Static).SetValue(null, catalog);
        typeof(CraftCatalog).GetField("_registry", Static).SetValue(null, registry);
        typeof(CraftCatalog).GetField("_traitsVersion", Static).SetValue(null, version);
    }

    private static void Set(EntityModel agent, string field, object value) => typeof(EntityModel).GetField(field, Private).SetValue(agent, value);
    private static void SetProperty(EntityModel agent, string name, object value) => typeof(EntityModel).GetProperty(name).SetValue(agent, value);

    private static StatsComponent NewStats(float energy)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, energy * 2f);
        stats.En = energy;
        return stats;
    }

    private EntityModel Creature(float energy = Energy, bool ofColony = false)
    {
        var agent = new EntityModel();
        SetProperty(agent, "Motor", new StandingMotor { At = new Vector3(Here.x, 0f, Here.y) });
        SetProperty(agent, "Stats", NewStats(energy));
        Set(agent, "_map", Map);
        Set(agent, "_objectRegistry", _things.Registry);
        Set(agent, "_foodIndex", _food);
        Set(agent, "_ledger", _ledger);
        if (ofColony) SetProperty(agent, "Colony", Colony);
        return agent;
    }

    private static PlayerBody Player(float energy)
    {
        var stats = NewStats(energy);
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        return body;
    }

    private void Hold(EntityModel agent, int id, ItemQuality quality = default, FoodThing? food = null)
    {
        SetProperty(agent, "HeldObject", id);
        SetProperty(agent, "HeldAmount", 1);
        SetProperty(agent, "HeldQuality", quality);
        if (food is { } thing) Set(agent, "_heldFood", thing);
    }

    private void Lay(int id, int x, int z)
    {
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(Map, _things.Registry, new float2(x, z), 1f, Position2Int.Pack(x, z), 0, id, 1, 1, false, out _));
        _food.RefreshCell(ChunkFoodIndex.CellOf(x, z));
    }

    // How many units of a thing lie around the body.
    private int Lying(int id)
    {
        int count = 0;
        for (int z = 14; z <= 28; z++)
        for (int x = 14; x <= 28; x++)
            if (Map.TryGetObject(Position2Int.Pack(x, z), out ObjectInstInfo inst) && inst.PrefabID == id) count += inst.Amount;
        return count;
    }

    private static void Look(EntityModel agent)
        => typeof(EntityModel).GetMethod("ScanObject", Private).Invoke(agent, new object[] { agent.Position2D, SimulationRules.Frame });

    private CraftMix Gathered(EntityModel agent)
    {
        Assert.IsTrue(agent.TryBeginCraft(0f, out CraftMix mix, out _));
        return mix;
    }

    private CraftOutcome ByPlayer(CraftMix mix, float roll, out float spent, out CraftMix returned)
    {
        var ledger = new PlayerItemLedger();
        for (int i = 0; i < mix.Count; i++) ledger.Credit(_things.Item(mix.IdAt(i)), mix.UnitsAt(i));
        PlayerBody body = Player(Energy);
        double ready = 0d;
        var place = new CraftPlace();
        CraftOutcome outcome = PlayerCraft.Try(body, ledger, ledger, _things.Registry, _things.Catalog, in mix, in place, 0d, 1f, ref ready, () => roll,
            in SimulationRules.Frame, out returned, out _);
        spent = Energy - body.Stats.En;
        return outcome;
    }

    [Test]
    public void AThingMadeByACreatureIsTheOneAPlayerMakes()
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bark, 20, 20);
        EntityModel agent = Creature();
        Hold(agent, CraftFixtures.Rock);
        CraftMix mix = Gathered(agent);
        Assert.IsTrue(mix.Same(CraftFixtures.Mix((CraftFixtures.Rock, 2), (CraftFixtures.Bark, 1))));

        CraftOutcome expected = ByPlayer(mix, .9f, out float spent, out _);
        Assert.IsTrue(expected.Made);
        Assert.IsTrue(agent.TryFinishCraft(in mix, CraftAmbient.None, () => .9f, out _));
        Assert.AreEqual(expected, agent.LastCraft);
        Assert.AreEqual(spent, Energy - agent.Stats.En, 1e-4f);
        Assert.AreEqual(spent, _ledger.Flows.Craft, 1e-4f);
        Assert.AreEqual(expected.ResultId, agent.HeldObject);
        Assert.AreEqual(1, agent.HeldAmount);
        Assert.AreEqual(expected.Quality, agent.HeldQuality);
        Assert.AreEqual(0, Lying(CraftFixtures.Rock) + Lying(CraftFixtures.Bark));
    }

    [TestCase(.1f)]
    [TestCase(.9f)]
    public void ScrapGivesACreatureBackWhatItGivesAPlayer(float roll)
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bolete, 20, 20);
        Lay(CraftFixtures.Bolete, 20, 22);
        EntityModel agent = Creature();
        Hold(agent, CraftFixtures.Rock);
        CraftMix mix = Gathered(agent);

        CraftOutcome expected = ByPlayer(mix, roll, out float spent, out CraftMix returned);
        Assert.IsFalse(expected.Refused);
        Assert.IsFalse(expected.Made);
        _food.SumEnergy(out float plants, out _, out _);
        Assert.IsTrue(agent.TryFinishCraft(in mix, CraftAmbient.None, () => roll, out _));
        Assert.AreEqual(expected, agent.LastCraft);
        Assert.AreEqual(spent, Energy - agent.Stats.En, 1e-4f);
        Assert.AreEqual(returned.UnitsOf(CraftFixtures.Rock), Lying(CraftFixtures.Rock) + (agent.HasHeldObject ? agent.HeldAmount : 0));
        Assert.AreEqual(returned.UnitsOf(CraftFixtures.Bolete), Lying(CraftFixtures.Bolete));

        _food.SumEnergy(out float left, out _, out _);
        Assert.AreEqual(plants - left, _ledger.Flows.SoilReturn + _ledger.Flows.DeathLoss, 1e-2f, "lost food is booked");
    }

    [Test]
    public void TheEnergyOfTheFoodGoesIntoTheRationAndTheSoil()
    {
        Lay(CraftFixtures.Bolete, 20, 20);
        Lay(CraftFixtures.Bolete, 22, 20);
        Lay(CraftFixtures.Bolete, 20, 22);
        Lay(CraftFixtures.Resin, 22, 22);
        EntityModel agent = Creature();
        Hold(agent, CraftFixtures.Bark);
        CraftMix mix = Gathered(agent);
        Assert.AreEqual(3, mix.UnitsOf(CraftFixtures.Bolete));

        _food.SumEnergy(out float before, out _, out _);
        Assert.IsTrue(agent.TryFinishCraft(in mix, CraftAmbient.None, () => 0f, out _));
        _food.SumEnergy(out float after, out _, out _);
        Assert.AreEqual(before, after + agent.HeldEnergy + _ledger.Flows.SoilReturn + _ledger.Flows.DeathLoss, 1e-2f);
        Assert.LessOrEqual(after + agent.HeldEnergy, before + 1e-2f, "no thing holds more than what it is made of");
    }

    [Test]
    [Category("Performance")]
    public void AWorkBrokenOffOrAMixThatChangedCostsNothing()
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bark, 20, 20);
        EntityModel agent = Creature();
        Hold(agent, CraftFixtures.Rock);
        Look(agent);
        Assert.IsTrue(agent.CanCraft);

        var command = new CraftCommand(agent);
        var decision = new BrainDecision((int)EntityAction.Craft, 0, 0, SharedHierarchicalBrain.Goal.Forage, 0f, 1f, float2.zero, plan: PlanKind.Handle);
        Assert.IsTrue(command.CanExecute(in decision));
        Assert.AreEqual(EntityCommandStatus.Running, command.Begin(in decision, CommandSource.Brain));
        Assert.AreEqual(EntityCommandStatus.Running, command.Tick(.1f), "the work takes its time");
        AllocationAssert.Zero(() => command.Tick(.1f), 200, "CraftCommand.Tick");
        command.Cancel();

        CraftMix mix = Gathered(agent);
        Lay(CraftFixtures.Resin, 20, 22);
        Assert.IsFalse(agent.TryFinishCraft(in mix, CraftAmbient.None, out _));
        Assert.AreEqual(Energy, agent.Stats.En);
        Assert.AreEqual(CraftFixtures.Rock, agent.HeldObject);
        Assert.AreEqual(1, Lying(CraftFixtures.Rock));
        Assert.AreEqual(1, Lying(CraftFixtures.Bark));
        Assert.AreEqual(0f, _ledger.Flows.Craft);
    }

    [Test]
    [Category("Performance")]
    public void TheEndOfTheWorkAllocatesNothing()
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bolete, 20, 20);
        Lay(CraftFixtures.Bolete, 20, 22);
        EntityModel agent = Creature(1e6f);
        Hold(agent, CraftFixtures.Rock);
        CraftMix mix = Gathered(agent);
        Func<float> spare = () => 0f;
        AllocationAssert.Zero(() => agent.TryFinishCraft(in mix, CraftAmbient.None, spare, out _), 100, "TryFinishCraft");
        Assert.IsFalse(agent.LastCraft.Made);
        Assert.AreEqual(2, Lying(CraftFixtures.Bolete), "every unit came back");
    }

    [Test]
    public void TiredHandsAndFullOnesMakeNothing()
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bark, 20, 20);
        Assert.IsFalse(Creature(CraftLaw.CostOf(2, in SimulationRules.Frame)).TryBeginCraft(0f, out _, out _), "it cannot pay and live");

        EntityModel agent = Creature();
        Hold(agent, CraftFixtures.Block);
        Assert.IsFalse(agent.TryBeginCraft(0f, out _, out _), "a thing that is no material fills the hands");
        Hold(agent, CraftFixtures.Rock, new ItemQuality(20, 3));
        Assert.IsFalse(agent.TryBeginCraft(0f, out _, out _), "a flawed unit is no material");

        SetRule("craftEnabled", false);
        Hold(agent, CraftFixtures.Rock);
        Assert.IsFalse(agent.TryBeginCraft(0f, out _, out _));
    }

    [Test]
    public void TheMixIsFiveThingsTheNearestFirst()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var reach = new CraftReach().Begin(_things.Catalog, null, in Here, 10f, true);
        void Offer(int id, int x, float distanceSq)
        {
            var inst = new ObjectInstInfo(default, id, 1);
            reach.Offer(in inst, _things.Registry.Get(id), Position2Int.Pack(x, 20), distanceSq);
        }
        for (int i = 0; i < 6; i++) Offer(CraftFixtures.Rock, 14 + i, 20f + i);
        Offer(CraftFixtures.Bark, 22, 1f);
        Offer(CraftFixtures.Resin, 23, 30f);
        Offer(CraftFixtures.Block, 24, .5f);

        CraftMix mix = reach.Mix(0, 0, in r);
        Assert.AreEqual(CraftMix.MaxParts, mix.TotalUnits);
        Assert.AreEqual(1, mix.UnitsOf(CraftFixtures.Bark));
        Assert.AreEqual(4, mix.UnitsOf(CraftFixtures.Rock));

        mix = reach.Mix(CraftFixtures.Rock, 1, in r);
        Assert.AreEqual(4, mix.UnitsOf(CraftFixtures.Rock), "the held one is one of the five");
        Assert.AreEqual(1, mix.UnitsOf(CraftFixtures.Bark));

        Assert.AreEqual(0, reach.Mix(CraftFixtures.Rock, r.CraftMaxUnitsPerPart + 1, in r).Count);
    }

    [Test]
    public void TheCellsOfABuildingAreNoMaterial()
    {
        var site = StartFlat(WalledGenes());
        int ground = 0;
        while (site.Plan.CellAt(ground).Level != 0) ground++;
        long cell = site.CellPos(ground);
        var reach = new CraftReach().Begin(_things.Catalog, Colonies, in Here, 10f, true);
        var rock = new ObjectInstInfo(default, CraftFixtures.Rock, 1);
        reach.Offer(in rock, _things.Registry.Get(CraftFixtures.Rock), cell, 1f);
        Assert.AreEqual(0, reach.Count);
        reach.Offer(in rock, _things.Registry.Get(CraftFixtures.Rock), Position2Int.Pack(28, 21), 1f);
        Assert.AreEqual(1, reach.Count);
    }

    [Test]
    public void TheStepChoosesOnlySurroundingsThatAreThere()
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bark, 20, 20);
        EntityModel agent = Creature();
        float side = SimulationRules.Frame.DirMaxOffset;
        Assert.IsTrue(agent.TryBeginCraft(side, out _, out CraftAmbient ambient));
        Assert.AreEqual(CraftAmbient.None, ambient, "no hearth here");

        Set(agent, "_winterApproach", 1f);
        Assert.IsTrue(agent.TryBeginCraft(-side, out _, out ambient));
        Assert.AreEqual(CraftAmbient.Frost, ambient);
        Assert.IsTrue(agent.TryBeginCraft(0f, out _, out ambient));
        Assert.AreEqual(CraftAmbient.None, ambient);
    }

    [Test]
    public void AFlawedThingServesTheHandsAndNotTheColony()
    {
        var rough = new ItemQuality(40, 1);
        EntityModel agent = Creature(ofColony: true);
        SetProperty(agent, "IsAtNest", true);
        Hold(agent, CraftFixtures.Ration, food: new FoodThing { Energy = 10f, Origin = FruitOrigin.None });
        Assert.IsTrue(agent.HoldsStorableFood);
        Hold(agent, CraftFixtures.Ration, rough, new FoodThing { Energy = 10f, Origin = FruitOrigin.None });
        Assert.AreEqual(rough, agent.Held.Quality);
        Assert.IsTrue(agent.HoldsFood);
        Assert.IsFalse(agent.HoldsStorableFood);
        agent.PackHeldFood();
        Assert.AreEqual(0f, agent.Carrying);
        Assert.IsTrue(agent.HasHeldObject);

        SetProperty(agent, "HeldObject", Material);
        Assert.IsFalse(agent.HasBuildingMaterial);
    }

    [Test]
    public void TheQualityOfTheHeldThingIsRestored()
    {
        EntityModel agent = Creature();
        var saved = new PopulationSnapshot.Agent { HeldPrefabId = CraftFixtures.Block, HeldAmount = 1, HeldFlaw = 20, HeldDefect = 3 };
        typeof(EntityModel).GetMethod("RestoreHeldObject", Private).Invoke(agent, new object[] { saved });
        Assert.AreEqual(new ItemQuality(20, 3), agent.HeldQuality);
    }

    private static CraftOutcome Outcome(int number, int match, bool made)
        => new() { Number = (byte)number, Match = (byte)match, ResultId = (ushort)(made ? 8 : 0), Units = (byte)(made ? 1 : 0), Flaw = (byte)(made && match < 95 ? 10 : 0), Defect = 1 };

    [Test]
    public void AColonyIsPaidOnceForWhatItDidNotKnow()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(.3f * r.CraftGainReward, Colony.NoteCraft(Outcome(2, 30, false), in r), 1e-5f);
        Assert.AreEqual(0f, Colony.NoteCraft(Outcome(2, 30, false), in r));
        Assert.AreEqual(.5f * r.CraftGainReward, Colony.NoteCraft(Outcome(2, 80, true), in r), 1e-5f);
        Assert.IsFalse(Colony.Recipes.Knows(2));
        Assert.AreEqual(.16f * r.CraftGainReward + r.CraftSoundReward, Colony.NoteCraft(Outcome(2, 96, true), in r), 1e-5f);
        Assert.IsTrue(Colony.Recipes.Knows(2));
        Assert.AreEqual(0f, Colony.NoteCraft(Outcome(2, 96, true), in r), "a repeat earns nothing");
        Assert.AreEqual(0f, Colony.NoteCraft(CraftOutcome.Refuse(CraftRefusal.Tired), in r));

        ColonyState heir = Colonies.Add(new float2(40f, 40f), null, 4);
        heir.AdoptRecipes(Colony, ReseedMode.CloneBest);
        Assert.AreEqual(0f, heir.NoteCraft(Outcome(2, 96, true), in r), "what came with the donor is no news");
        heir.AdoptRecipes(null, ReseedMode.Fresh);
        Assert.Greater(heir.NoteCraft(Outcome(2, 50, true), in r), 0f);
        heir.JoinRecipes(Colony);
        Assert.AreEqual(96, heir.CraftBest[2]);
    }

    [Test]
    public void AttemptsAreCountedByWhatCameOut()
    {
        Colony.Stats.RecordCraft(Outcome(2, 30, false));
        Colony.Stats.RecordCraft(Outcome(2, 80, true));
        Colony.Stats.RecordCraft(Outcome(2, 96, true));
        Colony.Stats.RecordCraft(Outcome(2, 97, true));
        Assert.AreEqual(4, Colony.Stats.CraftAttempts);
        Assert.AreEqual(1, Colony.Stats.CraftsScrap);
        Assert.AreEqual(1, Colony.Stats.CraftsFlawed);
        Assert.AreEqual(2, Colony.Stats.CraftsSound);
    }

    [Test]
    public void TheBrainIsToldOfTheAttemptAndOfAKnownMixOnly()
    {
        Lay(CraftFixtures.Rock, 22, 20);
        Lay(CraftFixtures.Bark, 20, 20);
        EntityModel agent = Creature(ofColony: true);
        Hold(agent, CraftFixtures.Rock);
        Look(agent);
        CraftSense Sense() => (CraftSense)typeof(EntityModel).GetMethod("SenseCraft", Private).Invoke(agent, new object[] { SimulationRules.Frame });

        CraftSense sense = Sense();
        Assert.AreEqual(0f, sense.Match);
        Assert.AreEqual(0f, sense.Expected, "nobody knows the recipe");
        Colony.Recipes.Learn(2);
        Assert.Greater(Sense().Expected, 0f);

        CraftMix mix = Gathered(agent);
        Assert.IsTrue(agent.TryFinishCraft(in mix, CraftAmbient.None, () => 0f, out _));
        sense = Sense();
        Assert.AreEqual(agent.LastCraft.Match * .01f, sense.Match, 1e-4f);
        Assert.AreEqual(agent.LastCraft.Error.hardness, sense.Error.hardness, 1e-4f);
        Set(agent, "_craftTime", SimulationClock.TimeD - SimulationRules.Frame.CraftMemorySeconds * .5);
        Assert.AreEqual(agent.LastCraft.Match * .005f, Sense().Match, 1e-4f);
        Set(agent, "_craftTime", SimulationClock.TimeD - SimulationRules.Frame.CraftMemorySeconds * 2.0);
        Assert.AreEqual(0f, Sense().Match);

        var frame = new VectorizerFrame
        {
            MimickedAction = -1,
            Craft = new CraftSense { Match = .1f, Error = new MaterialVector(.2f, .3f, .4f, .5f, .6f, .7f), Hearth = .8f, Frost = .9f, Expected = 1f },
        };
        float[] v = new InputVectorizer(100f, 100f).Vectorize(in frame, new double[InputVectorizer.ActionCount], TerrainSample.Invalid);
        for (int i = 0; i < InputVectorizer.CraftSlots; i++) Assert.AreEqual((i + 1) * .1f, v[InputVectorizer.CraftOffset + i], 1e-5f);
    }

    // A body whose requests are answered as the server answers a player.
    private sealed class CraftingBody : IBodyRequests
    {
        private readonly CraftFixtures _things;
        private readonly PlayerBody _body = Player(Energy);
        private double _ready;
        public readonly PlayerItemLedger Stock = new();
        public CraftOutcome Outcome;

        public CraftingBody(CraftFixtures things) => _things = things;

        public bool RequestCraft(in CraftMix mix, CraftAmbient ambient)
        {
            var place = new CraftPlace { Ambient = ambient };
            Outcome = PlayerCraft.Try(_body, Stock, Stock, _things.Registry, _things.Catalog, in mix, in place, 0d, 1f, ref _ready, () => .9f,
                in SimulationRules.Frame, out _, out _);
            return !Outcome.Refused;
        }

        public void SendMove(Vector2 direction, float speed, bool sprint) { }
        public bool RequestPlace(long cell, int objectId, byte level) => false;
        public bool RequestPickUp(long cell, byte level) => false;
        public bool RequestCourt() => false;
        public bool RequestDeposit(int objectId) => false;
        public bool RequestMark(byte kind) => false;
        public bool RequestBlueprint(long anchorCell, int blueprintId) => false;
        public bool RequestBuild() => false;
        public bool RequestRest() => false;
        public bool RequestForage() => false;
        public bool RequestFight(FightAct act, float2 aim, float held) => false;
    }

    [Test]
    public void AScriptedMindFinishesACraft()
    {
        var body = new CraftingBody(_things);
        body.Stock.Credit(_things.Item(CraftFixtures.Rock), 2);
        body.Stock.Credit(_things.Item(CraftFixtures.Bark), 1);
        CraftMix mix = CraftFixtures.Mix((CraftFixtures.Rock, 2), (CraftFixtures.Bark, 1));
        var mind = new ScriptedMind(new[] { new CreatureDecision { Act = CreatureAct.Craft, Mix = mix } });
        var senses = new CreatureSenses();
        var executor = new DecisionExecutor();
        while (!mind.Finished)
        {
            CreatureDecision decision = mind.Decide(in senses);
            executor.Execute(in decision, .02f, .1f, .1f, body);
        }

        Assert.IsTrue(body.Outcome.Made);
        Assert.AreEqual(CraftFixtures.Block, body.Outcome.ResultId);
        Assert.AreEqual(body.Outcome.Units, body.Stock.Count(_things.Item(CraftFixtures.Block), body.Outcome.Quality));
        Assert.AreEqual(0, body.Stock.Count(_things.Item(CraftFixtures.Rock)));
    }
}
