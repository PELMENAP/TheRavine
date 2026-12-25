using System;

// The wait until an act of the fight is ready again, as the server told it.
public struct RecoveryClock
{
    private double _until;
    private float _total;

    public float Left(double now) => (float)Math.Max(_until - now, 0d);

    public bool IsRunning(double now) => now < _until;

    // The share of the wait that is still ahead.
    public float Share(double now) => _total > 0f ? Math.Clamp(Left(now) / _total, 0f, 1f) : 0f;

    // A refused act tells the rest of a wait that already runs, so its length stays.
    public void Set(double now, float seconds, bool refused)
    {
        if (!(seconds > 0f) || !float.IsFinite(seconds)) return;
        if (!refused || !IsRunning(now)) _total = seconds;
        else _total = Math.Max(_total, seconds);
        _until = now + seconds;
    }
}
