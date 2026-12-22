using Unity.Mathematics;

public static class SeasonClock
{
    private static float _shift;

    public static float Phase(float time) => math.frac(time / math.max(SimulationRules.Frame.SeasonPeriod, 1f) + _shift);

    // The year goes on from this phase; simulation time itself is not touched.
    public static void SetPhase(float phase, float time) => _shift = math.frac(_shift + phase - Phase(time));

    public static void Reset() => _shift = 0f;

    public static float Value(float time) => math.sin(2f * math.PI * Phase(time));

    public static bool IsWinter(float time) => Value(time) < -SimulationRules.Frame.WinterThreshold;

    public static float WinterApproach(float time)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float phase = Phase(time);
        float a     = math.asin(math.saturate(r.WinterThreshold)) / (2f * math.PI);
        float start = 0.5f + a;
        float end   = 1f - a;
        if (phase >= start && phase <= end) return 1f;
        float lead = math.max(r.PreWinterFraction, 1e-3f);
        float to   = start - phase;
        return to > 0f && to < lead ? 1f - to / lead : 0f;
    }

    public static float WinterTint(float time)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float phase = Phase(time);
        float a     = math.asin(math.saturate(r.WinterThreshold)) / (2f * math.PI);
        float start = 0.5f + a;
        float end   = 1f - a;
        if (phase >= start && phase <= end) return 1f;
        float lead  = math.max(r.PreWinterFraction, 1e-3f);
        float thaw  = math.max(r.SpringThawFraction, 1e-3f);
        float to    = start - phase;
        if (to > 0f && to < lead) return math.smoothstep(0f, 1f, 1f - to / lead);
        float since = phase >= end ? phase - end : phase + 1f - end;
        return since < thaw ? math.smoothstep(0f, 1f, 1f - since / thaw) : 0f;
    }
}
