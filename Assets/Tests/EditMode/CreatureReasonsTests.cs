using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;

[Category("Core")]
public class CreatureReasonsTests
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
        public int EntityId => 1;
        public ColonyState Colony { get; set; }
        public bool IsWild => false;
        public bool IsAvailable => true;
        public bool Accounted => true;
        public Vector3 Position => default;
        public StatsComponent Stats { get; } = new();
        public VirologyComponent Virology => null;
        public GeneticParameters Genes => default;
        public uint MateLoci => 0u;
        public ulong LineageId => 0UL;
        public float SelectionFitness => 0f;
        public bool IsCourting { get; set; }
        public float ReproduceEnergyCost { get; set; } = 10f;
        public float ReproduceHealthCost { get; set; } = 5f;
        public float DetectionRadius => 10f;

        public Fake(float energy, float health)
        {
            Stats.FillComponent(100f, 100f);
            Stats.En = energy;
            Stats.Hp = health;
        }
    }

    private static PlayerBody NewBody(float energy, float health)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        stats.En = energy;
        stats.Hp = health;
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        return body;
    }

    private static Reason Find(Reason[] rows, int count, ReasonKind kind)
    {
        for (int i = 0; i < count; i++) if (rows[i].Kind == kind) return rows[i];
        Assert.Fail("no row " + kind);
        return default;
    }

    private static void AssertSame(Reason a, Reason b, string what)
    {
        Assert.AreEqual(a.Kind, b.Kind, what);
        Assert.AreEqual(a.Value, b.Value, what + " value");
        Assert.AreEqual(a.Threshold, b.Threshold, what + " threshold");
        Assert.AreEqual(a.Met, b.Met, what + " met");
    }

    [Test]
    public void AnAgentInputAndAPlayerInputOfEqualStateGiveEqualReasons()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            ref readonly var r = ref SimulationRules.Frame;
            var body = NewBody(60f, 80f);
            body.SetColony(colony);
            var agent = new Fake(60f, 80f)
            {
                Colony = colony,
                ReproduceEnergyCost = body.ReproduceEnergyCost,
                ReproduceHealthCost = body.ReproduceHealthCost,
            };
            var cold = new ColdInput { WellFed = 0.4f, Fever = 0.2f, Warmth = 3f, Night = true, AtNest = false, Sheltered = true, Winter = true };

            var fromAgent = new Reason[CreatureReasons.Capacity];
            var fromPlayer = new Reason[CreatureReasons.Capacity];
            int a = CreatureReasons.Fill(fromAgent, in cold, CreatureCore.EnergyFraction(agent.Stats),
                CourtInput.Of(agent, true, 0f, SimulationRules.Active), in r);
            int p = CreatureReasons.Fill(fromPlayer, in cold, CreatureCore.EnergyFraction(body.Stats),
                CourtInput.Of(body, true, body.ResidenceSeconds, SimulationRules.Active), in r);

            Assert.AreEqual(a, p);
            Assert.AreEqual(CreatureReasons.ColdCount + CreatureReasons.HungerCount + CreatureReasons.CourtCount - 1, a);
            for (int i = 0; i < a; i++) AssertSame(fromAgent[i], fromPlayer[i], fromAgent[i].Kind.ToString());
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void ColdChainFactorsMultiplyToTheDrainTheTickUses()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var rows = new Reason[CreatureReasons.Capacity];
        for (int mask = 0; mask < 32; mask++)
        {
            var cold = new ColdInput
            {
                WellFed = 0.3f, Fever = 0.1f, Warmth = 2f,
                Night = (mask & 1) != 0, AtNest = (mask & 2) != 0, Sheltered = (mask & 4) != 0,
                Winter = (mask & 8) != 0, Dormant = (mask & 16) != 0,
            };
            int n = CreatureReasons.FillCold(rows, in cold, in r);
            Assert.AreEqual(CreatureReasons.ColdCount, n);

            bool exposed = CreatureCore.ExposedAtNight(cold.Night, cold.AtNest, cold.Sheltered);
            float expected = CreatureCore.EnvironmentDrainMul(cold.WellFed, exposed, cold.Fever, cold.Winter, in r, cold.Dormant);
            Assert.AreEqual(expected, Find(rows, n, ReasonKind.ColdDrain).Value);
            float product = Find(rows, n, ReasonKind.ColdWellFed).Value * Find(rows, n, ReasonKind.ColdNight).Value
                          * Find(rows, n, ReasonKind.ColdFever).Value * Find(rows, n, ReasonKind.ColdSeason).Value;
            Assert.AreEqual(expected, product, 1e-5f);
            Assert.AreEqual(exposed ? r.NightOutsideDrainMul : 1f, Find(rows, n, ReasonKind.ColdNight).Value);
            Assert.AreEqual(cold.AtNest, Find(rows, n, ReasonKind.ReliefNest).Met);
            Assert.AreEqual(cold.Sheltered, Find(rows, n, ReasonKind.ReliefShelter).Met);
            Assert.AreEqual(2f, Find(rows, n, ReasonKind.WarmthHere).Value);
        }
    }

    [Test]
    public void HungerMetFollowsTheStressRateOfTheSameThreshold()
    {
        SetRule(_rules, "stressSourcesEnabled", true);
        ref readonly var r = ref SimulationRules.Frame;
        var rows = new Reason[CreatureReasons.Capacity];
        for (int i = 0; i <= 20; i++)
        {
            float energy = i / 20f;
            Assert.AreEqual(1, CreatureReasons.FillHunger(rows, energy, in r));
            Assert.AreEqual(CreatureCore.HungerStressRate(energy, in r) <= 0f, rows[0].Met, "energy " + energy);
            Assert.AreEqual(r.StressHungerThreshold, rows[0].Threshold);
            Assert.AreEqual(energy, rows[0].Value);
        }
    }

    [Test]
    public void CourtMetFlagsEqualTheDecisionsTheBirthRuleAndTheReproduceHintGive()
    {
        SetRule(_rules, "reproductionTransferEnabled", true);
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var rules = SimulationRules.Active;
            ref readonly var r = ref SimulationRules.Frame;
            var rows = new Reason[CreatureReasons.Capacity];
            for (int e = 0; e <= 10; e++)
            for (int h = 0; h <= 10; h++)
            for (int slot = 0; slot < 2; slot++)
            for (int courting = 0; courting < 2; courting++)
            {
                var breeder = new Fake(e * 10f, h * 10f) { Colony = colony, IsCourting = courting == 1 };
                bool free = slot == 1;
                int n = CreatureReasons.FillCourt(rows, CourtInput.Of(breeder, free, 0f, rules), in r);
                Assert.AreEqual(CreatureReasons.CourtCount - 1, n);

                bool reserveOk = BirthRule.CheckParent(breeder, true, rules, out _);
                bool decision = BirthRule.CheckParent(breeder, free, rules, out var failure);
                Assert.AreEqual(reserveOk, Find(rows, n, ReasonKind.CourtReserve).Met, $"reserve e{e} h{h}");
                Assert.AreEqual(free, Find(rows, n, ReasonKind.CourtSlot).Met);
                Assert.AreEqual(decision, free && Find(rows, n, ReasonKind.CourtReserve).Met);
                if (!free) Assert.AreEqual(ColonyStats.BirthFailure.Capacity, failure);
                Assert.AreEqual(CreatureCore.CanReproduce(breeder.Stats.En, breeder.Stats.Hp, breeder.ReproduceEnergyCost, breeder.ReproduceHealthCost),
                    Find(rows, n, ReasonKind.CourtAbility).Met);
                Assert.AreEqual(courting == 0, Find(rows, n, ReasonKind.CourtIdle).Met);
                Assert.IsTrue(Find(rows, n, ReasonKind.CourtColony).Met);
            }
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void CourtAbilityRowDoesNotDependOnTheMateConsentRule()
    {
        var rows = new Reason[CreatureReasons.Capacity];
        var low = new Fake(5f, 100f);
        var enough = new Fake(80f, 100f);
        foreach (bool consent in new[] { true, false })
        {
            SetRule(_rules, "mateConsentEnabled", consent);
            ref readonly var r = ref SimulationRules.Frame;
            int n = CreatureReasons.FillCourt(rows, CourtInput.Of(low, true, 0f, SimulationRules.Active), in r);
            Assert.IsFalse(Find(rows, n, ReasonKind.CourtAbility).Met, "consent " + consent);
            n = CreatureReasons.FillCourt(rows, CourtInput.Of(enough, true, 0f, SimulationRules.Active), in r);
            Assert.IsTrue(Find(rows, n, ReasonKind.CourtAbility).Met, "consent " + consent);
        }
    }

    [Test]
    public void ABodyWithoutAColonyGetsTheResidenceRowAndAWildColonyIsNotCivil()
    {
        var registry = new ColonyRegistry();
        try
        {
            var wild = registry.Add(float2.zero, null, 8, true);
            ref readonly var r = ref SimulationRules.Frame;
            var rows = new Reason[CreatureReasons.Capacity];

            var none = new Fake(80f, 80f);
            int n = CreatureReasons.FillCourt(rows, CourtInput.Of(none, true, r.ColonyJoinSeconds * 0.5f, SimulationRules.Active), in r);
            Assert.AreEqual(CreatureReasons.CourtCount, n);
            Assert.IsFalse(Find(rows, n, ReasonKind.CourtColony).Met);
            var residence = Find(rows, n, ReasonKind.CourtResidence);
            Assert.IsFalse(residence.Met);
            Assert.AreEqual(r.ColonyJoinSeconds, residence.Threshold);
            Assert.AreEqual(r.ColonyJoinSeconds * 0.5f, residence.Value);

            n = CreatureReasons.FillCourt(rows, CourtInput.Of(none, true, r.ColonyJoinSeconds, SimulationRules.Active), in r);
            Assert.IsTrue(Find(rows, n, ReasonKind.CourtResidence).Met);

            var inWild = new Fake(80f, 80f) { Colony = wild };
            n = CreatureReasons.FillCourt(rows, CourtInput.Of(inWild, true, 0f, SimulationRules.Active), in r);
            Assert.AreEqual(CreatureReasons.CourtCount - 1, n);
            Assert.IsFalse(Find(rows, n, ReasonKind.CourtColony).Met);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void AShortBufferWritesNothing()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var rows = new Reason[3];
        Assert.AreEqual(0, CreatureReasons.FillCold(rows, default, in r));
        Assert.AreEqual(0, CreatureReasons.Fill(rows, default, 1f, default, in r));
    }

    [Test]
    [Category("Performance")]
    public void FillingAllReasonsAllocatesNothing()
    {
        var registry = new ColonyRegistry();
        try
        {
            var colony = registry.Add(float2.zero, null, 8);
            var rules = SimulationRules.Active;
            var breeder = new Fake(70f, 90f) { Colony = colony };
            var rows = new Reason[CreatureReasons.Capacity];
            var cold = new ColdInput { WellFed = 0.2f, Night = true, Winter = true, Warmth = 1f };
            var court = CourtInput.Of(breeder, true, 0f, rules);
            float sink = 0f;
            AllocationAssert.Zero(() =>
            {
                ref readonly var r = ref SimulationRules.Frame;
                int n = CreatureReasons.Fill(rows, in cold, 0.7f, in court, in r);
                sink += rows[n - 1].Value;
            }, 200, "CreatureReasons.Fill");
            Assert.IsFalse(float.IsNaN(sink));
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void EverySourceFieldNamesARealRuleField()
    {
        int named = 0;
        for (int i = 0; i < CreatureReasons.Capacity; i++)
        {
            string field = CreatureReasons.SourceField((ReasonKind)i);
            Assert.IsNotNull(field);
            if (field.Length == 0) continue;
            named++;
            Assert.IsNotNull(typeof(SimulationRules).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic), field);
        }
        Assert.AreEqual(9, named);
    }
}
