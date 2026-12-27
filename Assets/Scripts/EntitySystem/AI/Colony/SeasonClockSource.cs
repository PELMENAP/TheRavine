using TheRavine.Generator;

public sealed class SeasonClockSource : IMapSeason
{
    public static readonly SeasonClockSource Instance = new();

    private SeasonClockSource() { }

    public static void BindMotifs() => SlavicMotifs.SetSeasonProvider(CurrentWarmth, CurrentSeason);
    public static void UnbindMotifs() => SlavicMotifs.SetSeasonProvider(null);

    private static float CurrentWarmth() => SeasonClock.Value(SimulationClock.Time);

    private static int CurrentSeason()
    {
        float now = SimulationClock.Time;
        return SlavicMotifs.SeasonIndex(SeasonClock.Phase(now), SeasonClock.IsWinter(now));
    }

    public float Value(double time) => SeasonClock.Value((float)time);
    public bool IsWinter(double time) => SeasonClock.IsWinter((float)time);
    public float WinterApproach(double time) => SeasonClock.WinterApproach((float)time);
    public float WinterTint(double time) => SeasonClock.WinterTint((float)time);
}
