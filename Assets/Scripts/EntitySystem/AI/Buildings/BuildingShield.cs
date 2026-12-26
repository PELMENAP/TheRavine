using Unity.Mathematics;

// What standing walls do for the nest they surround; each effect is its own rule and is zero with the flag off.
public static class BuildingShield
{
    public static float RaidKept(ColonyState colony, in SimulationRules.RulesFrame r)
    {
        if (!r.BuildingsEnabled || colony?.Sites == null || colony.Nest == null || !colony.Sites.TryCovering(colony.Nest.Position, out var site)) return 0f;
        return r.BuildingRaidShield * site.Enclosure * math.lerp(1f - r.BuildingRaidStorageWeight, 1f, site.Plan.StorageShare);
    }

    // The decay of the warmth field with every cell covered by an active walled site holding part of its loss back.
    // Returns the heat lost net of what was held.
    public static float Decay(WarmthField field, ColonyRegistry colonies, float keep, in SimulationRules.RulesFrame r)
    {
        int count = colonies != null && r.BuildingsEnabled && r.BuildingWarmthShield > 0f ? colonies.Count : 0;
        if (count == 0) return field.Decay(keep);

        float step = field.CellSize;
        float scale = TheRavine.Generator.MapGenerator.BuildScale;

        for (int c = 0; c < count; c++)
        {
            var colony = colonies[c];
            if (colony == null || colony.IsWild || colony.Sites == null) continue;
            var slots = colony.Sites.Slots;
            for (int s = 0; s < slots.Length; s++)
            {
                var site = slots[s];
                if (!site.Active) continue;
                float siteKept = r.BuildingWarmthShield * site.Enclosure;
                if (!(siteKept > 0f)) continue;

                float2 centre = site.Position;
                float halfX = (site.Plan.HalfX + 0.5f) * scale;
                float halfZ = (site.Plan.HalfY + 0.5f) * scale;
                int x0 = (int)math.floor((centre.x - halfX) / step);
                int x1 = (int)math.floor((centre.x + halfX - 1e-4f) / step);
                int z0 = (int)math.floor((centre.y - halfZ) / step);
                int z1 = (int)math.floor((centre.y + halfZ - 1e-4f) / step);

                for (int gz = z0; gz <= z1; gz++)
                for (int gx = x0; gx <= x1; gx++)
                {
                    int idx = field.Index(new float2((gx + 0.5f) * step, (gz + 0.5f) * step));
                    field.Protect(idx, siteKept);
                }
            }
        }

        return field.DecayProtected(keep);
    }
}
