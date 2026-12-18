using Unity.Mathematics;

// The one law of treading: how much compaction a body leaves on the soil cell under it in dt seconds.
// Agents, the player and critters call it through ChunkFoodIndex (Tread, TreadBatch); nothing else decides it.
public static class Compaction
{
    public static float TreadAmount(float maxEnergy, float speed, float dt, in SimulationRules.RulesFrame r)
    {
        float body = math.clamp(math.sqrt(maxEnergy / r.CompactionBodyEnergy), 0.5f, 2.5f);
        float walk = math.saturate(speed / r.CompactionReferenceSpeed);
        return r.CompactionPerSecond * body * walk * dt;
    }
}
