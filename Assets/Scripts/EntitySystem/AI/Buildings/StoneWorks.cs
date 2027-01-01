using Unity.Mathematics;

using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Dressing: a batch sweep outside the agent tick turns the stone a colony brought to its nest into building blocks beside the nest.
// A block costs nest storage energy; the stock waits when the nest cannot pay or the ground around it is full.
public static class StoneWorks
{
    private const float GoldenAngle = 2.3999632f;
    private const int Spiral = 96;

    public static int Sweep(ColonyRegistry colonies, MapGenerator map, ObjectInfoRegistry registry, in SimulationRules.RulesFrame r)
    {
        if (colonies == null || map == null || registry == null || !r.BuildingsEnabled) return 0;
        var rules = SimulationRules.Active;
        ObjectInfo block = registry.Get(rules.StoneBlockId);
        if (block == null || !rules.IsBuildingMaterial(block.Id)) return 0;

        float cost = rules.StoneBlockEnergy;
        int made = 0;
        for (int c = 0; c < colonies.Count; c++)
        {
            NestState nest = colonies[c].Nest;
            if (nest == null) continue;
            int budget = rules.StoneSweepBudget;
            while (budget > 0 && nest.Stone >= 1f && nest.Storage >= cost)
            {
                if (!TryPlace(map, registry, nest, block, r.BuildingReach)) break;
                nest.Stone -= 1f;
                nest.Storage -= cost;
                budget--;
                made++;
            }
        }
        if (made > 0) map.ExtraUpdate();
        return made;
    }

    // The next free build cell on a spiral around the nest, past its radius.
    private static bool TryPlace(MapGenerator map, ObjectInfoRegistry registry, NestState nest, ObjectInfo block, float reach)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            int k = nest.StonePlaced++ % Spiral;
            float angle = k * GoldenAngle;
            float radius = nest.Radius + 1f + math.sqrt(k + 1f);
            float2 p = nest.Position + radius * new float2(math.cos(angle), math.sin(angle));
            long cell = Position2Int.Pack((int)math.floor(p.x), (int)math.floor(p.y));
            if (WorldEdits.TryPlace(map, registry, p, reach + 1f, cell, 0, block.Id, 1, 1, false, out _) == WorldEditResult.Ok) return true;
        }
        return false;
    }
}
