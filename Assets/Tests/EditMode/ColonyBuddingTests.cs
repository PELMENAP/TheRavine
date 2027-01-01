using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using Unity.Mathematics;

[Category("Core")]
public class ColonyBuddingTests
{
    private SimulationRules _rules;
    private ColonyRegistry _registry;

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).SetValue(target, value);

    private void Set(string name, object value)
    {
        SetField(_rules, name, value);
        SimulationRules.Bind(_rules);
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _registry = new ColonyRegistry();
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    [Test]
    public void FamineRestartsTheSurplusWindow()
    {
        var c = ReadyColony(out _);
        c.Nest.Storage = 1000;
        Assert.False(ColonyBudding.Sustained(c, 0, _rules));
        c.Nest.Storage = 0;
        Assert.False(ColonyBudding.Sustained(c, 10, _rules));
        c.Nest.Storage = 1000;
        Assert.False(ColonyBudding.Sustained(c, 11, _rules));
        Assert.True(ColonyBudding.Sustained(c, 11 + _rules.BudPressureSeconds, _rules));
    }

    private static TerrainSample Flat()
        => new TerrainSample(0.5f, 0f, 0f, 0f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f,
            0.25f, 0.25f, 0.25f, 0.25f, 0.5f, 0.5f, 0.5f, 0f);

    private float2 SiteAt() => new float2((_rules.QuorumMinDistance + _rules.QuorumMaxDistance) * 0.5f, 0f);

    private float SiteScoreAt(float2 site)
    {
        var t = Flat();
        return ColonyState.SiteScore(in SimulationRules.Frame, in t, 0f, math.length(site));
    }

    // A colony that satisfies every budding condition around a quorum site that beats the nest.
    private ColonyState ReadyColony(out float2 site)
    {
        Set("buddingEnabled", true);
        var colony = _registry.Add(float2.zero, null, 64);
        site = SiteAt();
        float score = SiteScoreAt(site);
        Assert.Greater(score, _rules.BuddingScoreMargin);
        colony.SetNestScore(0f);
        colony.Count((int)Caste.Worker, _rules.BuddingMinAdults);
        colony.Nest.Storage = _rules.BuddingMinStorage;
        for (int i = 0; i < _rules.QuorumSize + 1; i++) colony.VoteNestSite(site, i + 1, 1f, score);
        return colony;
    }

    [Test]
    public void ANestUnderWaterScoresZeroAndADryPlaceScoresLikeACandidateSite()
    {
        var t = Flat();
        var r = SimulationRules.Frame;
        float wet = ColonySites.Quality(in r, in t, false, 0.4f);
        Assert.AreEqual(ColonySites.Unsuitable, wet);
        var colony = _registry.Add(float2.zero, null, 8);
        colony.SetNestScore(wet);
        Assert.AreEqual(0f, colony.NestScore);
        Assert.IsTrue(colony.NestScoreKnown);

        float dry = ColonySites.Quality(in r, in t, true, 0.4f);
        Assert.AreEqual(ColonyState.TerrainSiteScore(in r, in t, 0.4f), dry, 1e-6f);
        colony.SetNestScore(dry);
        Assert.AreEqual(dry, colony.NestScore, 1e-6f);
    }

    [Test]
    public void AnArrivalAtABetterSiteVotesAndOneWithinTheMarginDoesNot()
    {
        Set("buddingEnabled", true);
        var colony = _registry.Add(float2.zero, null, 8);
        var t = Flat();
        var r = SimulationRules.Frame;
        float2 here = SiteAt();
        float score = SiteScoreAt(here);

        colony.SetNestScore(math.max(score - r.BuddingScoreMargin - 0.01f, 0f));
        Assert.Greater(score, colony.NestScore + r.BuddingScoreMargin);
        Assert.IsTrue(colony.CastSiteVote(in r, in t, here, 1, false, false, true));
        Assert.AreEqual(1, colony.Stats.SiteVotesOutsideMigrate);

        var other = _registry.Add(new float2(500f, 0f), null, 8);
        other.SetNestScore(score);
        Assert.IsFalse(other.CastSiteVote(in r, in t, other.Nest.Position + here, 2, false, false, true));
        Assert.AreEqual(0, other.Stats.SiteVotesOutsideMigrate);
    }

    [Test]
    public void AVoteOutsideMigrationNeedsTheFlagButMigrationVotesAreUnchanged()
    {
        Set("buddingEnabled", false);
        var colony = _registry.Add(float2.zero, null, 8);
        var t = Flat();
        var r = SimulationRules.Frame;
        float2 here = SiteAt();
        colony.SetNestScore(0f);
        Assert.IsFalse(colony.CastSiteVote(in r, in t, here, 1, false, false, true));
        Assert.IsTrue(colony.CastSiteVote(in r, in t, here, 2, false, true, true));
        Assert.AreEqual(0, colony.Stats.SiteVotesOutsideMigrate);
        Assert.IsFalse(colony.CastSiteVote(in r, in t, here, 3, false, true, false));
    }

    [Test]
    public void AWildColonyNeverVotes()
    {
        Set("buddingEnabled", true);
        var wild = _registry.Add(float2.zero, null, 8, true);
        var t = Flat();
        var r = SimulationRules.Frame;
        Assert.IsFalse(wild.CastSiteVote(in r, in t, SiteAt(), 1, true, true, true));
        Assert.IsFalse(ColonyBudding.CanBud(wild, 1e6, _rules, out _));
    }

    [Test]
    public void ABudFormsOnlyWhenEveryConditionHolds()
    {
        var colony = ReadyColony(out float2 site);
        double now = _rules.BuddingCooldown + 1d;
        Assert.IsTrue(ColonyBudding.CanBud(colony, now, _rules, out float2 found));
        Assert.AreEqual(site.x, found.x, 1e-3f);

        Set("buddingEnabled", false);
        Assert.IsFalse(ColonyBudding.CanBud(colony, now, _rules, out _));
        Set("buddingEnabled", true);
        Assert.IsTrue(ColonyBudding.CanBud(colony, now, _rules, out _));

        colony.Count((int)Caste.Worker, -1);
        Assert.IsFalse(ColonyBudding.CanBud(colony, now, _rules, out _));
        colony.Count((int)Caste.Worker, 1);

        colony.Nest.Storage = _rules.BuddingMinStorage - 1f;
        Assert.IsFalse(ColonyBudding.CanBud(colony, now, _rules, out _));
        colony.Nest.Storage = _rules.BuddingMinStorage;

        colony.NoteBud(now);
        Assert.IsFalse(ColonyBudding.CanBud(colony, now + 1d, _rules, out _), "the cooldown and the cleared votes");
    }

    [Test]
    public void ACrowdedColonyIsLessPickyAndBudsSooner()
    {
        var colony = ReadyColony(out float2 site);
        colony.SetNestScore(SiteScoreAt(site) - 0.5f * _rules.BuddingScoreMargin);
        double now = _rules.BuddingCooldown + 1d;
        Assert.IsFalse(ColonyBudding.CanBud(colony, now, _rules, out _));

        colony.Count((int)Caste.Worker, _rules.BuddingCrowdAdults - _rules.BuddingMinAdults);
        Assert.AreEqual(1f, colony.Crowding(in SimulationRules.Frame));
        Assert.IsTrue(ColonyBudding.CanBud(colony, now, _rules, out _));

        colony.NoteBud(now);
        for (int i = 0; i < _rules.QuorumSize + 1; i++) colony.VoteNestSite(site, i + 1, 1f, SiteScoreAt(site));
        double early = now + _rules.BuddingCooldown * _rules.BuddingCrowdCooldown;
        Assert.IsFalse(ColonyBudding.CanBud(colony, early - 1d, _rules, out _));
        Assert.IsTrue(ColonyBudding.CanBud(colony, early + 1d, _rules, out _));
    }

    [Test]
    public void ADaughterNestKeepsItsDistanceFromEveryNestAndARelocationFromTheOthers()
    {
        Set("buddingEnabled", true);
        var colony = _registry.Add(float2.zero, null, 64);
        float near = 0.5f * (_rules.QuorumMinDistance + _rules.BuddingMinDistance);
        for (int i = 0; i < _rules.QuorumSize; i++) colony.VoteNestSite(new float2(near, 0f), i + 1);
        Assert.IsFalse(colony.TryGetQuorumSite(out _), "too close to the parent for a daughter");
        Assert.IsTrue(colony.TryGetQuorumSite(out _, out _, true), "a colony may still move this far");

        var t = Flat();
        colony.SetNestScore(0f);
        Assert.IsFalse(colony.CastSiteVote(in SimulationRules.Frame, in t, new float2(near, 0f), 90, false, false, true));

        _registry.Add(new float2(near + _rules.BuddingMinDistance - 1f, 0f), null, 8);
        Assert.IsFalse(colony.TryGetQuorumSite(out _, out _, true), "another nest stands too close");
    }

    private ColonyState Colony(float x, int members)
    {
        var colony = _registry.Add(new float2(x, 0f), null, 8, arm: ColonyArm.Control, crossover: CrossoverMode.Uniform);
        for (int i = 0; i < members; i++) colony.AddMember(new EntityModel());
        return colony;
    }

    [Test]
    public void AColonyTooSmallForTooLongJoinsTheNearestOne()
    {
        var small = Colony(0f, 2);
        var near = Colony(80f, 6);
        var far = Colony(200f, 8);
        double young = small.FoundedAt + _rules.ColonyMergeGrace - 1d;
        Assert.IsNull(ColonyMerging.PickSmall(_registry, young, _rules), "a young colony is not judged");

        double old = young + 2d;
        Assert.IsNull(ColonyMerging.PickSmall(_registry, old, _rules));
        Assert.IsNull(ColonyMerging.PickSmall(_registry, old + _rules.ColonyMergeDelay - 1d, _rules));
        Assert.AreSame(small, ColonyMerging.PickSmall(_registry, old + _rules.ColonyMergeDelay, _rules));
        Assert.AreSame(near, ColonyMerging.PickTarget(_registry, small));
        Assert.AreNotSame(far, ColonyMerging.PickTarget(_registry, small));
    }

    [Test]
    public void AColonyThatGrowsBackInTimeIsNotMerged()
    {
        var colony = Colony(0f, 2);
        double now = colony.FoundedAt + _rules.ColonyMergeGrace;
        ColonyMerging.PickSmall(_registry, now, _rules);
        while (colony.MemberCount < _rules.ColonyMergeMembers) colony.AddMember(new EntityModel());
        Assert.IsNull(ColonyMerging.PickSmall(_registry, now + _rules.ColonyMergeDelay + 1d, _rules));
        Assert.IsTrue(double.IsNaN(colony.SmallSince));
    }

    [Test]
    public void TheOnlyColonyHasNobodyToJoin()
    {
        var alone = Colony(0f, 1);
        Colony(80f, 0);
        Assert.IsNull(ColonyMerging.PickTarget(_registry, alone));
        double now = alone.FoundedAt + _rules.ColonyMergeGrace;
        ColonyMerging.PickSmall(_registry, now, _rules);
        Assert.IsNull(ColonyMerging.PickSmall(_registry, now + _rules.ColonyMergeDelay + 1d, _rules));
    }

    [Test]
    public void TheBelongingsOfAMergedColonyArriveWhole()
    {
        Set("economyEnabled", true);
        var from = Colony(0f, 1);
        var to = Colony(80f, 6);
        var economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(economy.Load(null));
        economy.Bind(true);
        from.Nest.Storage = 30f;
        from.Nest.Stone = 4f;
        float food = from.Nest.Storage + to.Nest.Storage, stone = from.Nest.Stone + to.Nest.Stone;
        int a = WorldEconomy.AccountOf(from), b = WorldEconomy.AccountOf(to);
        long money = economy.Accounts.BalanceOf(a) + economy.Accounts.BalanceOf(b);
        Assert.Greater(economy.Accounts.BalanceOf(a), 0L);

        ColonyMerging.MoveBelongings(from, to, economy);

        Assert.AreEqual(0f, from.Nest.Storage);
        Assert.AreEqual(food, to.Nest.Storage, 1e-4f);
        Assert.AreEqual(stone, to.Nest.Stone, 1e-4f);
        Assert.AreEqual(0L, economy.Accounts.BalanceOf(a));
        Assert.AreEqual(money, economy.Accounts.BalanceOf(b));
        Assert.AreEqual(0, economy.Accounts.Ledger.Residual(economy.Accounts.Stock));
    }

    [Test]
    public void ASiteThatDoesNotBeatTheNestByTheMarginIsNotBudded()
    {
        var colony = ReadyColony(out float2 site);
        colony.SetNestScore(SiteScoreAt(site));
        Assert.IsFalse(ColonyBudding.CanBud(colony, _rules.BuddingCooldown + 1d, _rules, out _));
    }

    [Test]
    public void ANestWithAnUnknownScoreDoesNotBud()
    {
        var colony = ReadyColony(out _);
        colony.Found(colony.Nest.Position, null);
        Assert.IsFalse(colony.NestScoreKnown);
        Assert.IsFalse(ColonyBudding.CanBud(colony, _rules.BuddingCooldown + 1d, _rules, out _));
    }

    [Test]
    public void TheMoveFollowsTheSharesAndLeavesTheParentItsFloor()
    {
        ColonyBudding.PlanMove(30, 10, _rules, out int adults, out int juveniles);
        Assert.AreEqual((int)math.round(30 * _rules.BuddingShare), adults);
        Assert.AreEqual((int)math.round(10 * _rules.BuddingShare), juveniles);

        int floor = _rules.BuddingMinAdults / 2;
        ColonyBudding.PlanMove(floor + 1, 0, _rules, out adults, out _);
        Assert.LessOrEqual(adults, 1);
        ColonyBudding.PlanMove(floor, 0, _rules, out adults, out _);
        Assert.AreEqual(0, adults);
    }

    [Test]
    public void TheStorageSplitConservesEnergy()
    {
        var parent = _registry.Add(float2.zero, null, 8);
        var child = _registry.Add(new float2(300f, 0f), null, 8);
        parent.Nest.Storage = 100f;
        child.Nest.Storage = 7f;
        float moved = ColonyBudding.MoveStorage(parent, child, _rules.BuddingStorageShare);
        Assert.AreEqual(100f * _rules.BuddingStorageShare, moved, 1e-4f);
        Assert.AreEqual(107f, parent.Nest.Storage + child.Nest.Storage, 1e-4f);
        Assert.AreEqual(7f + moved, child.Nest.Storage, 1e-4f);
    }

    [Test]
    public void AnExtinctSlotOfTheSameArmComesBeforeANewColony()
    {
        var parent = _registry.Add(float2.zero, null, 8, arm: ColonyArm.Control, crossover: CrossoverMode.Uniform);
        var other = _registry.Add(new float2(300f, 0f), null, 8, arm: ColonyArm.Control, crossover: CrossoverMode.Uniform);
        var wrongArm = _registry.Add(new float2(600f, 0f), null, 8, arm: ColonyArm.SpeechMuted, crossover: CrossoverMode.Uniform);
        other.ExtinctSince = 50d;
        wrongArm.ExtinctSince = 10d;
        Assert.AreSame(other, ColonyBudding.PickExtinctSlot(_registry, parent));
        Assert.AreEqual(ColonyArm.SpeechMuted, wrongArm.Arm);
    }

    [Test]
    public void ANewColonyNeedsRoomAndInheritsArmAndCrossover()
    {
        Set("buddingMaxCivilColonies", 2);
        _registry.Add(float2.zero, null, 8);
        Assert.IsTrue(ColonyBudding.HasRoomForNewColony(_registry, _rules));
        var daughter = _registry.Add(new float2(300f, 0f), null, 8, arm: ColonyArm.SpeechMuted, crossover: CrossoverMode.Linked);
        Assert.AreEqual(ColonyArm.SpeechMuted, daughter.Arm);
        Assert.AreEqual(CrossoverMode.Linked, daughter.Crossover);
        Assert.IsFalse(ColonyBudding.HasRoomForNewColony(_registry, _rules));
    }

    [Test]
    public void VotesOutsideMigrationReadyABudButNeverARelocation()
    {
        Set("buddingEnabled", true);
        Set("nestRelocationEnabled", true);
        var colony = _registry.Add(float2.zero, null, 64);
        var site = SiteAt();
        float score = SiteScoreAt(site);
        for (int i = 0; i < _rules.QuorumSize; i++) colony.VoteNestSite(site, i + 1, 1f, score, false);

        Assert.IsTrue(colony.TryGetQuorumSite(out _, out _), "the bud reads every vote");
        Assert.IsFalse(colony.TryGetQuorumSite(out _, out _, true), "a relocation reads only the Migrate votes");
        colony.RefreshQuorum();
        Assert.IsFalse(colony.QuorumReady);

        for (int i = 0; i < _rules.QuorumSize; i++) colony.VoteNestSite(site, 100 + i, 1f, score, true);
        Assert.IsTrue(colony.QuorumReady, "Migrate votes still ready a relocation");
    }

    [Test]
    public void WithRelocationOffTheQuorumNeverReadiesAMoveButVotesStillCount()
    {
        Set("buddingEnabled", true);
        Set("nestRelocationEnabled", false);
        var colony = ReadyColony(out _);
        Assert.IsTrue(colony.TryGetQuorumSite(out _));
        colony.RefreshQuorum();
        Assert.IsFalse(colony.QuorumReady, "no MoveNest hint without relocation");

        Set("nestRelocationEnabled", true);
        colony.RefreshQuorum();
        Assert.IsTrue(colony.QuorumReady);
    }

    [Test]
    public void ARuntimeAddedColonyAfterTheWildOneRoundTripsThroughASave()
    {
        var wild = _registry.Add(new float2(900f, 0f), null, 8, true);
        var bud = _registry.Add(new float2(300f, 0f), null, 8, arm: ColonyArm.Control, crossover: CrossoverMode.Uniform);
        Assert.Greater(bud.Index, wild.Index);

        var snapshot = new PopulationSnapshot
        {
            Seed = 22, WorldCreated = 33, Captured = 44, LastEntityId = 90, LastColonyId = bud.ColonyId,
            Explore = true, Settlements = new System.Collections.Generic.Dictionary<long, int> { [-1] = -1, [5] = bud.ColonyId },
            Colonies = new[]
            {
                new PopulationSnapshot.Colony { Id = wild.ColonyId, X = 900, Z = 0, Arm = (byte)wild.Arm, Crossover = (byte)wild.Crossover },
                new PopulationSnapshot.Colony { Id = bud.ColonyId, Persistent = true, Far = true, Fuel = 7, PendingSeconds = 2, BuildCredit = 0.5f, X = 300, Z = 0, Storage = 12, Arm = (byte)bud.Arm, Crossover = (byte)bud.Crossover },
            },
            Agents = System.Array.Empty<PopulationSnapshot.Agent>(),
        };
        using var stream = new MemoryStream();
        PopulationRepository.Write(stream, snapshot);
        stream.Position = 0;
        var loaded = PopulationRepository.Read(stream, snapshot.Seed, snapshot.WorldCreated);
        Assert.AreEqual(2, loaded.Colonies.Length);
        Assert.AreEqual(bud.ColonyId, loaded.Colonies[1].Id);
        Assert.AreEqual(bud.ColonyId, loaded.LastColonyId);
        Assert.True(loaded.Explore && loaded.Colonies[1].Far && loaded.Colonies[1].Persistent);
        Assert.AreEqual(7, loaded.Colonies[1].Fuel);
        Assert.AreEqual(2, loaded.Colonies[1].PendingSeconds);
        Assert.AreEqual(0.5f, loaded.Colonies[1].BuildCredit);
        Assert.AreEqual(-1, loaded.Settlements[-1]);
        Assert.AreEqual(bud.ColonyId, loaded.Settlements[5]);
    }
}
