using System;
using System.IO;
using System.Reflection;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;

[Category("Core")]
public class PlayerLineageTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static void SetRule(SimulationRules rules, string field, object value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, value);
        SimulationRules.Bind(rules);
    }

    private sealed class Fake : IBreeder
    {
        public int EntityId { get; set; }
        public ColonyState Colony { get; set; }
        public bool IsWild => false;
        public bool IsAvailable { get; set; } = true;
        public bool Accounted => true;
        public Vector3 Position { get; set; }
        public StatsComponent Stats { get; } = new();
        public VirologyComponent Virology => null;
        public GeneticParameters Genes => default;
        public uint MateLoci => 0u;
        public ulong LineageId => 0UL;
        public float SelectionFitness { get; set; }
        public bool IsCourting { get; set; }
        public float ReproduceEnergyCost => 1f;
        public float ReproduceHealthCost => 1f;
        public float DetectionRadius => 10f;

        public Fake(float energyFraction)
        {
            Stats.FillComponent(100f, 100f);
            Stats.En = 100f * energyFraction;
        }
    }

    private static PlayerBody NewBody(float age, out StatsComponent stats, out MortalityComponent mortality)
        => NewBody(age, GeneticParameters.Neutral, out stats, out mortality);

    private static PlayerBody NewBody(float age, in GeneticParameters genes, out StatsComponent stats, out MortalityComponent mortality)
    {
        stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        mortality = new MortalityComponent(stats);
        var body = new PlayerBody();
        body.Configure(in genes, age, 0u, stats, mortality, null, SimulationRules.Active);
        return body;
    }

    [Test]
    public void BodyPastItsMaxAgeDiesOfAgeAndAYoungBodyDoesNot()
    {
        var genes = GeneticParameters.Neutral;
        var young = NewBody(0f, in genes, out var youngStats, out var youngMortality);
        Assert.IsFalse(young.StepAge(1f, in SimulationRules.Frame));
        Assert.IsFalse(youngMortality.IsDead);
        Assert.Greater(youngStats.Hp, 0f);

        var aged = NewBody(young.MaxAge + 1f, in genes, out var agedStats, out var agedMortality);
        Assert.IsTrue(aged.StepAge(1f, in SimulationRules.Frame));
        Assert.IsTrue(agedMortality.IsDead);
        Assert.AreEqual(DeathCause.Age, agedMortality.Cause);
        Assert.AreEqual(0f, agedStats.Hp);
    }

    [Test]
    public void ABlowOfACreatureWoundsAndKillsThePlayerBody()
    {
        var body = NewBody(0f, out var stats, out var mortality);
        float full = stats.Hp;
        float taken = body.TakeHit(10f, null, false, in SimulationRules.Frame);
        Assert.Greater(taken, 0f);
        Assert.AreEqual(full - taken, stats.Hp, 1e-3f);
        Assert.IsFalse(mortality.IsDead);

        body.TakeHit(full * 10f, null, false, in SimulationRules.Frame);
        Assert.IsTrue(mortality.IsDead);
        Assert.AreEqual(DeathCause.Killed, mortality.Cause);
        Assert.AreEqual(0f, body.TakeHit(0f, null, false, in SimulationRules.Frame));
    }

    [Test]
    public void AGrowingBodyPaysLessUpkeepAndAGrownOneAllOfIt()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(r.JuvenileUpkeepMul, CreatureCore.GrowthUpkeepMul(0f, in r), 1e-5f);
        Assert.AreEqual(1f, CreatureCore.GrowthUpkeepMul(r.JuvenileTime, in r), 1e-5f);
        Assert.AreEqual(1f, CreatureCore.GrowthUpkeepMul(r.JuvenileTime * 10f, in r), 1e-5f);
        Assert.Less(NewBody(0f, out _, out _).UpkeepMul(in r), NewBody(r.JuvenileTime, out _, out _).UpkeepMul(in r));
    }

    [Test]
    public void BodyAndCreatureCoreShareTheAgingFormulas()
    {
        var genes = GeneticParameters.Neutral;
        var body = NewBody(0f, in genes, out _, out _);
        float maxAge = CreatureCore.MaxAge(in genes, SimulationRules.Active.BaseMaxAge);
        Assert.AreEqual(maxAge, SimulationRules.Active.BaseMaxAge * genes.MaxAgeMul, 1e-3f);
        Assert.Greater(maxAge, 0f);
        Assert.AreEqual(0.5f, CreatureCore.AgeFraction(maxAge * 0.5f, maxAge), 1e-5f);

        var aged = NewBody(maxAge, in genes, out _, out _);
        float s0 = CreatureCore.Senescence(0f, in SimulationRules.Frame);
        float s1 = CreatureCore.Senescence(1f, in SimulationRules.Frame);
        Assert.GreaterOrEqual(s1, s0);
        Assert.AreEqual(CreatureCore.Senescence(aged.AgeFraction, in SimulationRules.Frame), aged.Senescence, 1e-5f);
        Assert.LessOrEqual(aged.SpeedMul(in SimulationRules.Frame), body.SpeedMul(in SimulationRules.Frame) + 1e-5f);
    }

    [Test]
    public void ConsentNeedsCourtingAndEnergyAndCanBeSwitchedOff()
    {
        var frame = SimulationRules.Frame;
        float above = SimulationRules.Active.MateConsentMinEnergy + 0.1f;
        float below = SimulationRules.Active.MateConsentMinEnergy - 0.1f;
        Assert.IsTrue(CreatureCore.AcceptsMate(true, above, in frame));
        Assert.IsFalse(CreatureCore.AcceptsMate(false, above, in frame));
        Assert.IsFalse(CreatureCore.AcceptsMate(true, below, in frame));

        SetRule(_rules, "mateConsentEnabled", false);
        Assert.IsTrue(CreatureCore.AcceptsMate(false, 0f, in SimulationRules.Frame));
    }

    [Test]
    public void TournamentOnlyPicksConsentingCandidatesAndReportsDecline()
    {
        var self = new Fake(1f);
        var willing = new Fake(1f) { IsCourting = true, SelectionFitness = 1f };
        var reluctant = new Fake(1f) { IsCourting = false, SelectionFitness = 100f };
        var tired = new Fake(0f) { IsCourting = true, SelectionFitness = 100f };
        var pool = new IBreeder[] { willing, reluctant, tired };
        bool pickedWilling = false;
        for (uint seed = 1; seed < 200; seed++)
        {
            var rng = new XorShift32(seed);
            var best = EvolutionService.TournamentPick(self, pool, pool.Length, in SimulationRules.Frame, ref rng, out bool declined);
            Assert.AreNotSame(reluctant, best);
            Assert.AreNotSame(tired, best);
            if (best == willing) { pickedWilling = true; Assert.IsFalse(declined); }
            else Assert.IsTrue(declined);
        }
        Assert.IsTrue(pickedWilling);

        var none = new IBreeder[] { reluctant, tired };
        var seeded = new XorShift32(7);
        Assert.IsNull(EvolutionService.TournamentPick(self, none, none.Length, in SimulationRules.Frame, ref seeded, out bool noneDeclined));
        Assert.IsTrue(noneDeclined);

        var empty = new XorShift32(3);
        Assert.IsNull(EvolutionService.TournamentPick(self, none, 0, in SimulationRules.Frame, ref empty, out bool emptyDeclined));
        Assert.IsFalse(emptyDeclined);
    }

    [Test]
    public void TournamentNeverMissesTheOnlyConsentingCandidate()
    {
        var registry = new ColonyRegistry();
        try
        {
            var home = registry.Add(new float2(0f, 0f), null, 8);
            var other = registry.Add(new float2(500f, 0f), null, 8);
            var self = new Fake(1f) { Colony = home };
            var willing = new Fake(1f) { Colony = home, IsCourting = true, SelectionFitness = 1f };
            var pool = new IBreeder[12];
            pool[0] = self;
            pool[1] = willing;
            for (int i = 2; i < 7; i++) pool[i] = new Fake(1f) { Colony = home, IsCourting = false, SelectionFitness = 50f };
            for (int i = 7; i < 10; i++) pool[i] = new Fake(1f) { Colony = other, IsCourting = true, SelectionFitness = 90f };
            pool[10] = new Fake(0f) { Colony = home, IsCourting = true, SelectionFitness = 70f };
            pool[11] = new Fake(1f) { Colony = home, IsCourting = true, IsAvailable = false, SelectionFitness = 80f };
            var before = (IBreeder[])pool.Clone();

            for (uint seed = 1; seed <= 200; seed++)
            {
                var rng = new XorShift32(seed);
                var best = EvolutionService.TournamentPick(self, pool, pool.Length, in SimulationRules.Frame, ref rng, out bool declined);
                Assert.AreSame(willing, best, $"seed {seed}");
                Assert.IsFalse(declined, $"seed {seed}");
            }
            CollectionAssert.AreEqual(before, pool);
        }
        finally
        {
            registry.Dispose();
        }
    }

    [Test]
    public void DeclineNeedsASameColonyCandidateWhoRefuses()
    {
        var registry = new ColonyRegistry();
        try
        {
            var home = registry.Add(new float2(0f, 0f), null, 8);
            var other = registry.Add(new float2(500f, 0f), null, 8);
            var self = new Fake(1f) { Colony = home };
            var reluctant = new Fake(1f) { Colony = home, IsCourting = false };
            var tired = new Fake(0f) { Colony = home, IsCourting = true };
            var stranger = new Fake(1f) { Colony = other, IsCourting = true };

            var refusing = new IBreeder[] { self, reluctant, tired, stranger };
            var alone = new IBreeder[] { self, stranger, stranger };
            for (uint seed = 1; seed <= 50; seed++)
            {
                var rng = new XorShift32(seed);
                Assert.IsNull(EvolutionService.TournamentPick(self, refusing, refusing.Length, in SimulationRules.Frame, ref rng, out bool declined));
                Assert.IsTrue(declined, $"seed {seed}");

                rng = new XorShift32(seed);
                Assert.IsNull(EvolutionService.TournamentPick(self, alone, alone.Length, in SimulationRules.Frame, ref rng, out declined));
                Assert.IsFalse(declined, $"seed {seed}");
            }
        }
        finally
        {
            registry.Dispose();
        }
    }

    [Test]
    public void TournamentKeepsSelectionPressureAmongConsentingCandidates()
    {
        var self = new Fake(1f);
        var weak = new Fake(1f) { IsCourting = true, SelectionFitness = 1f };
        var strong = new Fake(1f) { IsCourting = true, SelectionFitness = 2f };
        var pool = new IBreeder[] { weak, strong };

        SetRule(_rules, "tournamentSize", 1);
        bool weakPicked = false, strongPicked = false;
        for (uint seed = 1; seed <= 200; seed++)
        {
            var rng = new XorShift32(seed);
            var best = EvolutionService.TournamentPick(self, pool, pool.Length, in SimulationRules.Frame, ref rng, out _);
            weakPicked |= ReferenceEquals(best, weak);
            strongPicked |= ReferenceEquals(best, strong);
        }
        Assert.IsTrue(weakPicked && strongPicked);

        SetRule(_rules, "tournamentSize", 3);
        int strongWins = 0;
        for (uint seed = 1; seed <= 200; seed++)
        {
            var rng = new XorShift32(seed);
            if (ReferenceEquals(EvolutionService.TournamentPick(self, pool, pool.Length, in SimulationRules.Frame, ref rng, out _), strong)) strongWins++;
        }
        Assert.Greater(strongWins, 100);
    }

    [Test]
    public void ConsentSwitchRestoresTheOldTournament()
    {
        SetRule(_rules, "mateConsentEnabled", false);
        var self = new Fake(1f);
        var reluctant = new Fake(0f) { IsCourting = false, SelectionFitness = 5f };
        var pool = new IBreeder[] { reluctant };
        var rng = new XorShift32(11);
        Assert.AreSame(reluctant, EvolutionService.TournamentPick(self, pool, 1, in SimulationRules.Frame, ref rng, out bool declined));
        Assert.IsFalse(declined);
    }

    [Test]
    [Category("Performance")]
    public void TournamentAllocatesNothing()
    {
        var self = new Fake(1f);
        var pool = new IBreeder[] { new Fake(1f) { IsCourting = true }, new Fake(1f) { IsCourting = true } };
        var rng = new XorShift32(5);
        AllocationAssert.Zero(() =>
        {
            EvolutionService.TournamentPick(self, pool, pool.Length, in SimulationRules.Frame, ref rng, out _);
        }, 64, "EvolutionService.TournamentPick");
    }

    [Test]
    public void DeclinedChoiceBecomesAnExplicitBirthFailure()
    {
        var parent = new Fake(1f);
        var plan = BirthRule.Resolve(parent, null, true, default, SimulationRules.Active);
        Assert.IsFalse(plan.Ok);
        Assert.AreEqual(ColonyStats.BirthFailure.NoConsent, plan.Failure);
        Assert.IsFalse(plan.ChargeParent);
        Assert.AreEqual((int)ColonyStats.BirthFailure.NoConsent + 1, (int)ColonyStats.BirthFailure.Count);
    }

    [Test]
    public void ResidenceAtANestCompletesOnlyAfterTheRequiredStay()
    {
        var residence = new NestResidence();
        Assert.IsFalse(residence.Step(3, 30f, 60f));
        Assert.IsFalse(residence.Step(3, 29f, 60f));
        Assert.IsTrue(residence.Step(3, 2f, 60f));

        var left = new NestResidence();
        left.Step(3, 50f, 60f);
        Assert.IsFalse(left.Step(0, 1f, 60f));
        Assert.IsFalse(left.Step(3, 50f, 60f));
        Assert.IsFalse(left.Step(4, 50f, 60f));
        Assert.IsFalse(left.Step(3, 1f, 0f));
    }

    [Test]
    public void BodyWithoutAColonyJoinsTheNestItStaysAt()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(new float2(0f, 0f), null, 8);
            registry.Add(new float2(5000f, 0f), null, 8, true);
            ref readonly var r = ref SimulationRules.Frame;
            var body = NewBody(0f, out _, out _);
            Assert.IsNull(body.Colony);

            Assert.IsNull(body.StepResidence(registry, float2.zero, r.ColonyJoinSeconds * 0.5f, in r));
            Assert.IsNull(body.StepResidence(registry, new float2(4000f, 4000f), r.ColonyJoinSeconds, in r));
            Assert.IsNull(body.StepResidence(registry, float2.zero, r.ColonyJoinSeconds * 0.5f, in r));
            var joined = body.StepResidence(registry, float2.zero, r.ColonyJoinSeconds, in r);
            Assert.AreSame(colony, joined);
            Assert.AreEqual(r.ColonyJoinSeconds, body.ResidenceSeconds, 0.001f);
            Assert.AreSame(colony, body.StepResidence(registry, float2.zero, 5f, in r));
            Assert.AreEqual(r.ColonyJoinSeconds, body.ResidenceSeconds, 0.001f);

            body.SetColony(joined);
            Assert.AreSame(colony, body.Colony);
            Assert.Zero(body.ResidenceSeconds);
            Assert.IsNull(body.StepResidence(registry, float2.zero, r.ColonyJoinSeconds * 2f, in r));
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void SickMarksUseTheSameThresholdsForEveryCreature()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.IsTrue(ColonyMarks.IsSick(r.SickFeverThreshold, 0f, in r));
        Assert.IsTrue(ColonyMarks.IsSick(0f, r.SickLoadThreshold, in r));
        Assert.IsFalse(ColonyMarks.IsSick(0f, 0f, in r));
    }

    [Test]
    public void BodyMarksTheSameCellsByTheSameAmountsAsAnAgent()
    {
        var registry = new ColonyRegistry();
        try
        {
            var agentColony = registry.Add(new float2(0f, 0f), null, 8);
            var bodyColony = registry.Add(new float2(5000f, 0f), null, 8);
            ref readonly var r = ref SimulationRules.Frame;
            float2 agentAt = agentColony.Nest.Position + new float2(1f, 2f);
            float2 bodyAt = bodyColony.Nest.Position + new float2(1f, 2f);
            float2 agentFood = agentColony.Nest.Position + new float2(3f, -2f);
            float2 bodyFood = bodyColony.Nest.Position + new float2(3f, -2f);
            const float dt = 0.5f;
            const float harm = 30f;

            var body = NewBody(0f, out var stats, out _);
            body.SetColony(bodyColony);

            ColonyMarks.Presence(agentColony.Nest, agentAt, dt, false, in r);
            ColonyMarks.Food(agentColony.Nest, agentFood, dt, in r);
            ColonyMarks.Hazard(agentColony.Nest, agentAt, 1f, in r);
            ColonyMarks.Harm(agentColony.Nest, agentAt, harm, stats.MaxHealth, agentColony.Nest.Contains(agentAt), in r);

            body.MarkPresence(bodyAt, dt, in r);
            body.MarkFoodAt(bodyFood, dt, in r);
            body.MarkHazard(bodyAt, 1f, in r);
            body.MarkHarm(bodyAt, harm, in r);

            for (int c = 0; c < (int)ColonyChannel.Count; c++)
            {
                var channel = (ColonyChannel)c;
                Assert.AreEqual(agentColony.Nest.FieldAt(channel, agentAt), bodyColony.Nest.FieldAt(channel, bodyAt), 1e-6f, "channel " + channel);
                Assert.AreEqual(agentColony.Nest.FieldAt(channel, agentFood), bodyColony.Nest.FieldAt(channel, bodyFood), 1e-6f, "food cell " + channel);
            }
            Assert.Greater(bodyColony.Nest.FieldAt(ColonyChannel.Explored, bodyAt), 0f);
            Assert.Greater(bodyColony.Nest.FieldAt(ColonyChannel.Territory, bodyAt), 0f);
            Assert.Greater(bodyColony.Nest.FieldAt(ColonyChannel.Food, bodyFood), 0f);
            Assert.Greater(bodyColony.Nest.FieldAt(ColonyChannel.Danger, bodyAt), 0f);
            Assert.AreEqual(agentColony.Nest.Alarm, bodyColony.Nest.Alarm, 1e-6f);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void BodyWithoutACivilColonyMarksNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            var wild = registry.Add(new float2(0f, 0f), null, 8, true);
            ref readonly var r = ref SimulationRules.Frame;
            var body = NewBody(0f, out _, out _);
            float2 at = wild.Nest.Position;

            body.MarkPresence(at, 1f, in r);
            body.MarkFoodAt(at, 1f, in r);
            body.SetColony(wild);
            body.MarkPresence(at, 1f, in r);
            body.MarkFoodAt(at, 1f, in r);
            body.MarkHazard(at, 1f, in r);
            body.MarkHarm(at, 10f, in r);

            for (int c = 0; c < (int)ColonyChannel.Count; c++)
                Assert.AreEqual(0f, wild.Nest.FieldAt((ColonyChannel)c, at), "channel " + (ColonyChannel)c);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    [Category("Performance")]
    public void BodyMarkingAllocatesNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(new float2(0f, 0f), null, 8);
            var body = NewBody(0f, out _, out _);
            body.SetColony(colony);
            var index = new ChunkFoodIndex(null, null);
            float2 at = colony.Nest.Position;
            AllocationAssert.Zero(() =>
            {
                ref readonly var r = ref SimulationRules.Frame;
                body.MarkPresence(at, 0.1f, in r);
                body.MarkFood(index, at, 0.1f, in r);
                body.MarkFoodAt(at, 0.1f, in r);
                body.MarkHazard(at, 1f, in r);
                body.MarkHarm(at, 5f, in r);
            }, 64, "PlayerBody marks");
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void CourtingLastsTheRuleWindow()
    {
        var body = NewBody(0f, out _, out _);
        Assert.IsFalse(body.IsCourting);
        body.NoteCourt(SimulationClock.TimeD, in SimulationRules.Frame);
        Assert.IsTrue(body.IsCourting);
        SimulationClock.Advance(SimulationRules.Active.CourtHoldSeconds + 1f);
        Assert.IsFalse(body.IsCourting);
    }

    [Test]
    public void BodyJoinsTheTournamentLikeAnAgent()
    {
        var self = new Fake(1f);
        var body = NewBody(0f, out var stats, out _);
        stats.En = stats.MaxEnergy;
        body.NoteCourt(SimulationClock.TimeD, in SimulationRules.Frame);
        var pool = new IBreeder[] { body };
        bool picked = false;
        for (uint seed = 1; seed < 50 && !picked; seed++)
        {
            var rng = new XorShift32(seed);
            picked = ReferenceEquals(EvolutionService.TournamentPick(self, pool, 1, in SimulationRules.Frame, ref rng, out _), body);
        }
        Assert.IsTrue(picked);
        Assert.AreEqual(CreatureCore.SelectionFitness(body.Fitness.Evaluate(body.TimeAlive), 0f, 0f, in SimulationRules.Frame),
            body.SelectionFitness, 1e-4f);
    }

    [Test]
    public void ReproductionCostsComeFromTheSameTuningAsAgents()
    {
        var body = NewBody(0f, out _, out _);
        var tuning = new EntityTuning { ReproduceEnergyCost = 12f, ReproduceHealthCost = 3f, DetectionRadius = 8f };
        body.BindTuning(in tuning);
        Assert.Greater(body.ReproduceEnergyCost, 0f);
        Assert.Greater(body.ReproduceHealthCost, 0f);
        Assert.Greater(body.DetectionRadius, 0f);
    }

    [Test]
    public void HeirIsTheNearestDescendantAndTiesGoToTheYoungest()
    {
        Assert.IsTrue(BodyHeir.Prefers(4f, 10f, float.MaxValue, float.MaxValue));
        Assert.IsTrue(BodyHeir.Prefers(4f, 10f, 9f, 1f));
        Assert.IsFalse(BodyHeir.Prefers(9f, 1f, 4f, 10f));
        Assert.IsTrue(BodyHeir.Prefers(4f, 5f, 4f, 10f));
        Assert.IsFalse(BodyHeir.Prefers(4f, 10f, 4f, 5f));
        Assert.IsFalse(BodyHeir.Prefers(4f, 5f, 4f, 5f));
        Assert.IsFalse(new BodyHeir().Found);
        Assert.IsTrue(new BodyHeir { EntityId = 3 }.Found);
    }

    [Test]
    public void DescendantsAreFoundThroughTheLineage()
    {
        var store = new LineageStore(64);
        store.Birth(1, 0, 0, 0f, 0u);
        store.Birth(2, 1, 0, 1f, 0u);
        store.Birth(3, 2, 9, 2f, 0u);
        store.Birth(4, 0, 0, 0f, 0u);
        Assert.IsTrue(store.IsDescendant(2, 1));
        Assert.IsTrue(store.IsDescendant(3, 1));
        Assert.IsTrue(store.IsDescendant(3, 2));
        Assert.IsFalse(store.IsDescendant(1, 3));
        Assert.IsFalse(store.IsDescendant(4, 1));
        Assert.IsFalse(store.IsDescendant(1, 1));
        Assert.IsFalse(store.IsDescendant(0, 1));
    }

    [Test]
    public void BodyGenesRoundTripAndRejectBadData()
    {
        var genes = PlayerBodyGenes.NewBody();
        float[] saved = PlayerBodyGenes.Capture(in genes);
        Assert.AreEqual(GeneticParameters.GeneCount, saved.Length);
        Assert.IsTrue(PlayerBodyGenes.TryRestore(saved, out var restored));
        CollectionAssert.AreEqual(saved, PlayerBodyGenes.Capture(in restored));

        Assert.IsFalse(PlayerBodyGenes.TryRestore(null, out _));
        Assert.IsFalse(PlayerBodyGenes.TryRestore(new float[3], out _));
        float[] nan = (float[])saved.Clone();
        nan[2] = float.NaN;
        Assert.IsFalse(PlayerBodyGenes.TryRestore(nan, out _));
        float[] far = (float[])saved.Clone();
        far[0] = 1e6f;
        Assert.IsFalse(PlayerBodyGenes.TryRestore(far, out _));
        Assert.IsFalse(PlayerBodyGenes.TryRestore(new float[GeneticParameters.GeneCount + 1], out _));
    }

    [Test]
    public void ABodySavedBeforeTheNewGenesKeepsItsOwnAndTakesNeutralOnes()
    {
        var genes = PlayerBodyGenes.NewBody();
        float[] old = PlayerBodyGenes.Capture(in genes);
        Array.Resize(ref old, 64);
        Assert.IsTrue(PlayerBodyGenes.TryRestore(old, out var restored));
        float[] now = PlayerBodyGenes.Capture(in restored);
        for (int i = 0; i < old.Length; i++) Assert.AreEqual(old[i], now[i], $"gene {i}");
        Assert.AreEqual(1f, restored.Obedience);
        Assert.AreEqual(0f, restored.HandleBias);

        Array.Resize(ref old, 63);
        Assert.IsFalse(PlayerBodyGenes.TryRestore(old, out _), "no save was ever that short");
    }

    [Test]
    public void FirstBodyGetsFreshFiniteGenesAndEveryBodyDiffers()
    {
        var a = PlayerBodyGenes.NewBody();
        var b = PlayerBodyGenes.NewBody();
        var sa = GeneticParameters.AsReadOnlySpan(in a);
        for (int i = 0; i < sa.Length; i++) Assert.IsTrue(math.isfinite(sa[i]));
        Assert.IsTrue(PlayerBodyGenes.TryRestore(PlayerBodyGenes.Capture(in a), out _));
        Assert.IsTrue(PlayerBodyGenes.TryRestore(PlayerBodyGenes.Capture(in b), out _));
        CollectionAssert.AreNotEqual(PlayerBodyGenes.Capture(in a), PlayerBodyGenes.Capture(in b));
    }

    [Test]
    public void ProfileKeepsTheBodyAndReadsOlderVersions()
    {
        string world = "pb_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var plain = store.Issue(out byte[] plainToken);
            var embodied = store.Issue(out byte[] bodyToken);
            var genes = PlayerBodyGenes.NewBody();
            embodied.Body = new PlayerBodySave
            {
                Genes = PlayerBodyGenes.Capture(in genes), Age = 321f, MateLoci = 0xABCDu, BodyId = 17, ParentId = 5, MateId = 6, ColonyId = 2
            };
            store.Save(embodied);

            Assert.IsTrue(store.Authenticate(embodied.Id, bodyToken, out var loaded));
            Assert.AreEqual(321f, loaded.Body.Age);
            Assert.AreEqual(0xABCDu, loaded.Body.MateLoci);
            Assert.AreEqual(17, loaded.Body.BodyId);
            Assert.AreEqual(5, loaded.Body.ParentId);
            Assert.AreEqual(6, loaded.Body.MateId);
            Assert.AreEqual(2, loaded.Body.ColonyId);
            CollectionAssert.AreEqual(embodied.Body.Genes, loaded.Body.Genes);

            Assert.IsTrue(store.Authenticate(plain.Id, plainToken, out var withoutBody));
            Assert.IsNull(withoutBody.Body);

            string path = Path.Combine(root, "players", plain.Id.ToString("N") + ".player");
            byte[] bytes = File.ReadAllBytes(path);
            // Version 4 ends before the body flag, the two money fields and the return count of version 6 the chronicle of version 7
            // and the recipes of version 9.
            byte[] legacy = new byte[bytes.Length - 1 - 2 * sizeof(long) - sizeof(int) - 2 * sizeof(int) - sizeof(ulong)];
            Array.Copy(bytes, legacy, legacy.Length);
            BitConverter.GetBytes(4).CopyTo(legacy, 4);
            File.WriteAllBytes(path, legacy);
            Assert.IsTrue(store.TryLoad(plain.Id, out var old));
            Assert.IsNull(old.Body);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void ProfileRefusesMalformedBodies()
    {
        string world = "pc_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var profile = store.Issue(out _);
            var genes = PlayerBodyGenes.NewBody();
            float[] values = PlayerBodyGenes.Capture(in genes);

            profile.Body = new PlayerBodySave { Genes = values, Age = float.NaN };
            Assert.Throws<ArgumentException>(() => store.Save(profile));
            profile.Body = new PlayerBodySave { Genes = values, Age = -1f };
            Assert.Throws<ArgumentException>(() => store.Save(profile));
            profile.Body = new PlayerBodySave { Genes = new float[PlayerProfileStore.MaxGenes + 1] };
            Assert.Throws<ArgumentException>(() => store.Save(profile));
            profile.Body = new PlayerBodySave { Genes = new float[0] };
            Assert.Throws<ArgumentException>(() => store.Save(profile));
            profile.Body = new PlayerBodySave { Genes = values, ColonyId = -3 };
            Assert.Throws<ArgumentException>(() => store.Save(profile));
            float[] infinite = (float[])values.Clone();
            infinite[1] = float.PositiveInfinity;
            profile.Body = new PlayerBodySave { Genes = infinite };
            Assert.Throws<ArgumentException>(() => store.Save(profile));

            float[] marked = (float[])values.Clone();
            marked[0] = 123.456f;
            profile.Body = new PlayerBodySave { Genes = marked };
            store.Save(profile);
            string path = Path.Combine(root, "players", profile.Id.ToString("N") + ".player");
            byte[] bytes = File.ReadAllBytes(path);
            byte[] needle = BitConverter.GetBytes(123.456f);
            int at = -1;
            for (int i = 0; i + 4 <= bytes.Length && at < 0; i++)
                if (bytes[i] == needle[0] && bytes[i + 1] == needle[1] && bytes[i + 2] == needle[2] && bytes[i + 3] == needle[3]) at = i;
            Assert.GreaterOrEqual(at, 0);
            BitConverter.GetBytes(float.NaN).CopyTo(bytes, at);
            File.WriteAllBytes(path, bytes);
            Assert.IsFalse(store.TryLoad(profile.Id, out _));

            byte[] trailing = new byte[bytes.Length + 1];
            Array.Copy(bytes, trailing, bytes.Length);
            BitConverter.GetBytes(123.456f).CopyTo(trailing, at);
            File.WriteAllBytes(path, trailing);
            Assert.IsFalse(store.TryLoad(profile.Id, out _));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    [Category("Performance")]
    public void SharedCreatureRulesAllocateNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            registry.Add(new float2(0f, 0f), null, 8);
            var residence = new NestResidence();
            var body = NewBody(0f, out var stats, out var mortality);
            float age = 1f;
            float maxAge = body.MaxAge;
            AllocationAssert.Zero(() =>
            {
                ref readonly var r = ref SimulationRules.Frame;
                CreatureCore.StepResidence(ref residence, registry, float2.zero, 0.01f, in r, out _);
                CreatureCore.AcceptsMate(true, 0.9f, in r);
                CreatureCore.CheckAgeDeath(age, maxAge, stats, mortality);
                CreatureCore.SenescenceUpkeepMul(CreatureCore.Senescence(CreatureCore.AgeFraction(age, maxAge), in r), in r);
                body.StepAge(0.001f, in r);
            }, 64, "CreatureCore shared rules");
        }
        finally { registry.Dispose(); }
    }

    private sealed class Recorder : IBodyRequests
    {
        public int Moves;
        public Vector2 LastDirection;
        public float LastSpeed;
        public bool LastSprint;
        public int Courts;
        public int Deposits;
        public int Marks;
        public byte MarkedKind;
        public int DepositedObject;
        public long PlacedCell;
        public int PlacedObject;
        public long PickedCell;

        public void SendMove(Vector2 direction, float speed, bool sprint)
        {
            Moves++;
            LastDirection = direction;
            LastSpeed = speed;
            LastSprint = sprint;
        }

        public bool RequestPlace(long cell, int objectId, byte level) { PlacedCell = cell; PlacedObject = objectId; return true; }
        public bool RequestPickUp(long cell, byte level) { PickedCell = cell; return true; }
        public bool RequestCourt() { Courts++; return true; }
        public bool RequestMark(byte kind) { Marks++; MarkedKind = kind; return true; }
        public int Crafts;
        public CraftMix CraftedMix;
        public CraftAmbient CraftedAt;
        public bool RequestCraft(in CraftMix mix, CraftAmbient ambient) { Crafts++; CraftedMix = mix; CraftedAt = ambient; return true; }
        public int Blueprints;
        public long BlueprintAnchor;
        public int BlueprintId;
        public bool RequestBlueprint(long anchorCell, int blueprintId) { Blueprints++; BlueprintAnchor = anchorCell; BlueprintId = blueprintId; return true; }
        public int Builds;
        public bool RequestBuild() { Builds++; return true; }
        public int Rests;
        public bool RequestRest() { Rests++; return true; }
        public int Forages;
        public bool RequestForage() { Forages++; return true; }
        public FightAct FightAct;
        public float2 FightAim;
        public bool RequestFight(FightAct act, float2 aim, float held) { FightAct = act; FightAim = aim; return true; }
        public bool RequestDeposit(int objectId) { Deposits++; DepositedObject = objectId; return true; }
    }

    private sealed class FakeController : IController
    {
        public Vector2 Move;
        public Vector2 Aim;
        public Vector2 GetMove() => Move;
        public Vector2 GetAim() => Aim;
        public void MeetEnds() { }
        public void EnableView() { }
        public void DisableView() { }
    }

    [Test]
    public void RecognizedGlyphsUseTheSameOneShotRequestsAsTheKeyboard()
    {
        var mind = new HumanMind(null, v => new float2(v.y, v.x));
        var receiver = new Recorder();
        var executor = new DecisionExecutor();
        void Queue(GestureBinding binding)
        {
            mind.QueueGesture(binding);
            var decision = mind.Decide(default);
            executor.Execute(in decision, 0f, 1f, 0.1f, receiver);
            Assert.AreEqual(CreatureAct.None, mind.Decide(default).Act);
        }

        var bus = Type.GetType("TheRavine.Extensions.GestureCommandBus, Assembly-CSharp", true);
        var command = bus.GetEvent("OnGestureCommand");
        var send = bus.GetMethod("Dispatch");
        var route = bus.GetMethod("Route", BindingFlags.Static | BindingFlags.NonPublic);
        Action<string> handler = name =>
        {
            Action<string> unexpected = value => Assert.Fail(value);
            var task = (UniTask)route.Invoke(null, new object[] { name, null, (Action<GestureBinding>)Queue, unexpected, unexpected });
            task.GetAwaiter().GetResult();
        };
        command.AddEventHandler(null, handler);
        try
        {
            send.Invoke(null, new object[] { "circle" });
            Assert.AreEqual((byte)TaskKind.BringFuel, receiver.MarkedKind);
            send.Invoke(null, new object[] { "cross" });
            Assert.AreEqual(ColonyMarks.Danger, receiver.MarkedKind);
            send.Invoke(null, new object[] { "arrow" });
            send.Invoke(null, new object[] { "wave" });
            Assert.AreEqual(2, receiver.Marks);
            Assert.AreEqual(1, receiver.Builds);
            Assert.AreEqual(FightAct.Guard, receiver.FightAct);
            Assert.AreEqual(new float2(1f, 0f), receiver.FightAim);
            foreach (string name in new[] { null, "17", "circle ~give", "rive:circle", "wave ", "~execute wave" })
                Assert.AreEqual(GestureBinding.None, HumanMind.Binding(name));
        }
        finally { command.RemoveEventHandler(null, handler); }
    }

    [Test]
    public void AllGestureActionEndpointsRequireTheNetworkOwner()
    {
        foreach (string method in new[] { "MarkRequestServerRpc", "BuildRequestServerRpc", "FightRequestServerRpc" })
        {
            var rpc = typeof(PlayerController).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(rpc, method);
            var attribute = rpc.GetCustomAttribute<Unity.Netcode.RpcAttribute>();
            Assert.NotNull(attribute, method);
            Assert.AreEqual(Unity.Netcode.RpcInvokePermission.Owner, attribute.InvokePermission, method);
        }
    }

    [Test]
    public void DefaultGlyphsClassifyAsTheirOwnBindings()
    {
        var defaults = Type.GetType("TheRavine.Extensions.GestureDefaults, Assembly-CSharp", true);
        var classify = Type.GetType("TheRavine.Extensions.PointCloudRecognizerPlus, Assembly-CSharp", true).GetMethod("Classify");
        var library = (Array)defaults.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        var names = new System.Collections.Generic.HashSet<string>();
        foreach (object gesture in library)
        {
            object result = classify.Invoke(null, new object[] { gesture, library });
            string name = (string)result.GetType().GetField("GestureClass").GetValue(result);
            Assert.AreEqual(gesture.GetType().GetField("Name").GetValue(gesture), name);
            Assert.GreaterOrEqual((float)result.GetType().GetField("Score").GetValue(result), 0.75f);
            Assert.IsTrue(names.Add(name));
        }
        CollectionAssert.AreEquivalent(new[] { "circle", "cross", "arrow", "wave" }, names);
    }

    [Test]
    public void HumanMindTurnsControllerInputIntoADecision()
    {
        var controller = new FakeController { Move = new Vector2(0f, 1f), Aim = new Vector2(2f, 0f) };
        var mind = new HumanMind(controller, v => new float2(v.y, v.x), () => true);
        mind.QueueAct(CreatureAct.Court);
        var senses = new CreatureSenses();
        var first = mind.Decide(in senses);
        Assert.AreEqual(1f, first.Move.x);
        Assert.AreEqual(0f, first.Move.y);
        Assert.AreEqual(2f, first.Aim.x);
        Assert.IsTrue(first.Sprint);
        Assert.AreEqual(CreatureAct.Court, first.Act);
        Assert.AreEqual(CreatureAct.None, mind.Decide(in senses).Act);
    }

    [Test]
    public void ScriptedMindReplaysItsScriptAndThenIdles()
    {
        var mind = new ScriptedMind(new[]
        {
            new CreatureDecision { Move = new float2(1f, 0f) },
            new CreatureDecision { Act = CreatureAct.Court },
        });
        var senses = new CreatureSenses();
        Assert.IsFalse(mind.Finished);
        Assert.AreEqual(1f, mind.Decide(in senses).Move.x);
        Assert.AreEqual(CreatureAct.Court, mind.Decide(in senses).Act);
        Assert.IsTrue(mind.Finished);
        Assert.AreEqual(CreatureAct.None, mind.Decide(in senses).Act);
    }

    [Test]
    public void SuspensionDiscardsElapsedMovementTime()
    {
        var executor = new DecisionExecutor();
        var body = new Recorder();
        var move = new CreatureDecision { Move = new float2(0f, 1f) };
        executor.Execute(in move, 0.08f, 0.1f, 0.1f, body);
        executor.Restart();
        executor.Execute(in move, 0.03f, 0.1f, 0.1f, body);
        Assert.AreEqual(0, body.Moves);
        executor.Execute(in move, 0.08f, 0.1f, 0.1f, body);
        Assert.AreEqual(1, body.Moves);
    }

    [Test]
    public void ExecutorSendsMovesAtTheInterval_AndPassesActsToTheBody()
    {
        var executor = new DecisionExecutor();
        var body = new Recorder();
        var move = new CreatureDecision { Move = new float2(0f, 2f), Sprint = true };
        executor.Execute(in move, 0.05f, 0.1f, 0.1f, body);
        Assert.AreEqual(0, body.Moves);
        executor.Execute(in move, 0.06f, 0.1f, 0.1f, body);
        Assert.AreEqual(1, body.Moves);
        Assert.AreEqual(new Vector2(0f, 1f), body.LastDirection);
        Assert.AreEqual(1f, body.LastSpeed);
        Assert.IsTrue(body.LastSprint);

        var slow = new CreatureDecision { Move = new float2(0.01f, 0f) };
        executor.Execute(in slow, 0.2f, 0.1f, 0.1f, body);
        Assert.AreEqual(Vector2.zero, body.LastDirection);

        var court = new CreatureDecision { Act = CreatureAct.Court };
        var place = new CreatureDecision { Act = CreatureAct.Place, Target = 9L, ObjectId = 4 };
        var pick = new CreatureDecision { Act = CreatureAct.PickUp, Target = 11L };
        executor.Execute(in court, 0f, 0.1f, 0.1f, body);
        executor.Execute(in place, 0f, 0.1f, 0.1f, body);
        executor.Execute(in pick, 0f, 0.1f, 0.1f, body);
        var deposit = new CreatureDecision { Act = CreatureAct.Deposit, ObjectId = 7 };
        executor.Execute(in deposit, 0f, 0.1f, 0.1f, body);
        Assert.AreEqual(1, body.Deposits);
        Assert.AreEqual(7, body.DepositedObject);
        var mark = new CreatureDecision { Act = CreatureAct.Mark, Kind = (byte)TaskKind.BringFood };
        executor.Execute(in mark, 0f, 0.1f, 0.1f, body);
        Assert.AreEqual(1, body.Marks);
        Assert.AreEqual((byte)TaskKind.BringFood, body.MarkedKind);
        var mix = new CraftMix();
        mix.Add(3, 2);
        var craft = new CreatureDecision { Act = CreatureAct.Craft, Mix = mix, Kind = (byte)CraftAmbient.Hearth };
        executor.Execute(in craft, 0f, 0.1f, 0.1f, body);
        Assert.AreEqual(1, body.Crafts);
        Assert.AreEqual(2, body.CraftedMix.UnitsOf(3));
        Assert.AreEqual(CraftAmbient.Hearth, body.CraftedAt);
        var blueprint = new CreatureDecision { Act = CreatureAct.Blueprint, Target = 33L, ObjectId = 5 };
        executor.Execute(in blueprint, 0f, 0.1f, 0.1f, body);
        Assert.AreEqual(1, body.Blueprints);
        Assert.AreEqual(33L, body.BlueprintAnchor);
        Assert.AreEqual(5, body.BlueprintId);
        Assert.AreEqual(1, body.Courts);
        Assert.AreEqual(9L, body.PlacedCell);
        Assert.AreEqual(4, body.PlacedObject);
        Assert.AreEqual(11L, body.PickedCell);

        executor.Restart();
        executor.Execute(in move, 0.01f, 0.1f, 0.1f, body);
        Assert.AreEqual(2, body.Moves);
    }
}
