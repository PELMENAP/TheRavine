using Unity.Mathematics;

// Coarse progress-only approximation for civil colonies outside active render/simulation range.
// Uses no shared brain inference and does not force chunk loading.
public static class ColonyApproximator
{
    internal static void UpdateRange(ColonyState colony, bool far, double now, SimulationRules rules, EnergyLedger ledger)
    {
        if (colony.IsFar && !double.IsNaN(colony.LastFarStep))
        {
            double elapsed = now - colony.LastFarStep;
            if (far && elapsed < rules.FarColonyTickInterval) return;
            if (elapsed > 0d) Step(colony, (float)elapsed, rules, ledger, now);
        }
        // Upkeep skips distant sites. Refresh once on return, even if a chunk is still absent.
        if (colony.IsFar && !far && colony.Sites != null)
        {
            foreach (var site in colony.Sites.Slots)
            {
                if (!site.Active) continue;
                for (int i = 0; i < site.Plan.CellCount; i++)
                    if (site.IsStanding(i)) site.MarkStanding(i, now);
            }
        }
        colony.LastFarStep = far ? now : double.NaN;
        colony.IsFar = far;
    }

    public static void Step(ColonyState colony, float dt, SimulationRules rules, EnergyLedger ledger, double now)
    {
        if (colony == null || colony.IsWild || !colony.IsFar || dt <= 0f || rules == null) return;

        float baseTarget = math.max(rules.NestStorageNorm, rules.ColonyStageStoragePerStage * (colony.Stage + 1));
        float cap = math.max(baseTarget, baseTarget * rules.FarColonyMaxStorageMul);
        float before = colony.Nest.Storage;
        if (before < baseTarget)
        {
            float gain = math.min(baseTarget - before, rules.FarColonyStorageGrowthRate * math.max(colony.MemberCount, 1) * dt);
            colony.Nest.Storage = before + gain;
            if (ledger != null) ledger.Flows.FoodMaturation += gain;
        }
        else if (before > cap)
        {
            colony.Nest.Storage = cap;
            if (ledger != null) ledger.Flows.StoreLoss += before - cap;
        }

        colony.TickEma(dt);

        if (rules.BuildingsEnabled && colony.Sites != null && rules.FarColonySiteBuildRate > 0f)
        {
            float credit = colony.FarBuildCredit + rules.FarColonySiteBuildRate * dt;
            int steps = (int)math.floor(credit);
            colony.FarBuildCredit = credit - steps;
            if (steps > 0)
            {
                for (int s = 0; s < colony.Sites.Slots.Length && steps > 0; s++)
                {
                    var site = colony.Sites.Slots[s];
                    if (!site.Active) continue;
                    while (steps > 0 && site.TryNextMissing(out int idx))
                    {
                        site.MarkStanding(idx, now);
                        steps--;
                    }
                }
            }
        }
    }
}
