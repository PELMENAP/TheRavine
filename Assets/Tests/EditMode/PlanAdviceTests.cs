using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl.Virology;

[Category("Core")]
public class PlanAdviceTests
{
    [Test]
    public void IndividualHintsAreDisjoint()
    {
        ulong used = 0;
        foreach (PlanHint flag in System.Enum.GetValues(typeof(PlanHint)))
        {
            ulong bit = (ulong)flag;
            if (bit == 0) continue;
            Assert.AreEqual(0UL, bit & (bit - 1), flag.ToString());
            Assert.AreEqual(0UL, used & bit, flag.ToString());
            used |= bit;
        }
        Assert.AreEqual(0UL, (1UL << 42) & (ulong)(PlanHint.RememberedFood | PlanHint.RememberedSupply | PlanHint.Refuge));
    }

    private const int LstmHidden = 32;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
    }

    [TearDown]
    public void TearDown()
    {
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    private void Set(string field, object value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private struct State
    {
        public string          Name;
        public PlanAdviceInput Advice;
        public EffectModifiers Mods;
        public bool            RestBlocked;
        public bool            Leader;
    }

    private static GeneticParameters AdviceGenes()
    {
        var genes = GeneticParameters.Neutral;
        var values = GeneticParameters.AsSpan(ref genes);
        for (int i = 0; i < GeneticParameters.PlanBiasCount; i++)
            values[GeneticParameters.IdxPlanBias0 + i] = 0.2f * i - 0.7f;
        genes.HandleBias = -0.3f;
        return genes;
    }

    private static State[] States(GeneticParameters genes)
    {
        PlanAdviceInput Input(int caste) => new PlanAdviceInput
        {
            NightRestMul = genes.NightRestMul, CasteAffinityMul = genes.CasteAffinityMul, Caste = caste,
        };

        var calm = Input(PlanBias.NoCaste);

        var fight = Input((int)Caste.Soldier);
        fight.Alarm = 0.7f;
        fight.AlarmHunt = true;
        fight.CasteHuntBias = 0.4f;
        fight.OnForeignTerritory = true;
        fight.Scarcity = 0.6f;
        fight.Ghrelin = 0.3f;

        var fear = Input((int)Caste.Worker);
        fear.Alarm = 0.9f;
        fear.WinterApproach = 0.8f;
        fear.NightAtNest = true;
        fear.Quorum = true;
        fear.Pressure = 0.5f;
        fear.Scarcity = 0.2f;

        var starving = Input((int)Caste.Scout);
        starving.Ghrelin = 1f;
        starving.Scarcity = 1f;

        var ill = EffectModifiers.Neutral;
        ill.WanderBias = 0.3f;
        ill.HuntBias = -0.2f;
        ill.ForageBias = 0.5f;
        ill.SocialBias = 0.25f;
        ill.FleeBias = 0.15f;
        ill.Frenzy = 0.6f;
        ill.FearInvert = 0.35f;
        ill.BiteSeek = 0.45f;
        ill.HomeCompulsion = 0.55f;
        ill.Isolate = 0.65f;

        return new[]
        {
            new State { Name = "calm", Advice = calm, Mods = EffectModifiers.Neutral },
            new State { Name = "alarm to hunt, foreign land", Advice = fight, Mods = EffectModifiers.Neutral, Leader = true },
            new State { Name = "alarm to flee, winter night, quorum", Advice = fear, Mods = EffectModifiers.Neutral },
            new State { Name = "starving, sick, rest blocked", Advice = starving, Mods = ill, RestBlocked = true },
            new State { Name = "sick under alarm with a leader", Advice = fear, Mods = ill, Leader = true },
        };
    }

    private static float[] Leader()
    {
        var probs = new float[PlanCatalog.Count];
        for (int p = 0; p < probs.Length; p++) probs[p] = p == 0 ? 0f : p / 36f;
        return probs;
    }

    private static float[] Utility()
    {
        var prior = new float[PlanCatalog.Count];
        for (int p = 0; p < prior.Length; p++) prior[p] = 0.2f * p - 0.7f;
        return prior;
    }

    // The formula as it stood before advice got its own channel: every term added to one array in the old order.
    private static float[] OldBias(in State s, in GeneticParameters genes, in SimulationRules.RulesFrame r)
    {
        var x = s.Advice;
        var m = s.Mods;
        var bias = new float[PlanCatalog.Count];
        var goal = new float4(m.WanderBias, m.HuntBias + m.Frenzy * r.FrenzyHuntBias, m.ForageBias, m.SocialBias);
        float flee = m.FleeBias - m.Frenzy * r.FrenzyFleeSuppress;
        if (x.Alarm > 0f)
        {
            if (x.AlarmHunt) goal.y += x.Alarm * r.AlarmHuntBias;
            else
            {
                goal.x += x.Alarm * r.AlarmSurviveBias;
                flee   += x.Alarm * r.AlarmFleeBias;
            }
        }
        for (int p = 0; p < bias.Length; p++) bias[p] = goal[(int)PlanCatalog.GoalOf((PlanKind)p)];
        bias[(int)PlanKind.Flee] += flee - m.FearInvert * r.FearInvertStrength;
        bias[(int)PlanKind.Hunt] += m.BiteSeek * r.BiteSeekHuntBias;
        if (!s.RestBlocked) bias[(int)PlanKind.Rest] += m.HomeCompulsion * r.HomeCompulsionRestBias;
        bias[(int)PlanKind.Patrol] += m.Isolate * r.IsolateStrength;
        bias[(int)PlanKind.Harvest] += x.WinterApproach * r.PreWinterHarvestBias;
        if (x.NightAtNest) bias[(int)PlanKind.Rest] += r.NightRestBias * genes.NightRestMul;
        float forage = r.HungerForageBias * x.Ghrelin;
        if (x.OnForeignTerritory)
        {
            bias[(int)PlanKind.Hunt] -= r.ForeignTerritoryHuntDrop;
            forage += r.ScarcityForeignForageBias * x.Scarcity;
        }
        bias[(int)PlanKind.Graze] += forage;
        bias[(int)PlanKind.Seek] += forage;
        bias[(int)PlanKind.Rest] -= r.HungerRestDrop * x.Ghrelin;
        bias[(int)PlanKind.Migrate] += r.ScarcityMigrateBias * x.Scarcity;
        if (x.Quorum) bias[(int)PlanKind.Migrate] += r.QuorumMigrateBias;
        bias[(int)PlanKind.Migrate] += r.PressureMigrateBias * x.Pressure;
        bias[(int)PlanKind.Hunt] += x.CasteHuntBias;
        for (int p = 0; p < bias.Length; p++)
            bias[p] += genes.PlanBias(p) + (x.Caste >= 0 ? r.CasteAffinityLog[x.Caste * PlanCatalog.Count + p] * genes.CasteAffinityMul : 0f);
        if (s.Leader)
        {
            var probs = Leader();
            for (int p = 0; p < bias.Length; p++) bias[p] += r.LeaderPriorWeight * math.log(math.max(probs[p], r.LeaderPriorFloor));
        }
        var prior = Utility();
        for (int p = 0; p < bias.Length; p++) bias[p] += r.UtilityPriorWeight * prior[p];
        return bias;
    }

    private static float[] NewBias(in State s, in GeneticParameters genes, in SimulationRules.RulesFrame r, float weight, float[] own)
    {
        var advice = new float[PlanCatalog.Count];
        var bias   = new float[PlanCatalog.Count];
        PlanBias.Own(own, in s.Mods, s.RestBlocked, in genes, in r);
        PlanBias.Advice(advice, in s.Advice, in r);
        if (s.Leader) PlanBias.LeaderPrior(advice, Leader(), in r);
        PlanBias.UtilityPrior(advice, Utility(), in r);
        PlanBias.Combine(bias, own, advice, weight);
        return bias;
    }

    [Test]
    public void FullWeightKeepsTheOldBias()
    {
        Assert.AreEqual(1f, _rules.HintWeight);
        ref readonly var r = ref SimulationRules.Frame;
        var genes = AdviceGenes();
        foreach (var s in States(genes))
        {
            var expected = OldBias(in s, in genes, in r);
            var actual   = NewBias(in s, in genes, in r, r.HintWeight, new float[PlanCatalog.Count]);
            for (int p = 0; p < PlanCatalog.Count; p++) Assert.AreEqual(expected[p], actual[p], 1e-5f, $"{s.Name}: {(PlanKind)p}");
        }
    }

    [Test]
    public void ZeroWeightLeavesOnlyTheVirusAndTheInbornTaste()
    {
        Set("hintWeight", 0f);
        ref readonly var r = ref SimulationRules.Frame;
        var genes = AdviceGenes();
        foreach (var s in States(genes))
        {
            var m   = s.Mods;
            var own = new float[PlanCatalog.Count];
            var actual = NewBias(in s, in genes, in r, r.HintWeight, own);
            for (int p = 0; p < PlanCatalog.Count; p++) Assert.AreEqual(own[p], actual[p], 1e-6f, $"{s.Name}: {(PlanKind)p}");

            Assert.AreEqual(m.ForageBias + genes.PlanBias((int)PlanKind.Harvest), actual[(int)PlanKind.Harvest], 1e-5f, s.Name);
            Assert.AreEqual(m.WanderBias + genes.PlanBias((int)PlanKind.Migrate), actual[(int)PlanKind.Migrate], 1e-5f, s.Name);
            Assert.AreEqual(m.WanderBias + m.Isolate * r.IsolateStrength + genes.PlanBias((int)PlanKind.Patrol),
                actual[(int)PlanKind.Patrol], 1e-5f, s.Name);
        }
    }

    [Test]
    public void TheWeightIsTheRuleTimesTheMultiplierOfTheAgent()
    {
        ContextSlabs.Reserve(8);
        var brain = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        var ctx = brain.CreateContext();
        try
        {
            Assert.AreEqual(1f, ctx.HintWeight(in SimulationRules.Frame));
            Set("hintWeight", 1.5f);
            Assert.AreEqual(1.5f, ctx.HintWeight(in SimulationRules.Frame));
            ctx.HintMul = 0.5f;
            Assert.AreEqual(0.75f, ctx.HintWeight(in SimulationRules.Frame));
        }
        finally
        {
            ctx.Dispose();
            brain.Dispose();
            ContextSlabs.DisposeAll();
        }
    }

    // EntryMask as it stood before the opinions left it.
    private static int OldEntryMask(PlanKind plan, PlanHint h)
    {
        switch (plan)
        {
            case PlanKind.Graze when (h & PlanHint.Sated) != 0: return 0;
            case PlanKind.Flee when (h & PlanHint.Threat) == 0: return 0;
            case PlanKind.Seek when (h & (PlanHint.Hungry | PlanHint.StorageLow)) == 0: return 0;
        }
        return PlanCatalog.EntryMask(plan, h);
    }

    [Test]
    public void LawAndOpinionTogetherAreTheOldMask()
    {
        var rng = new Unity.Mathematics.Random(4242u);
        for (int p = 0; p < PlanCatalog.Count; p++)
        {
            var plan = (PlanKind)p;
            for (int i = 0; i < 4096; i++)
            {
                var h = (PlanHint)(rng.NextUInt() & 0x3FFFFFFFu);
                Assert.AreEqual(OldEntryMask(plan, h) != 0, PlanCatalog.IsAdmissible(plan, h, -1), $"{plan}: {h}");
            }
        }
    }

    [Test]
    public void OpinionsLeaveTheLawInPlace()
    {
        int move = 1 << (int)EntityAction.MoveTo;
        int eat  = 1 << (int)EntityAction.Eat;

        Assert.AreEqual(move, PlanCatalog.EntryMask(PlanKind.Graze, PlanHint.Sated | PlanHint.FoodVisible));
        Assert.IsTrue(PlanCatalog.IsAdvisedAgainst(PlanKind.Graze, PlanHint.Sated | PlanHint.FoodVisible));
        Assert.AreEqual(0, PlanCatalog.EntryMask(PlanKind.Graze, PlanHint.Sated | PlanHint.FoodVisible | PlanHint.FoodInRange));
        Assert.AreEqual(0, PlanCatalog.EntryMask(PlanKind.Graze, PlanHint.Sated | PlanHint.NestHasFood), "no eating when sated");
        Assert.AreEqual(0, PlanCatalog.EntryMask(PlanKind.Graze, PlanHint.None), "no target");

        Assert.AreEqual(move, PlanCatalog.EntryMask(PlanKind.Flee, PlanHint.None));
        Assert.IsTrue(PlanCatalog.IsAdvisedAgainst(PlanKind.Flee, PlanHint.None));
        Assert.IsFalse(PlanCatalog.IsAdvisedAgainst(PlanKind.Flee, PlanHint.Threat));

        Assert.AreEqual(move, PlanCatalog.EntryMask(PlanKind.Seek, PlanHint.Sated));
        Assert.AreEqual(0, PlanCatalog.EntryMask(PlanKind.Seek, PlanHint.Sated | PlanHint.FoodInRange) & eat);
        Assert.IsTrue(PlanCatalog.IsAdvisedAgainst(PlanKind.Seek, PlanHint.Sated));
        Assert.IsFalse(PlanCatalog.IsAdvisedAgainst(PlanKind.Seek, PlanHint.StorageLow));

        Assert.IsFalse(PlanCatalog.IsFeasible(PlanKind.Hunt, PlanHint.PreyNear, -1), "not enough energy");
        Assert.IsFalse(PlanCatalog.IsFeasible(PlanKind.Seek, PlanHint.None, ~move), "caste mask");
    }

    [Test]
    public void StandingIsAdvisedAgainstOnlyForAHungryAgentWithAnotherActionOpen()
    {
        int idle = 1 << (int)EntityAction.Idle;
        int move = 1 << (int)EntityAction.MoveTo;
        Assert.AreEqual(idle, PlanCatalog.ExecAgainst(PlanKind.Patrol, PlanHint.Hungry, idle | move));
        Assert.AreEqual(0, PlanCatalog.ExecAgainst(PlanKind.Patrol, PlanHint.Hungry, idle));
        Assert.AreEqual(0, PlanCatalog.ExecAgainst(PlanKind.Patrol, PlanHint.None, idle | move));
        Assert.AreEqual(0, PlanCatalog.ExecAgainst(PlanKind.Rest, PlanHint.Hungry, idle | move));
    }

    [TestCase(PlanKind.Graze, PlanHint.Sated)]
    [TestCase(PlanKind.Graze, PlanHint.Sated | PlanHint.FoodVisible | PlanHint.FoodInRange)]
    [TestCase(PlanKind.Flee, PlanHint.None)]
    [TestCase(PlanKind.Seek, PlanHint.None)]
    [TestCase(PlanKind.Seek, PlanHint.Sated)]
    [TestCase(PlanKind.Seek, PlanHint.Sated | PlanHint.FoodVisible)]
    public void APlanAgainstAdviceDoesNotFailOnItsFirstStep(PlanKind plan, PlanHint h)
    {
        foreach (var status in new[] { EntityCommandStatus.Completed, EntityCommandStatus.Failed })
        {
            var p = new PlanProgress { Kind = plan, MaxFailures = 2 };
            PlanCatalog.Init(ref p);
            p.Legs = 4;
            Assert.IsTrue(PlanCatalog.IsAdvisedAgainst(plan, h));
            Assert.AreNotEqual(PlanCatalog.Fail, PlanCatalog.Next(ref p, h, status, (int)EntityAction.MoveTo), $"{plan} {h} {status}");
        }
    }

    // Decides again and again in one state and counts the plans.
    private Dictionary<PlanKind, int> Decide(PlanHint hints, ColonyArm arm, int rounds)
    {
        ContextSlabs.Reserve(8);
        var brain = new SharedHierarchicalBrain(InputVectorizer.VectorSize, LstmHidden);
        brain.SetArm(arm, false);
        var ctx = brain.CreateContext();
        // The founder's temperature is random: a hot softmax lets even a mask of 30 leak.
        ctx.CoordMLP.Params.SoftmaxTemperature = 1f;
        for (int g = 0; g < ctx.ExecMLPs.Length; g++) ctx.ExecMLPs[g].Params.SoftmaxTemperature = 1f;
        var counts = new Dictionary<PlanKind, int>();
        try
        {
            var x = new float[InputVectorizer.VectorSize];
            for (int i = 0; i < x.Length; i++) x[i] = 0.1f * Mathf.Sin(1f + i * 0.37f);
            float t = 0f;
            for (int i = 0; i < rounds; i++)
            {
                t += 1000f;
                ctx.PlanHints = hints;
                ctx.CasteMask = -1;
                brain.BeginDecisionBatch();
                int slot = brain.EnqueueDecision(ctx, x, t, 0.05f);
                brain.RunDecisions();
                brain.CompletePending();
                if (!brain.TryGetDecision(slot, out var decision)) continue;
                counts.TryGetValue(decision.Plan, out int seen);
                counts[decision.Plan] = seen + 1;
                brain.CompleteDecision(in decision, 0f, ctx, t + 1f, EntityCommandStatus.Completed);
                brain.ApplyPendingGradients();
            }
        }
        finally
        {
            brain.CompletePending();
            ctx.Dispose();
            brain.Dispose();
            ContextSlabs.DisposeAll();
        }
        return counts;
    }

    private const PlanHint SatedHints = PlanHint.Sated | PlanHint.HasNest | PlanHint.HasHome | PlanHint.AtNest;

    [Test]
    public void WithoutTheCostOfOpinionsASatedAgentMaySeekAndTheImpossibleStaysImpossible()
    {
        Set("hintMaskBias", 0f);
        var counts = Decide(SatedHints, ColonyArm.Control, 600);
        Assert.IsTrue(counts.ContainsKey(PlanKind.Seek), "a sated agent was never given Seek");
        Assert.IsFalse(counts.ContainsKey(PlanKind.Graze), "no food to graze");
        Assert.IsFalse(counts.ContainsKey(PlanKind.Hunt), "no prey");
        Assert.IsFalse(counts.ContainsKey(PlanKind.Migrate), "no urge to migrate");
    }

    [Test]
    public void ACostAsHighAsTheLawIsABan()
    {
        Assert.AreEqual(4f, _rules.HintMaskBias);
        Set("hintMaskBias", _rules.PlanMaskBias);
        var counts = Decide(SatedHints, ColonyArm.Control, 300);
        Assert.IsFalse(counts.ContainsKey(PlanKind.Seek));
        Assert.IsFalse(counts.ContainsKey(PlanKind.Flee));
    }

    [Test]
    public void TheNullPolicyDrawsFromLawAndOpinionTogetherAtAnyCost()
    {
        Set("hintMaskBias", 0f);
        var counts = Decide(SatedHints, ColonyArm.NullPolicy, 300);
        Assert.Greater(counts.Count, 1);
        foreach (var pair in counts) Assert.IsTrue(PlanCatalog.IsAdmissible(pair.Key, SatedHints, -1), $"{pair.Key}");
    }

    [Test]
    public void PlansAgainstAdviceAreCountedAmongTheStarted()
    {
        var s = new ColonyStats();
        s.RecordPlan(PlanKind.Seek, EntityCommandStatus.Completed, InterruptCause.Other, 5f, 5f, 0f, true);
        s.RecordPlan(PlanKind.Seek, EntityCommandStatus.Failed, InterruptCause.Other, 5f, 5f, 0f);
        Assert.AreEqual(1, s.PlansAgainstAdvice);
        Assert.AreEqual(2, s.PlansStarted[(int)PlanKind.Seek]);
        CollectionAssert.Contains(SimulationLog.BuildHeader(false, false).Split(','), "plan_against_advice_share");
    }

    [Test]
    public void PersonalOpportunitiesIncreaseAdviceWithoutPenalizingRest()
    {
        var advice = new float[PlanCatalog.Count];
        var baseline = new float[PlanCatalog.Count];
        var input = new PlanAdviceInput { Caste = -1 };
        PlanBias.Advice(baseline, in input, in SimulationRules.Frame);
        input.RememberedSupply = input.RememberedFood = input.Explore = true;
        PlanBias.Advice(advice, in input, in SimulationRules.Frame);
        foreach (var p in new[] { PlanKind.Patrol, PlanKind.Harvest, PlanKind.Seek })
            Assert.Greater(advice[(int)p], baseline[(int)p]);
        Assert.AreEqual(baseline[(int)PlanKind.Rest], advice[(int)PlanKind.Rest]);
    }
}
