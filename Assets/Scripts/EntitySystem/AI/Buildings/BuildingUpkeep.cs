using TheRavine.Generator;
using TheRavine.ObjectControl;

// Wear: a batch sweep outside the agent tick takes down the cells nobody repaired for buildingDecaySeconds.
public static class BuildingUpkeep
{
    public static int Sweep(ColonyRegistry colonies, MapGenerator map, double now, in SimulationRules.RulesFrame r)
    {
        if (colonies == null || map == null || !r.BuildingsEnabled) return 0;
        int budget = r.BuildingSweepBudget;
        int removed = 0;
        for (int c = 0; c < colonies.Count && budget > 0; c++)
        {
            var colony = colonies[c];
            if (colony.IsFar) continue;
            var board = colony.Sites;
            if (board == null) continue;
            for (int s = 0; s < board.Slots.Length && budget > 0; s++)
            {
                var site = board.Slots[s];
                if (!site.Active) continue;
                while (budget > 0 && now - site.OldestRepair >= r.BuildingDecaySeconds && site.TryStalest(now, r.BuildingDecaySeconds, out int index))
                {
                    ref readonly BlueprintCell cell = ref site.Plan.CellAt(index);
                    WorldEdits.Remove(map, site.CellPos(index), cell.Level, cell.ObjectId, false);
                    site.MarkGone(index);
                    colony.Stats.RecordCellDecayed();
                    budget--;
                    removed++;
                }
                if (site.Active && ((site.EverStood && site.Standing == 0) || (!site.EverStood && now - site.Started > r.BuildingDecaySeconds)))
                    site.Release();
            }
        }
        if (removed > 0) map.ExtraUpdate();
        return removed;
    }
}
