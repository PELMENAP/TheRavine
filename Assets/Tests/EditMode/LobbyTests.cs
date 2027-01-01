using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class LobbyTests
{
    private const int Toadstool = 12;
    private const int Player = -1;
    private const long FoodPrice = 4;
    private const float FoodEnergy = 20f;
    private const int Metabolism = (int)VarianceAxis.Metabolism;

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;
    private EnergyLedger _ledger;
    private WorldCodexService _codex;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        typeof(SimulationRules).GetField("economyEnabled", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, true);
        SimulationRules.Bind(_rules);
        _registry = new ColonyRegistry();
        var colony = _registry.Add(float2.zero, null, 8);
        colony.AddMember(new EntityModel());
        colony.TradeGenes = new ColonyTradeGenes { MoneyReserve = 0f, PriceTolerance = 1f };
        colony.Nest.Storage = 100f;
        _economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(_economy.Load(null));
        _economy.Bind(true);
        _economy.Join(Player, 100, 0);
        _ledger = new EnergyLedger();
        _codex = new WorldCodexService(_rules, _ledger, new EntityCodexPurse(_registry, new List<EntityModel>()));
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private ColonyState Colony => _registry[0];
    private long PlayerMoney => _economy.Accounts.BalanceOf(Player);
    private long Treasury => _economy.Accounts.BalanceOf(WorldEconomy.AccountOf(Colony));

    private static float[] Raise(float value)
    {
        var delta = new float[(int)VarianceAxis.Count];
        delta[Metabolism] = value;
        return delta;
    }

    private LobbyResult Offer(LobbyAction action, long offer, out int lawId, out CodexError error, int target = 0, float energy = 0f,
        ColonyState colony = null, int payer = Player, long foodPrice = FoodPrice)
        => Lobby.TryOffer(_economy, _codex, colony ?? Colony, payer, action, target, Raise(0.1f), energy, offer, foodPrice, FoodEnergy,
            _rules, out _, out lawId, out error);

    [Test]
    public void TheColonyAsksTheFoodPriceOfTheEnergyPlusItsMargin()
    {
        Assert.AreEqual(2, Lobby.Price(5f, FoodPrice, FoodEnergy, 1f));
        Assert.AreEqual(1, Lobby.Price(1f, FoodPrice, FoodEnergy, 0f), "a fraction of a coin is a coin");
        Assert.AreEqual(0, Lobby.Price(0f, FoodPrice, FoodEnergy, 1f));
        Assert.AreEqual(_rules.GoodAt(_rules.EconomyGoodIndex(Toadstool)).basePrice,
            Lobby.FoodPrice(_economy, _rules, id => id == Toadstool));
        Assert.AreEqual(0, Lobby.FoodPrice(_economy, _rules, _ => false));
    }

    [Test]
    public void AnAcceptedOfferMakesTheColonyTheAuthorAndIsBookedInBothLedgers()
    {
        float cost = _rules.CodexProposeCost;
        Assert.AreEqual(LobbyResult.Accepted, Offer(LobbyAction.Propose, 10, out int lawId, out _));

        Assert.IsTrue(_codex.TryGetLaw(lawId, out var law));
        Assert.AreEqual(CodexAuthor.ForColony(Colony.ColonyId), law.Author);
        Assert.AreEqual(100f - cost, Colony.Nest.Storage, 1e-4f);
        Assert.AreEqual(cost, _ledger.Flows.Codex, 1e-4f);
        Assert.AreEqual(90, PlayerMoney);
        Assert.AreEqual(_rules.ColonyStartMoney + 10, Treasury);
        Assert.AreEqual(10, _economy.Accounts.Ledger.Moved(MoneyReason.Lobby));
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));

        float support = law.Support;
        Assert.AreEqual(LobbyResult.Accepted, Offer(LobbyAction.Support, 10, out _, out _, lawId, 20f));
        Assert.IsTrue(_codex.TryGetLaw(lawId, out law));
        Assert.Greater(law.Support, support);
        Assert.AreEqual(LobbyResult.Accepted, Offer(LobbyAction.Oppose, 10, out _, out _, Metabolism, 20f));
        Assert.Greater(_codex.Opposition[Metabolism], 0f);
        Assert.AreEqual(100f - cost - 40f, Colony.Nest.Storage, 1e-4f);
        Assert.AreEqual(70, PlayerMoney);
    }

    [Test]
    public void ARefusedOfferMovesNeitherMoneyNorEnergy()
    {
        Assert.AreEqual(LobbyResult.NoColony, Lobby.TryOffer(_economy, _codex, null, Player, LobbyAction.Propose, 0, Raise(0.1f), 0f,
            10, FoodPrice, FoodEnergy, _rules, out _, out _, out _));
        Assert.AreEqual(LobbyResult.NotReady, Offer(LobbyAction.Propose, 10, out _, out _, foodPrice: 0));
        Assert.AreEqual(LobbyResult.BadRequest, Offer(LobbyAction.Propose, 0, out _, out _));
        Assert.AreEqual(LobbyResult.BadRequest, Offer(LobbyAction.Propose, 10, out _, out _, payer: WorldEconomy.AccountOf(Colony)));
        Assert.AreEqual(LobbyResult.BadRequest, Offer(LobbyAction.Support, 10, out _, out _, 1, float.NaN));
        Assert.AreEqual(LobbyResult.OfferTooLow, Offer(LobbyAction.Propose, 1, out _, out _));
        Assert.AreEqual(LobbyResult.NoMoney, Offer(LobbyAction.Propose, 101, out _, out _));
        Assert.AreEqual(LobbyResult.StorageTooLow, Offer(LobbyAction.Support, 90, out _, out _, 1, 90f));
        Assert.AreEqual(LobbyResult.Refused, Offer(LobbyAction.Support, 10, out int lawId, out var error, 999, 20f));
        Assert.AreEqual(CodexError.NoSuchLaw, error);
        Assert.AreEqual(0, lawId);

        Assert.AreEqual(100, PlayerMoney);
        Assert.AreEqual(_rules.ColonyStartMoney, Treasury);
        Assert.AreEqual(100f, Colony.Nest.Storage);
        Assert.AreEqual(0f, _ledger.Flows.Codex);
        Assert.AreEqual(0, _codex.LawCount);
        Assert.AreEqual(0, _economy.Accounts.Ledger.Moved(MoneyReason.Lobby));
    }
}
