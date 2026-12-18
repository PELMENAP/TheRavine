using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;

public static class CreatureCore
{
    public static float DayPhase(ref DayCycle dayCycle)
    {
        if (dayCycle == null && !ServiceLocator.Services.TryGet(out dayCycle)) return 0f;
        return dayCycle.NormalizedTime.CurrentValue;
    }

    public static bool IsNightPhase(float phase, in SimulationRules.RulesFrame r)
        => r.NightStart > r.NightEnd
            ? phase >= r.NightStart || phase < r.NightEnd
            : phase >= r.NightStart && phase < r.NightEnd;

    public static float WellFedFactor(float wellFed, in SimulationRules.RulesFrame r)
        => 1f - r.WellFedBasalReduction * wellFed;

    public static float NightFactor(bool exposedAtNight, in SimulationRules.RulesFrame r)
        => exposedAtNight ? r.NightOutsideDrainMul : 1f;

    public static float FeverFactor(float fever, in SimulationRules.RulesFrame r)
        => 1f + fever * r.FeverDrainMul;

    public static float SeasonFactor(bool winter, bool dormant, in SimulationRules.RulesFrame r)
        => dormant ? r.HibernateDrainMul : winter ? r.WinterDrainMul : 1f;

    public static float EnvironmentDrainMul(float wellFed, bool exposedAtNight, float fever, bool winter,
        in SimulationRules.RulesFrame r, bool dormant = false)
        => WellFedFactor(wellFed, in r)
         * NightFactor(exposedAtNight, in r)
         * FeverFactor(fever, in r)
         * SeasonFactor(winter, dormant, in r);

    public static bool Sheltered(MapGenerator map, float2 position, in SimulationRules.RulesFrame r)
        => r.SheltersEnabled && map != null
           && map.HasRoofAt(Position2Int.Pack((int)math.floor(position.x), (int)math.floor(position.y)));

    public static bool ExposedAtNight(bool night, bool atNest, bool sheltered)
        => night && !(atNest || sheltered);

    public const int StressCalm = 0;
    public const int StressStressed = 1;
    public const int StressHigh = 2;

    public static bool IsHungry(float energyFraction, in SimulationRules.RulesFrame r)
        => r.StressHungerThreshold > 0f && energyFraction < r.StressHungerThreshold;

    public static float HungerStressRate(float energyFraction, in SimulationRules.RulesFrame r)
    {
        if (!r.StressSourcesEnabled || !IsHungry(energyFraction, in r)) return 0f;
        return r.StressHungerRate * math.saturate(1f - energyFraction / r.StressHungerThreshold);
    }

    public static float ColdStressRate(float environmentDrainMul, bool exposed, in SimulationRules.RulesFrame r)
        => r.StressSourcesEnabled && exposed ? r.StressColdRate * math.max(0f, environmentDrainMul - 1f) : 0f;

    public static float LonelyStressRate(float aloneSeconds, in SimulationRules.RulesFrame r)
        => r.StressSourcesEnabled && aloneSeconds > r.LonelinessWindow ? r.StressLonelyRate : 0f;

    public static float ContagionStressRate(int alarmed, int near, in SimulationRules.RulesFrame r)
        => r.StressSourcesEnabled && r.StressContagionEnabled && near > 0
            ? r.StressContagionRate * math.saturate((float)alarmed / near) : 0f;

    public static float StepAloneSeconds(float aloneSeconds, bool hasKin, float dt)
        => hasKin ? 0f : aloneSeconds + dt;

    public static float SmoothStress(float smooth, float raw, float dt, in SimulationRules.RulesFrame r)
    {
        if (r.StressSmoothTau <= 0f) return raw;
        return smooth + (raw - smooth) * (1f - math.exp(-dt / r.StressSmoothTau));
    }

    public static int NextStressLevel(int level, float smooth, in SimulationRules.RulesFrame r)
    {
        if (level >= StressHigh)
        {
            if (smooth >= r.StressHighExit) return StressHigh;
            level = StressStressed;
        }
        else if (level == StressStressed && smooth >= r.StressHighEnter) return StressHigh;

        if (level == StressStressed) return smooth >= r.StressStressedExit ? StressStressed : StressCalm;
        return smooth >= r.StressStressedEnter ? (smooth >= r.StressHighEnter ? StressHigh : StressStressed) : StressCalm;
    }

