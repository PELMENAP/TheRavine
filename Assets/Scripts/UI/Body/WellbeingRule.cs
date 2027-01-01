using System;
using Unity.Mathematics;
using UnityEngine;

[Serializable]
public struct WellbeingSettings
{
    [Tooltip("Shares of food and health from which a body is well.")]
    [Range(0f, 1f)] public float EnergyFrom;
    [Range(0f, 1f)] public float HealthFrom;
    [Tooltip("Shares below which it no longer is.")]
    [Range(0f, 1f)] public float EnergyLost;
    [Range(0f, 1f)] public float HealthLost;
    [Tooltip("How long it has to stay fed and healthy first.")]
    [Min(0f)] public float SettleSeconds;

    public static WellbeingSettings Default => new()
    {
        EnergyFrom = 0.75f,
        HealthFrom = 0.85f,
        EnergyLost = 0.55f,
        HealthLost = 0.7f,
        SettleSeconds = 20f,
    };
}

public struct WellbeingState
{
    public bool Well;
    public bool Settling;
    public double Since;
}

// Plenty of food and health for a while; it takes a clear loss to end it, so a small scratch does not.
public static class WellbeingRule
{
    public static bool Evaluate(float health, float energy, double now, in WellbeingSettings settings, ref WellbeingState state)
    {
        if (!math.isfinite(health) || !math.isfinite(energy)) state = default;
        else if (state.Well) state.Well = health >= math.min(settings.HealthLost, settings.HealthFrom) && energy >= math.min(settings.EnergyLost, settings.EnergyFrom);
        else if (health < settings.HealthFrom || energy < settings.EnergyFrom) state = default;
        else
        {
            if (!state.Settling) state.Since = now;
            state.Settling = true;
            state.Well = now - state.Since >= settings.SettleSeconds;
        }
        if (!state.Well) return false;
        state.Settling = false;
        return true;
    }
}
