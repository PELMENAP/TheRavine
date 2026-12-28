public readonly struct MoveResult
{
    public readonly float Distance;
    public readonly float PathCost;
    public readonly float EnergySpent;
    public readonly bool  Arrived;
    public readonly bool  Blocked;
    public readonly bool  Obstacle, Unavailable;

    public MoveResult(float distance, float pathCost, float energySpent, bool arrived, bool blocked = false, bool obstacle = false, bool unavailable = false)
    {
        Distance    = distance;
        PathCost    = pathCost;
        EnergySpent = energySpent;
        Arrived     = arrived;
        Blocked     = blocked;
        Obstacle    = obstacle;
        Unavailable = unavailable;
    }

    public float CostPerUnit => Distance > 1e-4f ? PathCost / Distance : 1f;

    public static readonly MoveResult None = new MoveResult(0f, 0f, 0f, false);
}