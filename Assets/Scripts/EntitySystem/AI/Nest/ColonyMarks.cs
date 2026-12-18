using Unity.Mathematics;

public static class ColonyMarks
{
    public static void Presence(NestState nest, float2 p, float dt, bool scout, in SimulationRules.RulesFrame r)
    {
        if (nest == null) return;
        nest.MarkPair(p,
            ColonyChannel.Explored, r.ExploredMark * dt * (scout ? r.ScoutExploredMul : 1f),
            ColonyChannel.Territory, r.TerritoryMark * dt);
    }

    public static void Food(NestState nest, float2 foodPos, float dt, in SimulationRules.RulesFrame r)
        => nest?.Mark(ColonyChannel.Food, foodPos, r.NestFoodMark * dt);

    public static void Sickness(NestState nest, float2 p, float dt, in SimulationRules.RulesFrame r)
        => nest?.Mark(ColonyChannel.Sickness, p, r.SickMark * dt);

    public static void Hazard(NestState nest, float2 p, float intensity, in SimulationRules.RulesFrame r)
        => nest?.Mark(ColonyChannel.Danger, p, r.FireDangerMark * intensity);

    public static void Harm(NestState nest, float2 p, float amount, float maxHealth, bool atNest, in SimulationRules.RulesFrame r)
    {
        if (nest == null) return;
        float norm = amount / math.max(maxHealth, 1e-3f);
        nest.Mark(ColonyChannel.Danger, p, norm * r.NestDangerMark);
        if (atNest) nest.RaiseAlarm(norm * r.AlarmFromDamage);
    }

    // One mark for every body that flees: a panicking agent and a fleeing critter leave the same danger, per second of flight.
    public static void Flight(NestState nest, float2 p, float dt, in SimulationRules.RulesFrame r)
        => nest?.Mark(ColonyChannel.Danger, p, r.FlightDangerMark * dt);

    public static void Trail(NestState nest, float2 p, in SimulationRules.RulesFrame r)
        => nest?.Mark(ColonyChannel.Trail, p, r.TrailDeposit);

    public static bool IsSick(float fever, float viralLoad, in SimulationRules.RulesFrame r)
        => fever >= r.SickFeverThreshold || viralLoad >= r.SickLoadThreshold;
}
