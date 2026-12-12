using Unity.Mathematics;

public struct AgeMilestoneState
{
    public int Level;
}

public static class AgeMilestoneRule
{
    public const int None = -1;

    public static int Evaluate(float ageFraction, float[] thresholds, bool displayBusy, ref AgeMilestoneState state)
    {
        if (thresholds == null || !math.isfinite(ageFraction)) return None;

        int level = 0;
        for (int i = 0; i < thresholds.Length; i++)
            if (ageFraction >= thresholds[i]) level = i + 1;

        if (level <= state.Level) return None;
        state.Level = level;
        return displayBusy ? None : level - 1;
    }

    public static void Reset(ref AgeMilestoneState state) => state = default;
}
