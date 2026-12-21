using System;
using Unity.Mathematics;
using TheRavine.Generator;

public static class ColonySites
{
    public const float Unsuitable = -1f;

    // The one scoring of a place as a nest site, for a candidate colony site and for a colony's own nest:
    // Unsuitable under water or on ground that scores nothing, else the terrain and food terms of ColonyState.SiteScore.
    public static float Quality(in SimulationRules.RulesFrame r, in TerrainSample terrain, bool dry, float foodField)
    {
        if (!dry) return Unsuitable;
        float score = ColonyState.TerrainSiteScore(in r, in terrain, foodField);
        return score > 0f ? score : Unsuitable;
    }

    // False when the terrain at the place is not loaded: the quality is unknown, not zero.
    public static bool TryQuality(in SimulationRules.RulesFrame r, TerrainSensor sensor, MapGenerator map, float2 p, float foodField, out float quality)
    {
        quality = 0f;
        if (sensor == null || map == null || !sensor.TrySample(p.x, p.y, out TerrainSample terrain)) return false;
        bool dry = map.TrySampleHeightBilinear(p.x, p.y, out float height) && MapGenerator.AboveWater(map.Ravine, height, p.y, map.WaterLevel) > 0f;
        quality = Quality(in r, in terrain, dry, foodField);
        return true;
    }

    public static int Choose(float2[] sites, int existing, int count, float2 centre, float radius, float spacing, int candidates, Func<float2, float> score)
    {
        int placed = 0;
        float spacingSq = spacing * spacing;
        for (int k = 0; k < count && existing + placed < sites.Length; k++)
        {
            int taken = existing + placed;
            bool hasBest = false, hasUnknown = false;
            float best = 0f;
            float2 bestSite = default, unknownSite = default;
            for (int i = 0; i < candidates; i++)
            {
                var v = RavineRandom.GetInsideCircle(radius);
                float2 p = centre + new float2(v.x, v.y);
                if (TooClose(sites, taken, p, spacingSq)) continue;

                float s = score(p);
                if (s < 0f) continue;
                if (s == 0f)
                {
                    if (hasUnknown) continue;
                    hasUnknown = true;
                    unknownSite = p;
                    continue;
                }
                if (hasBest && s <= best) continue;
                hasBest = true;
                best = s;
                bestSite = p;
            }
            if (!hasBest && !hasUnknown) break;
            sites[taken] = hasBest ? bestSite : unknownSite;
            placed++;
        }
        return placed;
    }

    private static bool TooClose(float2[] sites, int count, float2 p, float spacingSq)
    {
        for (int i = 0; i < count; i++)
            if (math.distancesq(sites[i], p) < spacingSq) return true;
        return false;
    }
}
