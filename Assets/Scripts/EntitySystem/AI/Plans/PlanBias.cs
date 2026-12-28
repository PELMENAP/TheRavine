using System;
using Unity.Mathematics;

using TheRavine.EntityControl.Virology;

public struct PlanAdviceInput
{
    public float Alarm;
    public bool  AlarmHunt;
    public bool RememberedFood, RememberedSupply, Explore, ColonyFood;
    public float WinterApproach;
    public bool  NightAtNest;
    public float NightRestMul;
    public float Ghrelin;
    public float Scarcity;
    public bool  OnForeignTerritory;
    public bool  Quorum;
    public float Pressure;
    public float CasteHuntBias;
    public int   Caste;
    public float CasteAffinityMul;
}

// The bias of the coordinator over plans. Own terms (the virus, the inborn taste) are the creature's own and are never scaled;
// advice is what the rules think is sensible, and all of it passes through one weight.
public static class PlanBias
{
    public const int NoCaste = -1;

    public static void Own(Span<float> own, in EffectModifiers mods, bool restBlocked, in GeneticParameters genes, in SimulationRules.RulesFrame r)
    {
        var goals = new float4(mods.WanderBias, mods.HuntBias + mods.Frenzy * r.FrenzyHuntBias, mods.ForageBias, mods.SocialBias);
        int inborn = r.ObedienceGeneEnabled ? PlanCatalog.Count : GeneticParameters.PlanBiasCount;
        for (int p = 0; p < PlanCatalog.Count; p++)
            own[p] = goals[(int)PlanCatalog.GoalOf((PlanKind)p)] + (p < inborn ? genes.PlanBias(p) : 0f);

        own[(int)PlanKind.Flee]   += mods.FleeBias - mods.Frenzy * r.FrenzyFleeSuppress - mods.FearInvert * r.FearInvertStrength;
        own[(int)PlanKind.Hunt]   += mods.BiteSeek * r.BiteSeekHuntBias;
        own[(int)PlanKind.Patrol] += mods.Isolate * r.IsolateStrength;
        if (!restBlocked) own[(int)PlanKind.Rest] += mods.HomeCompulsion * r.HomeCompulsionRestBias;
    }

    public static void Advice(Span<float> advice, in PlanAdviceInput x, in SimulationRules.RulesFrame r)
    {
        var goals = float4.zero;
        if (x.Alarm > 0f)
        {
            if (x.AlarmHunt) goals.y = x.Alarm * r.AlarmHuntBias;
            else goals.x = x.Alarm * r.AlarmSurviveBias;
        }

        int row = x.Caste * PlanCatalog.Count;
        for (int p = 0; p < PlanCatalog.Count; p++)
            advice[p] = goals[(int)PlanCatalog.GoalOf((PlanKind)p)]
                      + (x.Caste >= 0 ? r.CasteAffinityLog[row + p] * x.CasteAffinityMul : 0f);

        if (x.Alarm > 0f && !x.AlarmHunt) advice[(int)PlanKind.Flee] += x.Alarm * r.AlarmFleeBias;
        advice[(int)PlanKind.Harvest] += x.WinterApproach * r.PreWinterHarvestBias;
        if (x.NightAtNest) advice[(int)PlanKind.Rest] += r.NightRestBias * x.NightRestMul;

        if (x.Explore) advice[(int)PlanKind.Patrol] += r.SpatialExploreAdvice;
        if (x.RememberedFood) advice[(int)PlanKind.Seek] += r.SpatialAdvice;
        if (x.ColonyFood) advice[(int)PlanKind.Harvest] += r.SpatialAdvice;
        if (x.RememberedSupply) advice[(int)PlanKind.Harvest] += r.SpatialAdvice;
        float forage = r.HungerForageBias * x.Ghrelin;
        if (x.OnForeignTerritory)
        {
            advice[(int)PlanKind.Hunt] -= r.ForeignTerritoryHuntDrop;
            forage += r.ScarcityForeignForageBias * x.Scarcity;
        }
        advice[(int)PlanKind.Graze] += forage;
        advice[(int)PlanKind.Seek]  += forage;
        advice[(int)PlanKind.Rest]  -= r.HungerRestDrop * x.Ghrelin;

        advice[(int)PlanKind.Migrate] += r.ScarcityMigrateBias * x.Scarcity + r.PressureMigrateBias * x.Pressure;
        if (x.Quorum) advice[(int)PlanKind.Migrate] += r.QuorumMigrateBias;
        advice[(int)PlanKind.Hunt] += x.CasteHuntBias;
    }

    public static void LeaderPrior(Span<float> advice, ReadOnlySpan<float> probs, in SimulationRules.RulesFrame r)
    {
        for (int p = 0; p < PlanCatalog.Count; p++)
            advice[p] += r.LeaderPriorWeight * math.log(math.max(probs[p], r.LeaderPriorFloor));
    }

    public static void UtilityPrior(Span<float> advice, ReadOnlySpan<float> prior, in SimulationRules.RulesFrame r)
    {
        for (int p = 0; p < PlanCatalog.Count; p++) advice[p] += r.UtilityPriorWeight * prior[p];
    }

    public static void Combine(Span<float> bias, ReadOnlySpan<float> own, ReadOnlySpan<float> advice, float hintWeight)
    {
        for (int p = 0; p < PlanCatalog.Count; p++) bias[p] = own[p] + hintWeight * advice[p];
    }
}
