using Unity.Mathematics;

// Coarse progress-only approximation for civil colonies outside active render/simulation range.
// Uses no shared brain inference and does not force chunk loading.
public static class ColonyApproximator
{
    public static bool Far(float distance, bool wasFar, SimulationRules rules)
        => rules.FarColonySimEnabled && rules.FarColonyActiveRadius > 0 &&
            distance > rules.FarColonyActiveRadius + (wasFar ? 0 : rules.FarColonyHysteresis);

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

        colony.LastCoarseUpdate = now;
        int workers = colony.AdultCount;
        int mouths = workers + colony.JuvenileCount;
        var nest = colony.Nest;
        float exposure = SeasonClock.IsWinter((float)now) ? 1f : colony.Cold;
        float heat = mouths * exposure * rules.ColdFuelRate * dt;
        float burned = math.min(heat, colony.Fuel);
        colony.Fuel -= burned;
        colony.UnmetFuel = heat - burned;
        colony.ConsumedFuel += burned;
        float demand = mouths * rules.BasalEnergyDrain * dt + colony.UnmetFuel;
        float capacity = rules.NestStorageNorm * rules.FarColonyMaxStorageMul;
        float output = math.min(math.max(0, capacity + demand - nest.Storage),
            workers * colony.Harvest * rules.FarColonyStorageGrowthRate * dt);
        nest.Storage += output;
        float eaten = math.min(nest.Storage, demand);
        nest.Storage -= eaten;
        colony.UnmetFood = demand - eaten;
        colony.ProducedFood += output;
        colony.ConsumedFood += eaten;
        if (ledger != null)
        {
            ledger.Flows.FoodMaturation += output;
            ledger.Flows.Basal += eaten;
            ledger.Flows.FuelHeat += burned;
            ledger.Flows.WarmthEmit += burned;
            ledger.Flows.WarmthDraw += burned;
        }

        colony.TickEma(dt);

        if (workers > 0 && colony.UnmetFood == 0 && colony.UnmetFuel == 0 && rules.BuildingsEnabled && colony.Sites != null && rules.FarColonySiteBuildRate > 0f)
        {
            float credit = colony.FarBuildCredit + rules.FarColonySiteBuildRate * dt;
            int steps = (int)math.min(math.floor(credit), TheRavine.Base.PopulationSnapshot.MaxSiteCells);
            colony.FarBuildCredit = math.frac(credit);
            if (steps > 0)
            {
                for (int s = 0; s < colony.Sites.Slots.Length && steps > 0; s++)
                {
                    var site = colony.Sites.Slots[s];
                    if (!site.Active) continue;
                    while (steps > 0 && nest.Stone >= 1 && nest.Storage >= rules.StoneBlockEnergy && site.TryNextMissing(out int idx))
                    {
                        nest.Stone--;
                        nest.Storage -= rules.StoneBlockEnergy;
                        if (ledger != null) ledger.Flows.Build += rules.StoneBlockEnergy;
                        site.MarkStanding(idx, now);
                        steps--;
                    }
                }
            }
        }
    }
}
