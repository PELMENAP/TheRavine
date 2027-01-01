using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class KnowledgeTradeTests
{
    private sealed class Lessons : ILessonWorld
    {
        public readonly Dictionary<int, float2> At = new();
        public readonly Dictionary<(int, int), float> Levels = new();

        public int SkillCount => 64;
        public bool TryPosition(int account, out float2 position) => At.TryGetValue(account, out position);
        public float Level(int account, int skill) => Levels.TryGetValue((account, skill), out float level) ? level : 0f;
        public bool CanLearn(int account, int skill) => true;

        public int Nearby(float2 position, float radius, int[] accounts)
        {
            int n = 0;
            foreach (var body in At)
                if (n < accounts.Length && CodexAuthor.IsEntity(body.Key) && math.distance(body.Value, position) <= radius) accounts[n++] = body.Key;
            return n;
        }
    }

    private sealed class Places : INewsWorld
    {
        public bool There = true;
        public bool Seen;
        public bool Holds(NewsKind kind, float2 position) => There;
        public bool Visited(int buyer, float2 position, float radius) => Seen;
    }

    private const int Creature = 5;
    private const int Master = 6;
    private static readonly int Player = CodexAuthor.ForPlayer(1);
    private static readonly int Other = CodexAuthor.ForPlayer(2);
    private static readonly float2 Place = new(30f, 40f);

    private SimulationRules _rules;
    private MoneyAccounts _accounts;
    private LessonBook _book;
    private Lessons _lessons;
    private NewsMarket _news;
    private Places _places;

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        Set("economyEnabled", true);
        Set("knowledgeTradeEnabled", true);
        _accounts = new MoneyAccounts();
        foreach (int id in new[] { Creature, Master, Player, Other }) _accounts.Mint(id, 100);
        _lessons = new Lessons();
        foreach (int id in new[] { Creature, Master, Player }) _lessons.At[id] = float2.zero;
        _lessons.Levels[(Master, 1)] = 5f;
        _book = new LessonBook(_accounts, _rules) { World = _lessons };
        _places = new Places();
        _news = new NewsMarket(_accounts, _rules) { World = _places };
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private long Balance(int id) => _accounts.BalanceOf(id);
    private void Conserved() => Assert.AreEqual(0, _accounts.Ledger.Residual(_accounts.Stock));

    private void Buy(int student, int teacher, int skill)
        => Assert.AreEqual(DealResult.Ok, _book.Buy(student, teacher, skill, 0d, out _, out _));

    [Test]
    public void ALessonPaysForTheTimeSpentTogetherAndReturnsTheRest()
    {
        Buy(Player, Master, 1);
        Assert.AreEqual(80, Balance(Player));
        Assert.AreEqual(20, _book.Refundable(Player));

        _book.Step(0d);
        _book.Step(_rules.LessonSeconds * 0.5);
        Assert.AreEqual(110, Balance(Master));

        _book.Close(Master);
        Assert.AreEqual(0, _book.Count);
        Assert.AreEqual(90, Balance(Player));
        Conserved();
    }

    [Test]
    public void TimeApartIsNeitherTaughtNorPaid()
    {
        Buy(Player, Master, 1);
        _book.Step(0d);

        _lessons.At[Master] = new float2(_rules.LessonRadius * 3f, 0f);
        _book.Step(20d);
        Assert.IsFalse(_book.TryBonus(Player, out _, out _));
        Assert.AreEqual(100, Balance(Master));

        _lessons.At[Master] = float2.zero;
        _book.Step(40d);
        Assert.IsTrue(_book.TryBonus(Player, out int skill, out float cap));
        Assert.AreEqual(1, skill);
        Assert.AreEqual(4f, cap);
        Assert.AreEqual(100, Balance(Master));
    }

    [Test]
    public void ALessonLearnedToTheEndRaisesTheCreatureTeachersPrice()
    {
        long first = _book.PriceOf(Master, 1);
        Buy(Player, Master, 1);
        _book.Step(0d);
        _book.Step(_rules.LessonSeconds);

        Assert.AreEqual(0, _book.Count);
        Assert.AreEqual(100 + first, Balance(Master));
        Assert.AreEqual(1, _book.RecordOf(Master));
        Assert.Greater(_book.PriceOf(Master, 1), first);
    }

    [Test]
    public void APlayerSetsItsOwnPriceAndACreatureBuysTheLargestGapItCanAfford()
    {
        _lessons.Levels[(Player, 2)] = 9f;
        Assert.AreEqual(0, _book.PriceOf(Player, 2));
        Assert.AreEqual(DealResult.Ok, _book.Offer(Player, 2, 500));
        Assert.AreEqual(500, _book.PriceOf(Player, 2));

        Assert.IsTrue(_book.BuyBest(Creature, Balance(Creature), 0d));
        Assert.AreEqual(1, _book.At(0).Skill);
        _book.Close(Master);

        Assert.AreEqual(DealResult.Ok, _book.Offer(Player, 2, 30));
        Assert.IsTrue(_book.BuyBest(Creature, Balance(Creature), 0d));
        Assert.AreEqual(Player, _book.At(0).Teacher);
    }

    [Test]
    public void ALessonIsRefusedWithoutReachGapOrMoney()
    {
        Assert.AreEqual(DealResult.OwnDeal, _book.Buy(Master, Master, 1, 0d, out _, out _));
        Assert.AreEqual(DealResult.NotEligible, _book.Buy(Player, Master, 0, 0d, out _, out _));
        _lessons.Levels[(Player, 1)] = 4f;
        Assert.AreEqual(DealResult.NotEligible, _book.Buy(Player, Master, 1, 0d, out _, out _));
        _lessons.At[Creature] = new float2(_rules.LessonRadius * 3f, 0f);
        Assert.AreEqual(DealResult.TooFar, _book.Buy(Creature, Master, 1, 0d, out _, out _));
        _lessons.Levels[(Player, 1)] = 0f;
        _accounts.TryTransfer(Player, Other, 90, MoneyReason.Trade);
        Assert.AreEqual(DealResult.NoMoney, _book.Buy(Player, Master, 1, 0d, out _, out _));
        Assert.AreEqual(0, _book.Count);
    }

    [Test]
    public void ExtraExperienceNeedsOwnActionsStopsAtTheCapAndIsTheSameForEveryone()
    {
        var atlas = SkillAtlas.BuildDefault();
        var topology = SkillGraphTopology.Create(atlas, float4.zero);
        var store = new SkillGraphStore(2, atlas.Count);
        try
        {
            // A source whose skill a body born next to it can learn.
            var source = default(SkillAtlas.XpSource);
            bool found = false;
            for (int i = 0; i < atlas.XpSourceCount && !found; i++)
            {
                source = atlas.XpSourceAt(i);
                for (int row = 0; row < 2; row++)
                {
                    store.Reset(row, (float2)atlas.PositionOf(source.Skill), topology, atlas);
                    store.SetColony(row, 0);
                }
                found = store.CanLearn(0, source.Skill, topology);
            }
            Assert.IsTrue(found);
            store.PublishColony(0, topology);
            _lessons.Levels[(Master, source.Skill)] = 3f;
            Buy(Player, Master, source.Skill);

            Assert.AreEqual(0f, store.Level(0, source.Skill), "a lesson alone gives nothing");

            ref readonly var frame = ref SimulationRules.Frame;
            LessonXp.Apply(_book, Player, store, 0, source.Action, 0f, topology, atlas, in frame);
            Assert.Greater(store.Level(0, source.Skill), 0f);
            float once = store.Level(0, source.Skill);

            _book.Close(Player);
            Buy(Creature, Master, source.Skill);
            LessonXp.Apply(_book, Creature, store, 1, source.Action, 0f, topology, atlas, in frame);
            Assert.AreEqual(once, store.Level(1, source.Skill), 1e-6f);

            for (int i = 0; i < 20_000; i++) LessonXp.Apply(_book, Creature, store, 1, source.Action, 0f, topology, atlas, in frame);
            Assert.LessOrEqual(store.Level(1, source.Skill), 2f);
            Assert.GreaterOrEqual(store.Level(1, source.Skill), once);
        }
        finally
        {
            store.Dispose();
            topology.Dispose();
            Object.DestroyImmediate(atlas);
        }
    }

    [Test]
    public void LessonRecordsAreRestoredAndAnInvalidListIsDropped()
    {
        Assert.IsTrue(_book.RestoreRecords(new[] { Master }, new[] { 3 }));
        _book.CaptureRecords(out int[] teachers, out int[] counts);
        CollectionAssert.AreEqual(new[] { Master }, teachers);
        CollectionAssert.AreEqual(new[] { 3 }, counts);

        Assert.IsFalse(_book.RestoreRecords(new[] { Player }, new[] { 3 }));
        Assert.IsFalse(_book.RestoreRecords(new[] { Master }, null));
        Assert.AreEqual(0, _book.RecordOf(Master));
    }

    private int Post(int seller, long price = 20, float2 place = default)
    {
        Assert.AreEqual(DealResult.Ok, _news.Post(seller, NewsKind.Food, place.Equals(default) ? Place : place, price, 0d, out int id));
        return id;
    }

    private void Sell(int offer, int buyer = 0)
        => Assert.AreEqual(DealResult.Ok, _news.Buy(buyer == 0 ? Player : buyer, offer, 0d, out _, out _));

    private void Look(bool there, double now = 1d)
    {
        _places.Seen = true;
        _places.There = there;
        _news.Step(now);
    }

    [Test]
    public void AConfirmedClaimPaysTheSecondHalfAndRaisesTrust()
    {
        Sell(Post(Other));
        Assert.AreEqual(110, Balance(Other));
        Assert.AreEqual(10, _news.Refundable(Player));

        Look(true);

        Assert.AreEqual(120, Balance(Other));
        Assert.AreEqual(80, Balance(Player));
        Assert.Greater(_news.Trust(Other), NewsMarket.Neutral);
        Assert.AreEqual(1, _news.Confirmed);
        Conserved();
    }

    [Test]
    public void AFalseClaimCostsMoreTrustThanAnEatenOne()
    {
        _places.There = false;
        Sell(Post(Other));
        Look(false);
        float liar = _news.Trust(Other);
        Assert.AreEqual(90, Balance(Player));
        Assert.AreEqual(110, Balance(Other));

        _places.There = true;
        _places.Seen = false;
        Sell(Post(Master), Creature);
        Look(false);

        Assert.AreEqual(90, Balance(Creature));
        Assert.Less(_news.Trust(Master), NewsMarket.Neutral);
        Assert.Less(liar, _news.Trust(Master));
        Assert.AreEqual(2, _news.Refuted);
        Conserved();
    }

    [Test]
    public void AnUncheckedClaimReturnsTheSecondHalfAndKeepsTrust()
    {
        Sell(Post(Other));

        _news.Step(_rules.NewsCheckSeconds + 1d);

        Assert.AreEqual(90, Balance(Player));
        Assert.AreEqual(NewsMarket.Neutral, _news.Trust(Other));
        Assert.AreEqual(1, _news.Unchecked);
        Conserved();
    }

    [Test]
    public void OnePlaceIsSoldToOneBuyerOnce()
    {
        int first = Post(Other);
        Sell(first);

        Assert.AreEqual(DealResult.AlreadyKnown, _news.Buy(Player, first, 1d, out _, out _));
        Assert.AreEqual(DealResult.AlreadyKnown, _news.Buy(Player, Post(Master, 20, Place + 1f), 1d, out _, out _));
        Assert.AreEqual(DealResult.OwnDeal, _news.Buy(Other, first, 1d, out _, out _));
        Sell(first, Creature);
    }

    [Test]
    public void TrustDriftsBackToNeutral()
    {
        _news.SetTrust(Other, 0.9f);
        _news.Step(0d);

        _news.Step(10d * _rules.NewsTrustTau);

        Assert.AreEqual(NewsMarket.Neutral, _news.Trust(Other), 0.01f);
    }

    [Test]
    public void ASellerThatLeavesReturnsTheSecondHalf()
    {
        Sell(Post(Other));

        _news.Close(Other);

        Assert.AreEqual(90, Balance(Player));
        Assert.AreEqual(0, _news.SaleCount);
        Assert.AreEqual(0, _news.OfferCount);
        Conserved();
    }

    [Test]
    public void AColonySellsItsBoardAndBuysByNeed()
    {
        var registry = new ColonyRegistry();
        try
        {
            var seller = registry.Add(float2.zero, null, 8);
            var buyer = registry.Add(new float2(500f, 0f), null, 8);
            buyer.TradeGenes = new ColonyTradeGenes { PriceTolerance = 1f };
            int account = WorldEconomy.AccountOf(buyer);
            _accounts.Mint(account, 100);
            seller.Pois.Offer(Place, 20f, 0f);

            _news.TradeFor(seller, 0f, 0, 0d);
            _news.TradeFor(buyer, 0f, 100, 0d);
            Assert.AreEqual(1, _news.OfferCount);
            Assert.AreEqual(0, _news.SaleCount, "no need, no purchase");

            _news.TradeFor(buyer, 1f, 100, 0d);

            Assert.AreEqual(1, _news.SaleCount);
            Assert.IsTrue(buyer.Pois.Has(Place, 1f));
            Assert.AreEqual(100 - _rules.NewsColonyPrice, _accounts.BalanceOf(account));
        }
        finally
        {
            registry.Dispose();
        }
    }

    [Test]
    public void TrustStaysWithAPlayerBetweenSessionsAndSaves()
    {
        var registry = new ColonyRegistry();
        try
        {
            var economy = new WorldEconomy(registry, _rules);
            economy.Load(null);
            economy.Join(Player, 0, -1, "ann");
            economy.News.SetTrust(Player, 0.8f);
            economy.Leave(Player);
            Assert.AreEqual(NewsMarket.Neutral, economy.News.Trust(Player));

            var loaded = new WorldEconomy(registry, _rules);
            Assert.IsTrue(loaded.Load(economy.Capture().Clone()));
            loaded.Join(Other, 0, -1, "ann");

            Assert.AreEqual(0.8f, loaded.News.Trust(Other), 1e-6f);
        }
        finally
        {
            registry.Dispose();
        }
    }

    [Test]
    public void APaidPredictionIsPaidInFullOnlyWhenAccepted()
    {
        Assert.AreEqual(DealResult.Ok, _news.BuyTeaching(Creature, Master, 0d));
        Assert.AreEqual(DealResult.Full, _news.BuyTeaching(Creature, Other, 0d));
        _news.ResolveTeaching(Creature, true);
        Assert.AreEqual(90, Balance(Creature));
        Assert.AreEqual(110, Balance(Master));

        Assert.AreEqual(DealResult.Ok, _news.BuyTeaching(Creature, Master, 0d));
        _news.ResolveTeaching(Creature, false);
        Assert.AreEqual(85, Balance(Creature));
        Assert.AreEqual(115, Balance(Master));

        Assert.AreEqual(DealResult.Ok, _news.BuyTeaching(Creature, Master, 0d));
        _news.Step(_rules.PredictionSeconds + 1d);
        Assert.AreEqual(80, Balance(Creature));
        Conserved();
    }

    [Test]
    public void TheSearchReportsItsVerdictOnAPaidTeachingOnly()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var system = new KnowledgeSystem(3);
        var rng = new System.Random(4);
        var x = new float[KnowledgeSystem.Features];
        float now = 0f;
        for (int t = 0; t < 300; t++)
        {
            for (int k = 0; k < x.Length; k++) x[k] = (float)rng.NextDouble();
            for (int row = 0; row < 2; row++) system.Push(row == 0 ? 0 : 2, x, 2f * x[4] - 1f);
            system.Push(1, x, 2f * x[4] - 1f);
            for (int s = 0; s < 20; s++) system.Search(0, now += r.KnowledgeSearchInterval, in r);
        }

        Assert.IsTrue(system.Teach(0, 1, in r, true));
        Assert.IsFalse(system.Teach(0, 1, in r), "a free teaching waits for the paid one");
        Assert.IsFalse(system.TryTakeVerdict(1, out _));
        system.Search(1, now + 100f, in r);

        Assert.IsTrue(system.TryTakeVerdict(1, out _));
        Assert.IsFalse(system.TryTakeVerdict(1, out _));

        Assert.IsTrue(system.Teach(0, 2, in r));
        system.Search(2, now + 100f, in r);
        Assert.IsFalse(system.TryTakeVerdict(2, out _));
    }
}
