using Unity.Mathematics;

public enum LabelState : byte
{
    None,
    Panic,
    Hurt,
    Hungry,
    Sick
}

// What a label over a creature says to the local player: a name near the body, one state when something is wrong, nothing otherwise.
public static class LabelView
{
    // Leaving takes a longer way than entering, so a name at the edge does not blink.
    private const float LeaveScale = 1.2f;

    private static float2 _observer;
    private static bool _hasObserver;

    // The whole telemetry of every creature in sight, for debugging: F3.
    public static bool Full { get; set; }

    public static void SetObserver(float2 position)
    {
        _observer = position;
        _hasObserver = true;
    }

    public static void ClearObserver() => _hasObserver = false;

    public static bool IsNear(float2 position, float radius, bool wasNear)
    {
        if (!_hasObserver) return false;
        float reach = wasNear ? radius * LeaveScale : radius;
        return math.distancesq(position, _observer) <= reach * reach;
    }

    // The most pressing state only.
    public static LabelState StateOf(bool panic, float healthFraction, float hurtBelow, bool hungry, bool sick)
        => panic ? LabelState.Panic
            : healthFraction < hurtBelow ? LabelState.Hurt
            : hungry ? LabelState.Hungry
            : sick ? LabelState.Sick
            : LabelState.None;

    public static string Text(LabelState state) => state switch
    {
        LabelState.Panic => "Panic",
        LabelState.Hurt => "Hurt",
        LabelState.Hungry => "Hungry",
        LabelState.Sick => "Sick",
        _ => string.Empty,
    };
}
