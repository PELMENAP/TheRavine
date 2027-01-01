using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

[Category("Core")]
public class PlayerForagingTests
{
    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private ColonyState _colony;
    private DigestionComponent _digestion;
    private EnergyLedger _energy;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
        _registry = new ColonyRegistry();
        _colony = _registry.Add(new float2(0f, 0f), null, 8);
        _digestion = new DigestionComponent();
        _digestion.Configure(1000f);
        _energy = new EnergyLedger();
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private static PlayerBody NewBody(ColonyState colony, float age)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, age, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        body.SetColony(colony);
        return body;
    }

    private ForageResult Forage(PlayerBody body, float2 at)
        => PlayerForaging.Try(body, _digestion, null, _registry, null, _energy, at, in SimulationRules.Frame, out _);

    [Test]
    public void AMemberEatsThePortionOfAnAgentFromItsOwnStore()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var body = NewBody(_colony, r.JuvenileTime);
        _colony.Nest.Storage = r.NestJuvenileReserve + r.NestEatPortion;
        float before = _colony.Nest.Storage;

        Assert.AreEqual(ForageResult.Store, Forage(body, _colony.Nest.Position));
        Assert.AreEqual(before - r.NestEatPortion * body.NestFoodCost, _colony.Nest.Storage, 1e-3f);
        Assert.AreEqual(before - _colony.Nest.Storage, _energy.Flows.StoreLoss, 1e-3f, "all that left the store left the stocks");
        Assert.Greater(_digestion.Stomach, 0f);
        Assert.AreEqual(1, body.Fitness.FoodEaten);
    }

    [Test]
    public void TheReserveIsKeptForTheYoung()
    {
        ref readonly var r = ref SimulationRules.Frame;
        _colony.Nest.Storage = r.NestJuvenileReserve * 0.9f;
        _colony.JuvenileCount = 1;
        Assert.AreEqual(ForageResult.KeptForYoung, Forage(NewBody(_colony, r.JuvenileTime), _colony.Nest.Position));
        Assert.AreEqual(ForageResult.Store, Forage(NewBody(_colony, 0f), _colony.Nest.Position), "the young body eats from it");
        _colony.JuvenileCount = 0;
    }

    [Test]
    public void AStrangerTakesTheBiteOfARaid()
    {
        ref readonly var r = ref SimulationRules.Frame;
        _colony.Nest.Storage = 100f;
        Assert.AreEqual(ForageResult.Raid, Forage(NewBody(null, r.JuvenileTime), _colony.Nest.Position));
        Assert.Less(_colony.Nest.Storage, 100f);
    }

    [Test]
    public void NothingIsTakenByAFullBodyOrAwayFromFood()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var body = NewBody(_colony, r.JuvenileTime);
        _colony.Nest.Storage = 0f;
        Assert.AreEqual(ForageResult.StoreEmpty, Forage(body, _colony.Nest.Position));
        _colony.Nest.Storage = 100f;
        Assert.AreEqual(ForageResult.Nothing, Forage(body, _colony.Nest.Position + new float2(_colony.Nest.Radius * 10f, 0f)));
        _digestion.Ingest(1000f);
        Assert.AreEqual(ForageResult.Full, Forage(body, _colony.Nest.Position));
        Assert.AreEqual(100f, _colony.Nest.Storage);
        Assert.AreEqual(0, body.Fitness.FoodEaten);
    }
}
