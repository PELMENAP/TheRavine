using System;
using Unity.Mathematics;

// What standing walls do for the nest they surround; each effect is its own rule and is zero with the flag off.
public static class BuildingShield
{
    // Walls stood around the nest: the enclosure of the site whose footprint holds the nest centre.
    public static float Enclosure(ColonyState colony)
    {
        var board = colony?.Sites;
        if (board == null || colony.Nest == null || !board.TryCovering(colony.Nest.Position, out var site)) return 0f;
        return site.Enclosure;
    }

    public static float WarmthKept(ColonyState colony, in SimulationRules.RulesFrame r)
        => r.BuildingsEnabled ? r.BuildingWarmthShield * Enclosure(colony) : 0f;

    // Share of a bite the storage keeps: more for a more enclosed site, more for a site that was grown with room for storage.
    public static float RaidKept(ColonyState colony, in SimulationRules.RulesFrame r)
    {
        if (!r.BuildingsEnabled || colony?.Sites == null || colony.Nest == null || !colony.Sites.TryCovering(colony.Nest.Position, out var site)) return 0f;
        return r.BuildingRaidShield * site.Enclosure * math.lerp(1f - r.BuildingRaidStorageWeight, 1f, site.Plan.StorageShare);
    }

    // The decay of the warmth field with the nest cell of a walled colony holding part of its loss back. Returns the heat lost net of what was held.
    public static float Decay(WarmthField field, ColonyRegistry colonies, float keep, in SimulationRules.RulesFrame r)
    {
        int count = colonies != null && r.BuildingsEnabled ? colonies.Count : 0;
        float held = 0f;
        Span<int> cells = stackalloc int[count];
        Span<float> restore = stackalloc float[count];
        for (int c = 0; c < count; c++)
        {
            var colony = colonies[c];
            float kept = colony.IsWild ? 0f : WarmthKept(colony, in r);
            cells[c] = kept > 0f ? field.Index(colony.Nest.Position) : -1;
            restore[c] = cells[c] >= 0 ? field.Read(cells[c]) * (1f - keep) * kept : 0f;
        }
        float lost = field.Decay(keep);
        for (int c = 0; c < count; c++)
        {
            if (cells[c] < 0 || !(restore[c] > 0f)) continue;
            field.Add(cells[c], restore[c]);
            held += restore[c];
        }
        return lost - held;
    }
}
