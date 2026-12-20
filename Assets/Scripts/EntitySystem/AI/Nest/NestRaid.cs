using Unity.Mathematics;

public static class NestRaid
{
    public static float Bite(ColonyState owner, int raiderColonyId, float2 at, in SimulationRules.RulesFrame r)
    {
        if (owner == null || owner.ColonyId == raiderColonyId || !(r.NestRaidPortion > 0f)) return 0f;

        var nest = owner.Nest;
        if (nest == null || !nest.Contains(at)) return 0f;

        float take = math.min(nest.Storage, r.NestRaidPortion) * (1f - BuildingShield.RaidKept(owner, in r));
        if (!(take > 0f)) return 0f;

        nest.Storage -= take;
        owner.Stats.RecordStorageStolen(take);
        nest.Mark(ColonyChannel.Danger, at, r.NestRaidDangerMark);
        return take;
    }
}
