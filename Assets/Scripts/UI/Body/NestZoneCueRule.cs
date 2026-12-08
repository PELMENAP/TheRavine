using System;
using Unity.Mathematics;

[Serializable]
public struct NestZoneCueSettings
{
    public float EnterThreshold;
    public float ExitThreshold;
    public float ReenterCooldownSeconds;

    public static NestZoneCueSettings Default => new()
    {
        EnterThreshold = 0.15f,
        ExitThreshold = 0.05f,
        ReenterCooldownSeconds = 20f,
    };
}

public struct NestZoneCueState
{
    public bool Primed;
    public bool Inside;
    public int ColonyId;
    public double ReadyAt;
}

public static class NestZoneCueRule
{
    public static bool Evaluate(float depth, int colonyId, bool displayBusy, double now, ref NestZoneCueState state, in NestZoneCueSettings settings)
    {
        if (!math.isfinite(depth)) return false;

        if (colonyId < 0)
        {
            state = new NestZoneCueState { Primed = true, ColonyId = colonyId };
            return false;
        }

        if (!state.Primed || state.ColonyId != colonyId)
        {
            state = new NestZoneCueState { Primed = true, ColonyId = colonyId, Inside = depth >= settings.EnterThreshold };
            return false;
        }

        if (state.Inside)
        {
            if (depth < settings.ExitThreshold)
            {
                state.Inside = false;
                state.ReadyAt = now + math.max(settings.ReenterCooldownSeconds, 0f);
            }
            return false;
        }

        if (depth < settings.EnterThreshold) return false;
        state.Inside = true;
        return !displayBusy && now >= state.ReadyAt;
    }

    public static void Reset(ref NestZoneCueState state) => state = default;
}
