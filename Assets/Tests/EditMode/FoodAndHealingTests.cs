using System.Reflection;
using NUnit.Framework;
using UnityEngine;

using TheRavine.EntityControl;

// One body budget, one eating rule, one rest and one passive heal for agents and player bodies.
[Category("Balance")]
public class FoodAndHealingTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static StatsComponent Stats(float maxHealth, float maxEnergy, float hp, float en)
    {
        var stats = new StatsComponent();
        stats.FillComponent(maxHealth, maxEnergy);
        stats.Hp = hp;
        stats.En = en;
        return stats;
    }

    private static PlayerBody NewBody(StatsComponent stats, out MortalityComponent mortality, GeneticParameters genes)
    {
        mortality = new MortalityComponent(stats);
        var body = new PlayerBody();
        body.Configure(in genes, 0f, 0u, stats, mortality, null, SimulationRules.Active);
        return body;
    }

    [Test]
    public void StarvingBodyCanRecoverOnlyWithDigestibleFood()
    {
        var stats = Stats(100f, 100f, 100f, 0f);
        var gut = new DigestionComponent();
        gut.Configure(20f);
        ref readonly var r = ref SimulationRules.Frame;
        Assert.IsTrue(InstinctBits.HungerLatch(false, 0f, 0.3f, 0.6f));
        Assert.Less(gut.Forecast(1f, true, 1f, r.BasalEnergyDrain, in r), 0f);
        var genes = GeneticParameters.Neutral;
        foreach (var kind in new[] { FoodKind.Plant, FoodKind.Meat })
        {
            float young = CreatureCore.EatYield(in genes, kind, 0f, in r);
            float old = CreatureCore.EatYield(in genes, kind, 1f, in r);
            Assert.LessOrEqual(old, young);
            float taken = CreatureCore.Ingest(gut, 10f, old, out float loss, out float overflow);
            Assert.AreEqual(10f, taken + loss + overflow, 1e-5f);
        }
        float before = gut.Stomach;
        gut.Tick(stats, 1f, true, 1f, 1f, in r, out _, out float heat);
        Assert.Greater(stats.En, r.BasalEnergyDrain);
        Assert.AreEqual(before, gut.Stomach + stats.En + heat, 1e-5f);
    }

    [Test]
    public void ForecastCannotConsumeBeyondStomachOrRate()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var gut = new DigestionComponent();
        gut.Configure(50f);
        Assert.Less(gut.Forecast(2f, true, 1f, 0.5f, in r), 0f);
        gut.Ingest(50f);
        Assert.AreEqual(0f, gut.Ingest(1f));
        Assert.Greater(gut.Forecast(2f, true, 1f, 0.5f, in r), gut.Forecast(2f, false, 1f, 0.5f, in r));
        Assert.AreEqual(50f, gut.Stomach);
    }

    [Test]
    public void AnAgentAndAPlayerBodyExpressTheSameBudget()
    {
        var genes = GeneticParameters.Neutral;
        genes.MaxEnergyMul = 1.4f;
        genes.MetabolismMul = 1.2f;
        var prefab = new EntityTuning { MaxHealth = 300f, MaxEnergy = 300f, MoveSpeed = 1f, RunSpeed = 2f, AttackCooldown = 1f };
        var asset = new EntityTuning { MaxHealth = 20f, MaxEnergy = 100f, MoveSpeed = 1f, RunSpeed = 2f, AttackCooldown = 1f };

        var agent = EntityTuning.Express(in prefab, in genes, CasteModifiers.For(Caste.Worker));
        var player = PlayerBody.Express(in asset, in genes, null);

        Assert.AreEqual(agent.MaxHealth, player.MaxHealth);
        Assert.AreEqual(agent.MaxEnergy, player.MaxEnergy);
        Assert.AreEqual(agent.MaxEnergy * SimulationRules.Frame.StomachCapacityFraction, player.MaxEnergy * SimulationRules.Frame.StomachCapacityFraction);
        Assert.AreEqual(agent.BasalDrainMul, player.BasalDrainMul);
        Assert.AreEqual(SimulationRules.Active.BaseMaxHealth, player.MaxHealth, 1e-4f);
        Assert.AreEqual(SimulationRules.Active.BaseMaxEnergy * 1.4f, player.MaxEnergy, 1e-3f);
    }

    [Test]
    public void ABodyTakesItsBudgetFromTheRulesAndNotFromTheTuningItIsBound()
    {
        var stats = Stats(1f, 1f, 1f, 1f);
        var genes = GeneticParameters.Neutral;
        genes.MaxEnergyMul = 1f;
        var body = NewBody(stats, out _, genes);
        body.BindTuning(new EntityTuning { MaxHealth = 5f, MaxEnergy = 7f, MoveSpeed = 1f, RunSpeed = 1f, AttackCooldown = 1f });

        Assert.AreEqual(SimulationRules.Active.BaseMaxHealth, body.Tuning.MaxHealth, 1e-4f);
        Assert.AreEqual(SimulationRules.Active.BaseMaxEnergy, body.Tuning.MaxEnergy, 1e-4f);
        Assert.AreEqual(300f, SimulationRules.Active.BaseMaxEnergy, "the default of the new rule");
    }

    [Test]
    public void IngestBooksTheYieldLossAndTheOverflowLikeTheOldAgentFormula()
    {
        var digestion = new DigestionComponent();
        digestion.Configure(100f);
        digestion.Ingest(90f);

        const float raw = 20f, yield = 0.8f;
        float taken = CreatureCore.Ingest(digestion, raw, yield, out float yieldLoss, out float overflow);

        float gain = raw * yield;
        Assert.AreEqual(10f, taken, 1e-4f);
        Assert.AreEqual(raw - gain, yieldLoss, 1e-4f);
        Assert.AreEqual(gain - taken, overflow, 1e-4f);
        Assert.AreEqual(raw, taken + yieldLoss + overflow, 1e-4f);

        float noStomach = CreatureCore.Ingest(null, raw, yield, out float lost, out float over);
        Assert.AreEqual(0f, noStomach);
        Assert.AreEqual(gain, over, 1e-4f);
        Assert.AreEqual(raw - gain, lost, 1e-4f);
    }

    private PlayerBody EaterWith(float room, out DigestionComponent digestion, out float gain)
    {
        var genes = GeneticParameters.Neutral;
        genes.SatedFill = 1f;
        var body = NewBody(Stats(100f, 100f, 100f, 50f), out _, genes);
        ref readonly var r = ref SimulationRules.Frame;
        gain = r.EatEnergyFood * body.EatYield(FoodKind.Plant, in r);
        digestion = new DigestionComponent();
        digestion.Configure(1000f);
        digestion.Ingest(1000f - room);
        return body;
    }

    private static ObjectInfo Mushroom(out PlayerItemLedger ledger)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        typeof(ObjectInfo).GetField("id", Flags).SetValue(info, (ushort)1);
        info.ConfigureFoodForTests(FoodKind.Plant);
        var item = ScriptableObject.CreateInstance<InventoryItemInfo>();
        typeof(InventoryItemInfo).GetField("_id", Flags).SetValue(item, "mushroom");
        typeof(ObjectInfo).GetField("inventoryItemInfo", Flags).SetValue(info, item);
        ledger = new PlayerItemLedger();
        ledger.Credit(item, 2);
        return info;
    }

    private static void Destroy(ObjectInfo info)
    {
        Object.DestroyImmediate(info.InventoryItemInfo);
        Object.DestroyImmediate(info);
    }

    [Test]
    public void AnEatThatFitsIsTakenWhole()
    {
        var body = EaterWith(1000f, out var digestion, out float gain);
        var info = Mushroom(out var ledger);
        try
        {
            var result = PlayerEating.Try(body, digestion, info, ledger, in SimulationRules.Frame, out float taken, out _);
            Assert.AreEqual(EatResult.Ok, result);
            Assert.AreEqual(gain, taken, 1e-4f);
            Assert.AreEqual(1, ledger.Count(info.InventoryItemInfo));
        }
        finally { Destroy(info); }
    }

    [Test]
    public void AnEatThatDoesNotFitReturnsFullAndKeepsTheItem()
    {
        var body = EaterWith(0f, out var digestion, out float gain);
        digestion.Withdraw(gain * 0.5f);
        var info = Mushroom(out var ledger);
        try
        {
            float before = digestion.Stomach;
            var result = PlayerEating.Try(body, digestion, info, ledger, in SimulationRules.Frame, out float taken, out float damage);

            Assert.AreEqual(EatResult.Full, result);
            Assert.AreEqual(0f, taken);
            Assert.AreEqual(0f, damage);
            Assert.AreEqual(before, digestion.Stomach, 1e-4f);
            Assert.AreEqual(2, ledger.Count(info.InventoryItemInfo));
        }
        finally { Destroy(info); }
    }

    [Test]
    public void AnOverflowWithinTheToleranceIsEatenAndTheRestIsLost()
    {
        var body = EaterWith(0f, out var digestion, out float gain);
        float tolerance = SimulationRules.Frame.EatOverflowTolerance;
        float room = gain * (1f - tolerance * 0.5f);
        digestion.Withdraw(room);
        var info = Mushroom(out var ledger);
        try
        {
            var result = PlayerEating.Try(body, digestion, info, ledger, in SimulationRules.Frame, out float taken, out _);
            Assert.AreEqual(EatResult.Ok, result);
            Assert.AreEqual(room, taken, 1e-3f);
            Assert.AreEqual(1, ledger.Count(info.InventoryItemInfo));
        }
        finally { Destroy(info); }
    }

    [Test]
    public void HungerBlocksRestWithTheSameRuleForAnAgentAndABody()
    {
        var genes = GeneticParameters.Neutral;
        genes.HungerOn = 0.3f;
        genes.HungryRest = 0.5f;
        var stats = Stats(100f, 100f, 100f, 50f);
        var body = NewBody(stats, out _, genes);

        foreach (float fraction in new[] { 0.9f, 0.5f, 0.3f, 0.2f, 0.1f, 0.05f, 0f })
        {
            stats.En = 100f * fraction;
            body.StepHunger();
            bool hungry = fraction < genes.HungerOn;
            bool expected = CreatureCore.RestBlockedByHunger(stats.En, stats.MaxEnergy, hungry, genes.HungerOn, genes.HungryRest);
            Assert.AreEqual(expected, body.RestBlockedByHunger(), $"energy {fraction}");
            Assert.AreEqual(hungry && 1f - fraction / genes.HungerOn > genes.HungryRest, expected, $"energy {fraction}");
        }
        Assert.IsFalse(CreatureCore.RestBlockedByHunger(0f, 100f, false, 0.3f, 0.5f), "a body that is not hungry is never blocked");
    }

    [Test]
    public void ABodyStaysHungryUntilItsEnergyPassesHungerOff()
    {
        var genes = GeneticParameters.Neutral;
        genes.HungerOn = 0.3f;
        genes.HungerOff = 0.5f;
        var stats = Stats(100f, 100f, 100f, 100f);
        var body = NewBody(stats, out _, genes);

        stats.En = 20f;
        body.StepHunger();
        Assert.IsTrue(body.IsHungry);
        stats.En = 40f;
        body.StepHunger();
        Assert.IsTrue(body.IsHungry, "between the two thresholds the latch holds");
        stats.En = 55f;
        body.StepHunger();
        Assert.IsFalse(body.IsHungry);
        stats.En = 40f;
        body.StepHunger();
        Assert.IsFalse(body.IsHungry, "and it does not return until hungerOn");
        Assert.AreEqual(InstinctBits.HungerLatch(true, 0.4f, 0.3f, 0.5f), true);
        Assert.AreEqual(InstinctBits.HungerLatch(false, 0.4f, 0.3f, 0.5f), false);
    }

    [Test]
    public void RestHealMatchesTheFormulaAtTheNestAndAway()
    {
        ref readonly var r = ref SimulationRules.Frame;
        foreach (bool atNest in new[] { false, true })
        foreach (float aura in new[] { 1f, 1.6f })
        {
            var stats = Stats(200f, 100f, 100f, 80f);
            const float step = 2f, mul = 1.25f;
            float rate = r.RestHealRate * (atNest ? r.NestRestHealMul : 1f) * mul * aura;
            float spare = 80f - r.StarvationThreshold - r.RestMinEnergyReserve;
            float heal = Mathf.Min(rate * step, spare / r.RestHealEnergyCost);

            float spent = CreatureCore.StepRestHeal(stats, step, atNest, mul, aura, in r);

            Assert.AreEqual(100f + heal, stats.Hp, 1e-3f, $"hp, nest {atNest}, aura {aura}");
            Assert.AreEqual(heal * r.RestHealEnergyCost, spent, 1e-3f, $"cost, nest {atNest}, aura {aura}");
            Assert.AreEqual(80f - spent, stats.En, 1e-3f);
        }
    }

    [Test]
    public void RestHealStopsAtTheEnergyReserveAndAtFullHealth()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var low = Stats(100f, 100f, 40f, r.StarvationThreshold + r.RestMinEnergyReserve);
        Assert.AreEqual(0f, CreatureCore.StepRestHeal(low, 5f, true, 1f, 1f, in r));
        Assert.AreEqual(40f, low.Hp);

        var whole = Stats(100f, 100f, 100f, 90f);
        Assert.AreEqual(0f, CreatureCore.StepRestHeal(whole, 5f, true, 1f, 1f, in r));
        Assert.AreEqual(90f, whole.En);
    }

    [Test]
    public void WithoutANestThereIsNoNurseAura()
    {
        ref readonly var r = ref SimulationRules.Frame;
        Assert.AreEqual(1f, CreatureCore.NurseAura(null, true, in r));
        Assert.AreEqual(1f, CreatureCore.NurseAura(null, false, in r));
    }

    [Test]
    public void RestStartsOnlyForALiveBodyThatHungerDoesNotBlock()
    {
        var genes = GeneticParameters.Neutral;
        genes.HungerOn = 0.3f;
        genes.HungerOff = 0.5f;
        genes.HungryRest = 0.5f;
        var stats = Stats(100f, 100f, 100f, 100f);
        var body = NewBody(stats, out _, genes);
        var rest = new PlayerRest();

        stats.En = 5f;
        body.StepHunger();
        Assert.AreEqual(RestResult.Hungry, rest.Toggle(body));
        Assert.IsFalse(rest.Resting);

        stats.En = 60f;
        body.StepHunger();
        Assert.AreEqual(RestResult.Started, rest.Toggle(body));
        Assert.IsTrue(rest.Resting);
    }

    [Test]
    public void RestEndsOnASecondToggleAMoveHungerOrDeath()
    {
        var genes = GeneticParameters.Neutral;
        genes.HungerOn = 0.3f;
        genes.HungerOff = 0.5f;
        genes.HungryRest = 0.5f;
        var stats = Stats(100f, 100f, 100f, 80f);
        var body = NewBody(stats, out var mortality, genes);

        var rest = new PlayerRest();
        rest.Toggle(body);
        Assert.AreEqual(RestResult.Ended, rest.Toggle(body), "second toggle");
        Assert.IsFalse(rest.Resting);

        rest.Toggle(body);
        Assert.IsFalse(rest.NoteMove(0.05f, 0.1f), "a move below the minimum keeps the rest");
        Assert.IsTrue(rest.Resting);
        Assert.IsTrue(rest.NoteMove(0.6f, 0.1f), "a move above the minimum ends it");
        Assert.IsFalse(rest.Resting);
        Assert.IsFalse(rest.NoteMove(0.6f, 0.1f), "nothing to end twice");

        rest.Toggle(body);
        Assert.IsFalse(rest.Check(body, out _));
        stats.En = 5f;
        body.StepHunger();
        Assert.IsTrue(rest.Check(body, out RestResult reason));
        Assert.AreEqual(RestResult.Hungry, reason);
        Assert.IsFalse(rest.Resting);

        stats.En = 80f;
        body.StepHunger();
        rest.Toggle(body);
        stats.Hp = 0f;
        Assert.IsTrue(mortality.IsDead);
        Assert.IsTrue(rest.Check(body, out reason));
        Assert.AreEqual(RestResult.Dead, reason);
        Assert.AreEqual(RestResult.Dead, rest.Toggle(body), "a dead body cannot rest");
    }

    [Test]
    public void APassiveHealNeedsAWellFedBodyAndSpareEnergy()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float min = r.WellFedHealMin;

        var hungryBody = Stats(100f, 100f, 50f, 80f);
        Assert.AreEqual(0f, CreatureCore.StepPassiveHeal(hungryBody, min - 0.05f, 10f, in r));
        Assert.AreEqual(50f, hungryBody.Hp);

        var fed = Stats(100f, 100f, 50f, 80f);
        float spent = CreatureCore.StepPassiveHeal(fed, 1f, 10f, in r);
        float healed = fed.Hp - 50f;
        Assert.AreEqual(r.WellFedHealRate * 10f, healed, 1e-3f);
        Assert.AreEqual(healed * r.RestHealEnergyCost, spent, 1e-3f);
        Assert.AreEqual(80f - spent, fed.En, 1e-3f);

        var empty = Stats(100f, 100f, 50f, r.StarvationThreshold + r.RestMinEnergyReserve);
        Assert.AreEqual(0f, CreatureCore.StepPassiveHeal(empty, 1f, 10f, in r));
        Assert.AreEqual(50f, empty.Hp);
    }

    [Test]
    public void ThePassiveHealIsAnOutflowSoTheLedgerBalances()
    {
        ref readonly var r = ref SimulationRules.Frame;
        var stats = Stats(100f, 100f, 50f, 80f);
        var flows = new EnergyFlows();
        float inflowBefore = flows.Inflow, outflowBefore = flows.Outflow;
        float energyBefore = stats.En;

        flows.HealPassive += CreatureCore.StepPassiveHeal(stats, 1f, 10f, in r);

        Assert.AreEqual(inflowBefore, flows.Inflow);
        Assert.AreEqual(outflowBefore + (energyBefore - stats.En), flows.Outflow, 1e-4f);
        var sum = new EnergyFlows();
        sum.Add(in flows);
        Assert.AreEqual(flows.HealPassive, sum.HealPassive, 1e-6f);
    }

    [Test]
    public void TheNewRulesHaveTheirDefaults()
    {
        var rules = SimulationRules.Active;
        Assert.AreEqual(0.5f, rules.WellFedHealRate);
        Assert.AreEqual(0.3f, rules.WellFedHealMin);
        Assert.AreEqual(0.25f, rules.EatOverflowTolerance);
        Assert.AreEqual(300f, rules.BaseMaxEnergy);
        Assert.AreEqual(0.5f, rules.WellFedActiveFill);
    }

    [Test]
    public void AnActiveBodyGrowsWellFedOnlyWithAFullEnoughStomach()
    {
        ref readonly var r = ref SimulationRules.Frame;
        foreach (bool resting in new[] { false, true })
        foreach (float fill in new[] { 0.1f, 0.9f })
        {
            var stats = Stats(100f, 1000f, 100f, 0f);
            var digestion = new DigestionComponent();
            digestion.Configure(100f);
            digestion.Ingest(100f * fill);
            digestion.Tick(stats, 0.01f, resting, 1f, 1f, in r, out _, out _);

            bool grows = resting || digestion.Fill >= r.WellFedActiveFill;
            Assert.AreEqual(grows, digestion.WellFed > 0f, $"resting {resting}, fill {fill}");
        }
    }
}