    public static float StressEffect(float smooth, int level, in SimulationRules.RulesFrame r)
        => r.StressSourcesEnabled && level > StressCalm ? math.saturate(smooth) : 0f;

    public static float StressDrainMul(float effect, in SimulationRules.RulesFrame r)
        => 1f + r.StressDrainMul * effect;

    public static float StressRadiusMul(float effect, in SimulationRules.RulesFrame r)
        => math.max(1f - r.StressRadiusShrink * effect, 0.05f);

    public static float StressDiscountPower(float effect, in SimulationRules.RulesFrame r)
        => 1f + r.StressDiscountMul * effect;

    public static float StressLearningScale(float effect, in SimulationRules.RulesFrame r)
        => math.max(r.StressLrFloor, 1f - r.StressLrMul * effect);

    public static float CritterStrikePower(in EntityTuning tuning, in SimulationRules.RulesFrame r)
        => tuning.AttackDamage * r.CritterStrikePower;

    public static bool StrikeCritter(ChunkFoodIndex index, float2 from, in EntityTuning tuning,
        in SimulationRules.RulesFrame r, out float energy)
    {
        energy = 0f;
        var critters = index?.Critters;
        return critters != null && critters.TryStrike(from, tuning.AttackRange, CritterStrikePower(in tuning, in r), out energy);
    }

    // Seed carrying: one rule for every body that eats fruit (agents, critters, the player's body). A body with a free gut keeps
    // cellSeedShare of the fruit as a seed; the rest is food. The origin block passes to the gut or is freed here, never leaked.
    // Returns the energy that left the food and sits in the gut; the caller eats the nutrition without it.
    public static float TakeSeed(ref SeedGut gut, ISeedSite site, int origin, float nutrition, in SimulationRules.RulesFrame r,
        ref EnergyFlows flows)
    {
        if (origin < 0) return 0f;
        float energy = nutrition * r.CellSeedShare;
        if (gut.Held || site == null || !(energy > 0f) || !(r.CellSeedGutSeconds > 0f))
        {
            site?.FreeOrigin(origin);
            return 0f;
        }

        gut = new SeedGut { Block = origin, Timer = r.CellSeedGutSeconds, Energy = energy };
        flows.GutHold += energy;
        return energy;
    }

    public static bool SeedDue(ref SeedGut gut, float dt)
    {
        if (!gut.Held) return false;
        gut.Timer -= dt;
        return gut.Timer <= 0f;
    }

    // Drops the seed where the body stands. A seed the world cannot take (water, no chunk, full queue) or that is dropped by a
    // dying carrier returns its energy to the soil there.
    public static void DropSeed(ref SeedGut gut, float2 position, ISeedSite site, bool plant, ref EnergyFlows flows)
    {
        if (!gut.Held) return;
        if (site != null)
        {
            if (!(plant && site.TryPlantSeed(position, gut.Block, gut.Energy)))
            {
                float stored = site.ReturnSeedToSoil(position, gut.Energy);
                flows.SoilReturn += stored;
                flows.GutRelease += stored;
            }
            site.FreeOrigin(gut.Block);
        }
        gut = SeedGut.Empty;
    }

    public static float StressHabitMul(float effect, float mul)
        => 1f + mul * effect;

    public static float StressHabitMul(float effect, in SimulationRules.RulesFrame r)
        => StressHabitMul(effect, r.StressHabitMul);

    public static float StressAbandonChance(float effect, in SimulationRules.RulesFrame r)
        => r.StressAbandonChance * effect;

    // The harm of a toxin dose, one rule for every body: a critter pays it from its energy, an agent takes it as damage.
    public static float ToxinCost(float dose, in SimulationRules.RulesFrame r) => math.max(dose, 0f) * r.CritterToxinCost;

    public static float ImmuneUpkeepMul(in GeneticParameters genes, SimulationRules r)
        => 1f + genes.ImmuneInvestment * r.ImmuneUpkeep;

    public static float MaxAge(in GeneticParameters genes, float baseMaxAge) => baseMaxAge * genes.MaxAgeMul;

    public static float AgeFraction(float age, float maxAge) => age / math.max(maxAge, 1f);

