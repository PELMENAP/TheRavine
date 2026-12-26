using System;
using Unity.Mathematics;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Progress-only initial development stages for newly created colonies (declining ones are assumed extinct).
public static class ColonyDevelopment
{
    private static readonly int[] MaterialBuffer = new int[PopulationSnapshot.MaxSiteCells];

    public static int DrawStage(SimulationRules rules)
    {
        if (rules == null || !rules.ColonyStagesEnabled || rules.ColonyMaxStartStage <= 0) return 0;
        return RavineRandom.RangeInt(0, rules.ColonyMaxStartStage + 1);
    }

    public static int ApplyStage(ColonyState colony, int stage, SimulationRules rules, ObjectInfoRegistry registry,
        double now, out int extraFounders)
    {
        extraFounders = 0;
        if (colony == null || colony.IsWild || rules == null) return 0;
        stage = math.clamp(stage, 0, math.max(0, rules.ColonyMaxStartStage));
        colony.Stage = stage;
        if (stage <= 0) return 0;

        extraFounders = stage * rules.ColonyStageMemberBonus;
        colony.Nest.Storage += stage * rules.ColonyStageStoragePerStage;

        int recipes = math.min(stage * rules.ColonyStageRecipesPerStage, CraftAttractor.MaxNumber + 1);
        for (int i = 0; i < recipes; i++) colony.Recipes.Learn(i);

        int sitesBuilt = 0;
        if (rules.BuildingsEnabled && colony.Sites != null && registry != null)
            sitesBuilt = PlanStageSites(colony, stage, rules, registry, now);

        return sitesBuilt;
    }

    private static int PlanStageSites(ColonyState colony, int stage, SimulationRules rules, ObjectInfoRegistry registry, double now)
    {
        int count = math.min(rules.BuildingMaterialCount, MaterialBuffer.Length);
        if (count <= 0) return 0;
        for (int i = 0; i < count; i++) MaterialBuffer[i] = rules.BuildingMaterial(i);

        ref readonly var frame = ref SimulationRules.Frame;
        int wantSites = math.min(stage * rules.ColonyStageSitesPerStage, math.min(frame.BuildSitesPerColony, PopulationSnapshot.MaxSitesPerColony));
        float maxStage = math.max(rules.ColonyMaxStartStage, 1);
        float completion = math.saturate(0.4f + 0.6f * (stage / maxStage));
        var limits = BuildingLimits.From(in frame);
        var materials = new ReadOnlySpan<int>(MaterialBuffer, 0, count);
        float2 nestPos = colony.Nest.Position;
        int planned = 0;

        for (int s = 0; s < wantSites; s++)
        {
            if (!colony.Sites.TryAcquire(frame.BuildSitesPerColony, out BuildSite site)) break;
            float angle = s * (math.PI * 2f / math.max(wantSites, 1));
            float radius = s == 0 ? 0f : math.max(frame.BuildingSiteSpacing, MapGenerator.BuildScale * 4f);
            float2 spot = nestPos + new float2(math.cos(angle), math.sin(angle)) * radius;
            long anchor = Position2Int.Pack((int)math.floor(spot.x), (int)math.floor(spot.y));

            var genes = GeneticParameters.Default;
            var probe = new FlatProbe();
            var rng = new XorShift32((uint)RavineRandom.RangeInt(1, int.MaxValue));
            if (!BuildingDevelopment.Develop(in genes, in probe, in limits, materials, ref rng, site.Plan)
                || BlueprintRules.Check(site.Plan, registry) != BlueprintReject.None)
            {
                site.Release();
                continue;
            }

            site.Begin(anchor, now);
            int targetStanding = math.clamp((int)math.round(site.Plan.CellCount * completion), 0, site.Plan.CellCount);
            for (int c = 0; c < targetStanding; c++) site.MarkStanding(c, now);
            planned++;
        }

        return planned;
    }

    // Materializes standing cells of a colony's build sites into loaded chunks when the player enters range.
    public static int MaterializeSites(ColonyState colony, MapGenerator map, ObjectInfoRegistry registry, double now)
    {
        if (colony?.Sites == null || map == null || registry == null) return 0;
        colony.WaitingForChunkVersion = null;
        int placed = 0;
        for (int s = 0; s < colony.Sites.Slots.Length; s++)
        {
            var site = colony.Sites.Slots[s];
            if (!site.Active) continue;
            for (int i = 0; i < site.Plan.CellCount; i++)
            {
                if (!site.IsStanding(i)) continue;
                ref readonly BlueprintCell cell = ref site.Plan.CellAt(i);
                long pos = site.CellPos(i);
                // Placement can generate a missing chunk synchronously. Wait for normal streaming instead.
                if (!map.TryGetChunk(MapGenerator.WorldToChunk(pos), out var chunk))
                {
                    colony.WaitingForChunkVersion = map.ChunkSetVersion;
                    continue;
                }
                if (chunk.TryGetObject(MapGenerator.WorldToLocalIdxBuild(pos), cell.Level, out ObjectInstInfo existing) &&
                    existing.PrefabID == cell.ObjectId) continue;
                var result = WorldEdits.TryPlaceBlueprintCell(map, registry, site.Plan, i, site.Position, float.MaxValue, site.Anchor, 1, false, out var placement);
                if (result == WorldEditResult.Ok)
                {
                    site.MarkStanding(i, now);
                    placed++;
                }
                else if (result == WorldEditResult.Rejected && placement == PlacementResult.NoChunk)
                {
                    colony.WaitingForChunkVersion = map.ChunkSetVersion;
                }
            }
        }
        colony.PendingSites = colony.WaitingForChunkVersion.HasValue;
        if (placed > 0) map.ExtraUpdate();
        return placed;
    }
}
