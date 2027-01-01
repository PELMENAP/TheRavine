using System;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Inventory;

[Category("Core")]
public class CraftRequestTests
{
    private const float Energy = 100f;

    private SimulationRules _rules;
    private CraftFixtures _things;
    private PlayerItemLedger _ledger;
    private double _ready;
    private float _roll;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _things = new CraftFixtures();
        _ledger = new PlayerItemLedger();
        _ledger.Credit(_things.Item(CraftFixtures.Rock), 4);
        _ledger.Credit(_things.Item(CraftFixtures.Bark), 4);
        _ledger.Credit(_things.Item(CraftFixtures.Bolete), 4);
        _ready = 0d;
        _roll = .9f;
    }

    [TearDown]
    public void TearDown()
    {
        _things.Destroy();
        TestRules.Release(_rules);
    }

    private static PlayerBody NewBody(float energy = Energy) => NewBody(energy, out _);

    private static PlayerBody NewBody(float energy, out MortalityComponent mortality)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, energy);
        stats.En = energy;
        mortality = new MortalityComponent(stats);
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, 0f, 0u, stats, mortality, null, SimulationRules.Active);
        return body;
    }

    private static CraftMix BlockMix => CraftFixtures.Mix((CraftFixtures.Rock, 2), (CraftFixtures.Bark, 1));

    private CraftOutcome Try(PlayerBody body, CraftMix mix, double now, out CraftMix returned, out float lostFood,
        CraftPlace place = default, CraftCatalog catalog = null, IItemStock stock = null, bool host = false)
    {
        Func<float> roll = () => _roll;
        return PlayerCraft.Try(body, stock ?? _ledger, host ? null : _ledger, _things.Registry, catalog ?? _things.Catalog, in mix, in place, now, 1f,
            ref _ready, roll, in SimulationRules.Frame, out returned, out lostFood);
    }

    private int Held(int id) => _ledger.Count(_things.Item(id));

    private void AssertUntouched(string what)
    {
        Assert.AreEqual(4, Held(CraftFixtures.Rock), what);
        Assert.AreEqual(4, Held(CraftFixtures.Bark), what);
        Assert.AreEqual(4, Held(CraftFixtures.Bolete), what);
        Assert.AreEqual(0, Held(CraftFixtures.Block), what);
        Assert.AreEqual(0d, _ready, what);
    }

    [Test]
    public void ARefusalLeavesStockAndEnergyAlone()
    {
        const int Plain = 20;
        _ledger.Credit(_things.Thing(Plain, 1f).InventoryItemInfo, 4);
        _things.Build();
        PlayerBody dead = NewBody(Energy, out MortalityComponent mortality);
        mortality.NoteHarm(DeathCause.Age, 0f);
        dead.Stats.Hp = 0f;
        var cold = new CraftPlace { Ambient = CraftAmbient.Hearth };
        var warmWinter = new CraftPlace { Ambient = CraftAmbient.Frost, Warmth = 1000f, Winter = 1f };
        var nowhere = new CraftPlace { Ambient = (CraftAmbient)9, Warmth = 1000f };
        CraftMix five = CraftFixtures.Mix((CraftFixtures.Rock, 5));
        CraftMix plain = CraftFixtures.Mix((Plain, 2));
        CraftMix absent = CraftFixtures.Mix((CraftFixtures.Resin, 2));

        var cases = new (CraftRefusal expected, PlayerBody body, CraftMix mix, CraftPlace place)[]
        {
            (CraftRefusal.Dead, null, BlockMix, default),
            (CraftRefusal.Dead, dead, BlockMix, default),
            (CraftRefusal.BadMix, NewBody(), default, default),
            (CraftRefusal.BadMix, NewBody(), five, default),
            (CraftRefusal.BadMix, NewBody(), BlockMix, nowhere),
            (CraftRefusal.NotMaterial, NewBody(), plain, default),
            (CraftRefusal.NoStock, NewBody(), absent, default),
            (CraftRefusal.NoAmbient, NewBody(), BlockMix, cold),
            (CraftRefusal.NoAmbient, NewBody(), BlockMix, warmWinter),
            (CraftRefusal.Tired, NewBody(CraftLaw.CostOf(3, in SimulationRules.Frame)), BlockMix, default),
        };
        foreach (var c in cases)
        {
            float before = c.body?.Stats.En ?? 0f;
            CraftOutcome outcome = Try(c.body, c.mix, 0d, out _, out float lost, c.place);
            Assert.AreEqual(c.expected, outcome.Refusal);
            Assert.AreEqual(before, c.body?.Stats.En ?? 0f, c.expected.ToString());
            Assert.AreEqual(0f, lost);
            AssertUntouched(c.expected.ToString());
        }
    }

    [Test]
    public void AFullInventoryIsRefusedBeforeTheResultIsKnown()
    {
        var kinds = new[] { SlotKind.Bag, SlotKind.Bag };
        var slots = new[]
        {
            new SerializableInventorySlot { title = _things.Item(CraftFixtures.Rock).id, amount = 4, isEmpty = false },
            new SerializableInventorySlot { title = _things.Item(CraftFixtures.Bark).id, amount = 4, isEmpty = false },
        };
        _ledger.TryDebit(_things.Item(CraftFixtures.Bolete), 4);
        IInventoryItemInfo Find(string id) => id == slots[0].title ? _things.Item(CraftFixtures.Rock) : _things.Item(CraftFixtures.Bark);
        Assert.IsTrue(_ledger.TryUpdateLayout(slots, kinds, Find));

        PlayerBody body = NewBody();
        Assert.AreEqual(CraftRefusal.NoRoom, Try(body, BlockMix, 0d, out _, out _).Refusal);
        Assert.AreEqual(Energy, body.Stats.En);
        Assert.AreEqual(4, Held(CraftFixtures.Rock));
        Assert.AreEqual(4, Held(CraftFixtures.Bark));
    }

    [Test]
    public void AFlawedUnitIsNoMaterial()
    {
        _ledger.TryDebit(_things.Item(CraftFixtures.Bark), 4);
        _ledger.Credit(_things.Item(CraftFixtures.Bark), 4, new ItemQuality(20, 3));
        Assert.AreEqual(CraftRefusal.NoStock, Try(NewBody(), BlockMix, 0d, out _, out _).Refusal);
        Assert.AreEqual(4, Held(CraftFixtures.Bark));
    }

    [Test]
    public void AnAcceptedRequestChangesTheStockOnceAndTheNextWaits()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        PlayerBody body = NewBody();
        CraftOutcome outcome = Try(body, BlockMix, 10d, out CraftMix returned, out _);

        Assert.IsTrue(outcome.Made);
        Assert.AreEqual(CraftFixtures.Block, outcome.ResultId);
        Assert.AreEqual(0, returned.TotalUnits);
        Assert.AreEqual(2, Held(CraftFixtures.Rock));
        Assert.AreEqual(3, Held(CraftFixtures.Bark));
        Assert.AreEqual(outcome.Units, _ledger.Count(_things.Item(CraftFixtures.Block), outcome.Quality));
        Assert.AreEqual(Energy - CraftLaw.CostOf(3, in r), body.Stats.En, 1e-4f);

        float left = body.Stats.En;
        double end = 10d + CraftLaw.SecondsOf(3, in r);
        Assert.AreEqual(CraftRefusal.Busy, Try(body, BlockMix, end - 0.01d, out _, out _).Refusal);
        Assert.AreEqual(2, Held(CraftFixtures.Rock));
        Assert.AreEqual(left, body.Stats.En);
        Assert.IsTrue(Try(body, BlockMix, end, out _, out _).Made);
        Assert.AreEqual(0, Held(CraftFixtures.Rock));
    }

    [Test]
    public void ScrapGivesBackWhatTheRollSparesAndCountsTheLostFood()
    {
        CraftMix scrap = CraftFixtures.Mix((CraftFixtures.Bolete, 2), (CraftFixtures.Rock, 2));
        PlayerBody body = NewBody();
        CraftOutcome outcome = Try(body, scrap, 0d, out CraftMix returned, out float lost);
        Assert.IsFalse(outcome.Refused);
        Assert.IsFalse(outcome.Made);
        Assert.Greater(outcome.Defect, 0, "scrap has a diagnosis too");
        Assert.AreEqual(0, returned.TotalUnits);
        Assert.AreEqual(2, Held(CraftFixtures.Bolete));
        Assert.AreEqual(2 * _things.Catalog.NutritionOf(CraftFixtures.Bolete), lost, 1e-4f);

        _roll = .1f;
        Try(body, scrap, 1000d, out returned, out lost);
        Assert.AreEqual(4, returned.TotalUnits);
        Assert.AreEqual(0f, lost);
        Assert.AreEqual(2, Held(CraftFixtures.Bolete));
        Assert.AreEqual(2, Held(CraftFixtures.Rock));
    }

    private CraftRefusal TakeApart(int id, ItemQuality quality, out CraftMix returned, out int number, IItemStock stock = null, bool host = false)
    {
        Func<float> roll = () => _roll;
        return PlayerCraft.TakeApart(NewBody(), stock ?? _ledger, host ? null : _ledger, _things.Registry, _things.Catalog, id, quality, roll,
            in SimulationRules.Frame, out returned, out number, out _);
    }

    [Test]
    public void AMadeThingGivesItsListBackWithTheChanceOfItsShare()
    {
        var rough = new ItemQuality(40, 1);
        _ledger.Credit(_things.Item(CraftFixtures.Block), 2);
        _ledger.Credit(_things.Item(CraftFixtures.Block), 1, rough);

        _roll = .99f;
        Assert.AreEqual(CraftRefusal.None, TakeApart(CraftFixtures.Block, ItemQuality.Sound, out CraftMix returned, out int number));
        Assert.AreEqual(2, number);
        Assert.AreEqual(1, returned.UnitsOf(CraftFixtures.Rock));
        Assert.AreEqual(5, Held(CraftFixtures.Rock));

        _roll = .61f;
        Assert.AreEqual(CraftRefusal.None, TakeApart(CraftFixtures.Block, rough, out returned, out number));
        Assert.AreEqual(2, number, "a flawed thing shows its recipe too");
        Assert.AreEqual(0, returned.TotalUnits);
        Assert.AreEqual(5, Held(CraftFixtures.Rock));
        Assert.AreEqual(1, Held(CraftFixtures.Block));
        Assert.AreEqual(1, _ledger.Count(_things.Item(CraftFixtures.Block), ItemQuality.Sound));
    }

    [Test]
    public void OnlyAnOwnedProductWithRoomForItsPartsIsTakenApart()
    {
        Assert.AreEqual(CraftRefusal.NotProduct, TakeApart(CraftFixtures.Rock, ItemQuality.Sound, out _, out int number));
        Assert.AreEqual(-1, number);
        Assert.AreEqual(CraftRefusal.NotProduct, TakeApart(60000, ItemQuality.Sound, out _, out _));
        Assert.AreEqual(CraftRefusal.NoStock, TakeApart(CraftFixtures.Block, ItemQuality.Sound, out _, out _));
        _ledger.Credit(_things.Item(CraftFixtures.Block), 1);
        Assert.AreEqual(CraftRefusal.NoStock, TakeApart(CraftFixtures.Block, new ItemQuality(5, 1), out _, out _));

        using var full = new EventDrivenInventoryProxy(1);
        var block = new DefaultItem((InventoryItemInfo)_things.Item(CraftFixtures.Block));
        block.state.amount = 1;
        Assert.IsTrue(full.TryToAdd(this, block));
        Assert.AreEqual(CraftRefusal.NoRoom, TakeApart(CraftFixtures.Block, ItemQuality.Sound, out _, out _, full, true));
        Assert.AreEqual(1, Held(CraftFixtures.Block));
        Assert.AreEqual(4, Held(CraftFixtures.Rock));
    }

    // The inventory of a host is changed by the answer alone.
    [Test]
    public void AHostIsJudgedByItsOwnInventoryAndNothingElseIsTaken()
    {
        using var proxy = new EventDrivenInventoryProxy(6);
        foreach (int id in new[] { CraftFixtures.Rock, CraftFixtures.Bark })
        {
            var item = new DefaultItem((InventoryItemInfo)_things.Item(id));
            item.state.amount = 2;
            Assert.IsTrue(proxy.TryToAdd(this, item));
        }
        Assert.IsTrue(Try(NewBody(), BlockMix, 0d, out _, out _, stock: proxy, host: true).Made);
        Assert.AreEqual(2, proxy.GetItemAmount(_things.Item(CraftFixtures.Rock).id));
        Assert.AreEqual(4, Held(CraftFixtures.Rock));
    }
}