    public static float Senescence(float ageFraction, in SimulationRules.RulesFrame r)
    {
        float onset = math.saturate(r.SenescenceOnset);
        return math.saturate((ageFraction - onset) / math.max(1f - onset, 1e-3f));
    }

    public static float SenescenceUpkeepMul(float senescence, in SimulationRules.RulesFrame r)
        => 1f + r.SenescenceUpkeep * senescence;

    public static float SenescenceDigestMul(float senescence, in SimulationRules.RulesFrame r)
        => 1f - r.SenescenceDigestLoss * senescence;

    public static float SenescenceSpeedMul(float senescence, in SimulationRules.RulesFrame r)
        => 1f - r.SenescenceSpeedLoss * senescence;

    public static float EatYield(in GeneticParameters genes, FoodKind kind, float senescence, in SimulationRules.RulesFrame r)
    {
        float g = genes.DietCarnivory;
        float diet = kind == FoodKind.Meat ? math.lerp(r.DietMeatFloor, 1f, g) : math.lerp(1f, r.DietPlantFloor, g);
        return diet * SenescenceDigestMul(senescence, in r);
    }

    public static bool CheckAgeDeath(float age, float maxAge, StatsComponent stats, MortalityComponent mortality)
    {
        if (age < maxAge) return false;
        mortality.NoteHarm(DeathCause.Age, 0f);
        stats.Hp = 0f;
        return true;
    }

    public static bool CanReproduce(float energy, float health, float energyCost, float healthCost)
        => energy >= energyCost && health >= healthCost;

    public static bool ConsentEnergyHolds(float energyFraction, in SimulationRules.RulesFrame r)
        => energyFraction > r.MateConsentMinEnergy;

    public static bool AcceptsMate(bool courting, float energyFraction, in SimulationRules.RulesFrame r)
        => !r.MateConsentEnabled || (courting && ConsentEnergyHolds(energyFraction, in r));

    public static float EnergyFraction(StatsComponent stats)
        => stats != null && !stats.IsDisposed && stats.MaxEnergy > 0f ? math.saturate(stats.En / stats.MaxEnergy) : 0f;

    public static float SelectionFitness(float personal, float colonyScore, float stored, in SimulationRules.RulesFrame r)
        => r.FitnessPersonalWeight * personal + r.FitnessColonyWeight * (colonyScore + stored / math.max(r.NestStorageNorm, 1e-3f));

    public static bool StepResidence(ref NestResidence residence, ColonyRegistry colonies, float2 p, float dt,
        in SimulationRules.RulesFrame r, out ColonyState joined)
    {
        joined = colonies != null ? colonies.NestAt(p) : null;
        if (!residence.Step(joined != null ? joined.ColonyId : 0, dt, r.ColonyJoinSeconds))
        {
            joined = null;
            return false;
        }
        residence.Reset();
        return true;
    }

    public static VirologyComponent CreateVirology(in GeneticParameters genes, VirologyComponent parent, SimulationRules r)
    {
        var virology = new VirologyComponent();
        uint seed = (uint)RavineRandom.RangeInt(1, int.MaxValue);
        if (parent != null && parent.IsCreated && !parent.IsDisposed)
            virology.FillFromParent(parent, in genes, seed);
        else
            virology.FillComponent(in genes, seed);
        virology.SetImmuneStrength(math.lerp(r.ImmuneThresholdMin, r.ImmuneThresholdMax, genes.ImmuneInvestment));
        return virology;
    }

    public static void ReadVitals(StatsComponent stats, VirologyComponent virology,
        out float hp, out float energy, out float viral)
    {
        hp     = 0f;
        energy = 0f;
        viral  = 0f;
        if (stats == null || stats.IsDisposed) return;
        hp     = stats.MaxHealth > 0f ? math.saturate(stats.Hp / stats.MaxHealth) : 0f;
        energy = stats.MaxEnergy > 0f ? math.saturate(stats.En / stats.MaxEnergy) : 0f;
        virology?.TryGetViralInputs(out viral, out _, out _);
    }

    public static void StepVirology(VirologyComponent virology, StatsComponent stats, MortalityComponent mortality,
        float dt, in HostState host)
    {
        float hpBefore = stats.Hp;
        virology.Step(stats, dt, in host);
        if (stats.Hp < hpBefore) mortality.NoteHarm(DeathCause.Virus, stats.Hp);
    }

