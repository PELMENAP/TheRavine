// What the body went through, newest first: every line the HUD showed and the quiet ones it did not.
public static class EventJournal
{
    public const int Capacity = 128;
    // The same line again within this time counts up instead of taking a new row.
    public const double MergeSeconds = 10.0;

    public struct Entry
    {
        public string Text;
        public double Time;
        public int Times;
        public bool Urgent;
    }

    private static readonly Entry[] Ring = new Entry[Capacity];
    private static int _last = -1;

    public static int Count { get; private set; }
    public static int Revision { get; private set; }

    public static ref readonly Entry At(int i) => ref Ring[(_last - i + Capacity) % Capacity];

    public static void Add(string text, bool urgent = false) => Add(text, urgent, SimulationClock.TimeD);

    public static void Add(string text, bool urgent, double now)
    {
        if (string.IsNullOrEmpty(text)) return;
        Revision++;
        if (Count > 0 && Ring[_last].Text == text && now - Ring[_last].Time <= MergeSeconds)
        {
            ref Entry same = ref Ring[_last];
            same.Time = now;
            same.Times++;
            same.Urgent |= urgent;
            return;
        }
        _last = (_last + 1) % Capacity;
        Ring[_last] = new Entry { Text = text, Time = now, Times = 1, Urgent = urgent };
        if (Count < Capacity) Count++;
    }

    public static void Clear()
    {
        System.Array.Clear(Ring, 0, Capacity);
        _last = -1;
        Count = 0;
        Revision++;
    }

    public static string Age(double seconds)
    {
        int s = seconds > 0.0 ? (int)System.Math.Min(seconds, 359999.0) : 0;
        if (s < 60) return s + Loc.Get("body.s");
        return s < 3600 ? s / 60 + Loc.Get("events.min") : s / 3600 + Loc.Get("events.h") + s % 3600 / 60 + Loc.Get("events.min");
    }

    public static string Line(in Entry entry) => entry.Times > 1 ? entry.Text + " x" + entry.Times : entry.Text;
}
