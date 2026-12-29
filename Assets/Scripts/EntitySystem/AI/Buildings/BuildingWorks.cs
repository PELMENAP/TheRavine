using Unity.Mathematics;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// The laws of building, one for every body: starting a site from one's own genes, placing its next cell, and what taking a cell means.
public static class BuildingWorks
{
    private static readonly int[] MaterialBuffer = new int[PopulationSnapshot.MaxSiteCells];

    public static float StaleAfter(in SimulationRules.RulesFrame r) => r.BuildingDecaySeconds * r.BuildingRepairFraction;

    // A free slot, the body inside the site radius of the nest, and room for the site: at the nest centre while the nest has none over it, otherwise where the body stands.
    public static bool CanStart(ColonyState colony, float2 at, in SimulationRules.RulesFrame r, out float2 spot)
    {
        spot = default;
        var board = colony?.Sites;
        if (!r.BuildingsEnabled || board == null || colony.IsWild || colony.Nest == null || board.Active >= r.BuildSitesPerColony) return false;
        if (math.distancesq(at, colony.Nest.Position) > r.BuildingSiteRadius * r.BuildingSiteRadius) return false;
        spot = board.Covers(colony.Nest.Position) ? at : colony.Nest.Position;
        return !board.TooClose(spot, r.BuildingSiteSpacing);
    }

    // A site starts at the nest centre while the nest has none over it, otherwise where the body stands, at least a spacing from the others.
    public static bool TryStart(ColonyState colony, in GeneticParameters genes, float2 at, MapGenerator map, ObjectInfoRegistry registry,
        in SimulationRules.RulesFrame r, double now, out BuildSite site)
    {
        site = null;
        if (map == null || registry == null || !CanStart(colony, at, in r, out float2 spot)) return false;
        if (!colony.Sites.TryAcquire(r.BuildSitesPerColony, out site)) return false;

        long anchor = Position2Int.Pack((int)math.floor(spot.x), (int)math.floor(spot.y));
        var rules = SimulationRules.Active;
        int count = math.min(rules.BuildingMaterialCount, MaterialBuffer.Length);
        for (int i = 0; i < count; i++) MaterialBuffer[i] = rules.BuildingMaterial(i);

        var rng = new XorShift32((uint)RavineRandom.RangeInt(1, int.MaxValue));
        var limits = BuildingLimits.From(in r);
        var probe = new MapBuildProbe(map, anchor);
        if (!BuildingDevelopment.Develop(in genes, in probe, in limits, new System.ReadOnlySpan<int>(MaterialBuffer, 0, count), ref rng, site.Plan)
            || BlueprintRules.Check(site.Plan, registry) != BlueprintReject.None)
        {
            site.Release();
            site = null;
            return false;
        }

        site.Begin(anchor, now);
        colony.Stats.RecordSiteStarted();
        return true;
    }

    public enum Outcome : byte { Placed, Repaired, NoSite, NoMaterial, NoEnergy, Refused }

    public static bool AnyMaterial<TStock>(in TStock stock) where TStock : struct, IBlueprintStock
    {
        var rules = SimulationRules.Active;
        for (int i = 0; i < rules.BuildingMaterialCount; i++)
            if (stock.StockOf(rules.BuildingMaterial(i)) > 0) return true;
        return false;
    }

    // The site a body works on: the nearest one of its colony that wants a cell, or a new one when it holds material at the nest or inside the radius of a site.
    public static bool TrySelect<TStock>(ColonyState colony, in GeneticParameters genes, float2 self, in TStock stock, MapGenerator map, ObjectInfoRegistry registry,
        in SimulationRules.RulesFrame r, double now, out BuildSite site) where TStock : struct, IBlueprintStock
    {
        site = null;
        var board = colony?.Sites;
        if (!r.BuildingsEnabled || board == null) return false;
        if (board.TryNearestNeeding(self, now, StaleAfter(in r), out site)) return true;
        return AnyMaterial(in stock) && TryStart(colony, in genes, self, map, registry, in r, now, out site);
    }

    // One unit of work on a site cell, the same for every body: a missing cell is placed from the stock, a worn one is mended; both cost energy booked as a flow.
    public static Outcome Work<TStock>(BuildSite site, StatsComponent body, EnergyLedger ledger, ColonyStats colonyStats, in TStock stock, MapGenerator map,
        ObjectInfoRegistry registry, float2 self, float reach, in SimulationRules.RulesFrame r, double now, out int objectId, float efficiency = 1f) where TStock : struct, IBlueprintStock
    {
        objectId = 0;
        if (site == null || !site.TryTarget(now, StaleAfter(in r), out int index)) return Outcome.NoSite;
        float cost = r.BuildingEnergyPerCell / efficiency;
        if (body == null || body.En < cost) return Outcome.NoEnergy;

        bool mend = site.IsStanding(index);
        if (mend) site.MarkStanding(index, now);
        else
        {
            objectId = site.Plan.CellAt(index).ObjectId;
            if (stock.StockOf(objectId) < 1) return Outcome.NoMaterial;
            var result = WorldEdits.TryPlaceBlueprintCell(map, registry, site.Plan, index, self, reach, site.Anchor, stock.StockOf(objectId), false, out var placement);
            if (result != WorldEditResult.Ok)
            {
                if (result == WorldEditResult.Rejected && placement != PlacementResult.NoChunk) site.Drop(index);
                return Outcome.Refused;
            }
            site.MarkStanding(index, now);
            colonyStats?.RecordCellPlaced();
        }

        body.En -= cost;
        if (ledger != null) ledger.Flows.Build += cost;
        if (colonyStats != null) colonyStats.BuildEnergy += cost;
        return mend ? Outcome.Repaired : Outcome.Placed;
    }

    // A cell of a site left the world by hand. Another colony's body taking it is a raid on that colony.
    public static void NoteTaken(ColonyRegistry colonies, long pos, int level, int takerColonyId, in SimulationRules.RulesFrame r)
    {
        if (colonies == null || !r.BuildingsEnabled) return;
        for (int c = 0; c < colonies.Count; c++)
        {
            var owner = colonies[c];
            var board = owner.Sites;
            if (board == null) continue;
            for (int s = 0; s < board.Slots.Length; s++)
            {
                var site = board.Slots[s];
                if (!site.Active || !site.TryFindCell(pos, level, out int index) || !site.IsStanding(index)) continue;
                site.MarkGone(index);
                if (owner.ColonyId == takerColonyId) return;
                owner.Stats.RecordCellTaken();
                owner.Nest.Mark(ColonyChannel.Danger, new float2(Position2Int.GetX(pos), Position2Int.GetY(pos)), r.NestRaidDangerMark);
                return;
            }
        }
    }
}
