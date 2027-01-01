using Unity.Mathematics;

// The rules of colony budding as pure functions over colony state: when a colony may bud, where the daughter goes,
// how many members move and how the nest storage is split. ColonyPopulation does the moving.
public static class ColonyBudding
{
    public static bool Sustained(ColonyState colony, double now, SimulationRules rules)
    {
        float share = math.min(rules.BuddingStorageShare, 1 - rules.BuddingStorageShare);
        if (colony.IsFar || colony.IsWild || colony.AdultCount < rules.BuddingMinAdults ||
            share <= 0 || colony.Nest.Storage * share < rules.BuddingMinStorage)
        {
            colony.PressureSince = double.NaN;
            return false;
        }
        if (double.IsNaN(colony.PressureSince)) colony.PressureSince = now;
        return now - colony.PressureSince >= rules.BudPressureSeconds;
    }

    public static bool CanBud(ColonyState colony, double now, SimulationRules rules, out float2 site)
    {
        site = default;
        if (!rules.BuddingEnabled || colony == null || colony.IsWild || !colony.NestScoreKnown) return false;
        if (colony.AdultCount < rules.BuddingMinAdults || colony.Nest.Storage < rules.BuddingMinStorage) return false;
        ref readonly var r = ref SimulationRules.Frame;
        float cooldown = rules.BuddingCooldown * math.lerp(1f, rules.BuddingCrowdCooldown, colony.Crowding(in r));
        if (now - colony.LastBudTime < cooldown) return false;
        if (!colony.TryGetQuorumSite(out site, out float quality) || colony.Nest.Contains(site)) return false;
        return quality > colony.NestScore + colony.BuddingMargin(in r);
    }

    // An extinct colony of the same arm and crossover waits for a slot; the one extinct longest comes first.
    public static ColonyState PickExtinctSlot(ColonyRegistry colonies, ColonyState parent)
    {
        ColonyState best = null;
        double bestSince = double.MaxValue;
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony.PersistentSite || colony == parent || colony.IsWild || colony.MemberCount > 0 || colony.Arm != parent.Arm || colony.Crossover != parent.Crossover) continue;
            double since = double.IsNaN(colony.ExtinctSince) ? double.MaxValue - 1d : colony.ExtinctSince;
            if (best != null && since >= bestSince) continue;
            best = colony;
            bestSince = since;
        }
        return best;
    }

    public static bool HasRoomForNewColony(ColonyRegistry colonies, SimulationRules rules)
        => colonies.Count < ColonyRegistry.MaxColonies
        && colonies.CivilCount < math.min(rules.BuddingMaxCivilColonies, ColonyRegistry.MaxColonies - 1);

    // The shares of adults and juveniles that move, and never so many that the parent keeps fewer than buddingMinAdults / 2 adults.
    public static void PlanMove(int adults, int juveniles, SimulationRules rules, out int moveAdults, out int moveJuveniles)
    {
        int floor = rules.BuddingMinAdults / 2;
        moveAdults = math.clamp((int)math.round(adults * rules.BuddingShare), 0, math.max(adults - floor, 0));
        moveJuveniles = math.clamp((int)math.round(juveniles * rules.BuddingShare), 0, juveniles);
    }

    // The share of the parent's nest storage that goes to the daughter: what leaves one nest arrives in the other.
    public static float MoveStorage(ColonyState parent, ColonyState child, float share)
    {
        float moved = math.max(parent.Nest.Storage, 0f) * math.saturate(share);
        parent.Nest.Storage -= moved;
        child.Nest.Storage += moved;
        return moved;
    }
}