    public static void Metabolize(StatsComponent stats, MortalityComponent mortality, float dt, float movementEnergy,
        float metabolismMultiplier, float basalMul, in SimulationRules.RulesFrame r, out float metabolismCredit)
        => Metabolize(stats, mortality, dt, movementEnergy, metabolismMultiplier, basalMul, in r,
            0f, out metabolismCredit, out _, out _, out _, out _, out _, out _);

    public static float ReleaseFuel(WarmthField warmth, EnergyLedger ledger, float2 position, int amount, in SimulationRules.RulesFrame r)
    {
        float heat = amount * r.ObjectFuelHeatPerUnit;
        if (warmth == null || !(heat > 0f) || !math.isfinite(heat)) return 0f;
        warmth.Add(warmth.Index(position), heat);
        if (ledger != null)
        {
            ledger.Flows.FuelHeat += heat;
            ledger.Flows.WarmthEmit += heat;
        }
        return heat;
    }

    public static float EmitHeld(WarmthField warmth, EnergyLedger ledger, float2 position, float heatPerSecond, float dt)
    {
        float heat = heatPerSecond * dt;
        if (warmth == null || !(heat > 0f) || !math.isfinite(heat)) return 0f;
        warmth.Add(warmth.Index(position), heat);
        if (ledger != null)
        {
            ledger.Flows.FuelHeat += heat;
            ledger.Flows.WarmthEmit += heat;
        }
        return heat;
    }

    public static float DepositFuel(WarmthField warmth, EnergyLedger ledger, ColonyStats stats, float2 position, int amount, in SimulationRules.RulesFrame r)
    {
        float heat = ReleaseFuel(warmth, ledger, position, amount, in r);
        if (heat > 0f && stats != null)
        {
            stats.RecordInteraction(ColonyStats.Interaction.ObjectsPlaced);
            stats.RecordInteraction(ColonyStats.Interaction.ObjectDeliveryEnergy, heat);
        }
        return heat;
    }

    public static bool AtNest(NestState nest, float2 p, bool wasAtNest, in SimulationRules.RulesFrame r)
        => nest != null && nest.Contains(p, wasAtNest ? nest.Radius * math.max(r.NestExitRadiusMul, 1f) : nest.Radius);

    public static void StepWarmth(WarmthField warmth, float2 at, StatsComponent stats, MortalityComponent mortality, float dt,
        float movementEnergy, float metabolismMultiplier, float basalMul, in SimulationRules.RulesFrame r,
        out float metabolismCredit, out float basalSpent, out float moveSpent, out float starvationReturned,
        out float clampGain, out float warmthDrawn, out float warmthEmitted)
    {
        bool warm = warmth != null && (r.WarmthDrawFraction > 0f || r.BasalEmitFraction > 0f);
        int cell = warm ? warmth.Index(at) : 0;
        float here = warm ? warmth.Read(cell) : 0f;
        Metabolize(stats, mortality, dt, movementEnergy, metabolismMultiplier, basalMul, in r, here,
            out metabolismCredit, out basalSpent, out moveSpent, out starvationReturned, out clampGain, out warmthDrawn, out warmthEmitted);
        if (warm) warmth.Add(cell, warmthEmitted - warmthDrawn);
    }

    public static void Metabolize(StatsComponent stats, MortalityComponent mortality, float dt, float movementEnergy,
        float metabolismMultiplier, float basalMul, in SimulationRules.RulesFrame r, float warmthAvailable,
        out float metabolismCredit, out float basalSpent, out float moveSpent, out float starvationReturned,
        out float clampGain, out float warmthDrawn, out float warmthEmitted)
    {
        float hpBefore = stats.Hp;
        stats.Tick(dt,
            movementEnergy,
            metabolismMultiplier,
            r.BasalEnergyDrain * basalMul,
            r.StarvationThreshold, r.StarvationDamage, r.StarvationEnergyReturn,
            warmthAvailable, r.WarmthDrawFraction, r.BasalEmitFraction,
            out metabolismCredit, out basalSpent, out moveSpent, out starvationReturned, out clampGain,
            out warmthDrawn, out warmthEmitted);
        if (stats.Hp < hpBefore) mortality.NoteHarm(DeathCause.Starved, stats.Hp);
    }
}
