using Unity.Mathematics;

// The rules of a colony too small to live on, as pure functions over colony state: which one gives up its nest and which one takes its members.
// ColonyPopulation does the moving.
public static class ColonyMerging
{
    // The smallest civil colony that has had fewer than colonyMergeMembers members for colonyMergeDelay; a young colony has colonyMergeGrace to grow,
    // and one without another to join lives on.
    public static ColonyState PickSmall(ColonyRegistry colonies, double now, SimulationRules rules)
    {
        ColonyState best = null;
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony.IsWild) continue;
            if (colony.MemberCount == 0 || colony.MemberCount >= rules.ColonyMergeMembers || now - colony.FoundedAt < rules.ColonyMergeGrace)
            {
                colony.SmallSince = double.NaN;
                continue;
            }
            if (double.IsNaN(colony.SmallSince)) colony.SmallSince = now;
            if (now - colony.SmallSince < rules.ColonyMergeDelay) continue;
            if (best != null && colony.MemberCount >= best.MemberCount) continue;
            if (PickTarget(colonies, colony) != null) best = colony;
        }
        return best;
    }

    // The nearest living colony of the same arm and crossover; null when there is none.
    public static ColonyState PickTarget(ColonyRegistry colonies, ColonyState from)
    {
        ColonyState best = null;
        float bestD = float.MaxValue;
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony == from || colony.IsWild || colony.MemberCount == 0 || colony.Arm != from.Arm || colony.Crossover != from.Crossover) continue;
            float d = math.distancesq(colony.Nest.Position, from.Nest.Position);
            if (d >= bestD) continue;
            bestD = d;
            best = colony;
        }
        return best;
    }

    // What the last member takes along: the money of the colony, then its food, its stone and what it knows how to make.
    public static void MoveBelongings(ColonyState from, ColonyState to, WorldEconomy economy)
    {
        economy?.ColonyMerged(from, to);
        ColonyBudding.MoveStorage(from, to, 1f);
        float stone = math.max(from.Nest.Stone, 0f);
        from.Nest.Stone -= stone;
        to.Nest.Stone += stone;
        to.Fuel += from.Fuel;
        from.Fuel = 0;
        to.JoinRecipes(from);
    }
}
