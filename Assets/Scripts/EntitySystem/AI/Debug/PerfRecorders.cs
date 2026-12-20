using System;
using Unity.Profiling;

public sealed class PerfRecorders : IDisposable
{
    public enum Stat : byte { Mean, P95, Max, Sum }

    private readonly struct Source
    {
        public readonly ProfilerCategory Category;
        public readonly string Name;
        public readonly double Scale;
        public readonly bool Marker;

        public Source(ProfilerCategory category, string name, double scale, bool marker)
        {
            Category = category;
            Name = name;
            Scale = scale;
            Marker = marker;
        }
    }

    private readonly struct Column
    {
        public readonly string Name;
        public readonly int Source;
        public readonly Stat Stat;

        public Column(string name, int source, Stat stat)
        {
            Name = name;
            Source = source;
            Stat = stat;
        }
    }

    private const double NanosecondsPerMillisecond = 1e-6;

    // Markers whose columns carry the mean only, in the order of the first perf revision.
    private static readonly string[] MeanOnly =
    {
        "Perception.Terrain", "Perception.Object", "Perception.Vectorize", "Perception.SurveyJobs",
        "EntityManager.TickAgents", "EntityManager.RunTickBatch",
    };

    // Life phases: mean and 95th percentile.
    private static readonly string[] Phases =
    {
        "ColonyFood.Tick", "ChunkFoodIndex.TickEcology",
        "BiosphereSystem.Tick", "BiosphereSystem.Sync", "BiosphereSystem.Reseed", "BiosphereSystem.Schedule",
        "BiosphereSystem.Wait", "BiosphereSystem.Collect", "BiosphereSystem.View",
        "CritterSystem.Tick", "CritterSystem.Sync", "CritterSystem.Reseed", "CritterSystem.Schedule",
        "CritterSystem.Wait", "CritterSystem.Resolve", "CritterSystem.Finish", "CritterSystem.View",
    };

    private static readonly Source[] Sources;
    private static readonly Column[] Cols;

    public static readonly string[] Markers;
    public static readonly string[] Columns;

    public const int Capacity = 8192;

    private readonly ProfilerRecorder[] _recorders;
    private readonly double[] _buffer = new double[Capacity];
    private readonly long[] _counts = new long[Capacity];
    private readonly double[] _values;
    private readonly bool[] _have;

    static PerfRecorders()
    {
        int markers = MeanOnly.Length + Phases.Length;
        var sources = new Source[markers + 2];
        var columns = new Column[MeanOnly.Length + Phases.Length * 2 + 3];
        var names = new string[markers];
        int c = 0;
        for (int i = 0; i < markers; i++)
        {
            string name = i < MeanOnly.Length ? MeanOnly[i] : Phases[i - MeanOnly.Length];
            names[i] = name;
            sources[i] = new Source(ProfilerCategory.Scripts, name, NanosecondsPerMillisecond, true);
            string stem = "perf_" + Snake(name) + "_ms";
            columns[c++] = new Column(stem, i, Stat.Mean);
            if (i >= MeanOnly.Length) columns[c++] = new Column(stem + "_p95", i, Stat.P95);
        }

        int frame = markers;
        int gc = markers + 1;
        sources[frame] = new Source(ProfilerCategory.Internal, "Main Thread", NanosecondsPerMillisecond, false);
        sources[gc] = new Source(ProfilerCategory.Memory, "GC Allocated In Frame", 1d, false);
        columns[c++] = new Column("perf_frame_ms_p95", frame, Stat.P95);
        columns[c++] = new Column("perf_frame_ms_max", frame, Stat.Max);
        columns[c++] = new Column("perf_gc_alloc_bytes", gc, Stat.Sum);

        Sources = sources;
        Cols = columns;
        Markers = names;
        Columns = new string[columns.Length];
        for (int i = 0; i < columns.Length; i++) Columns[i] = columns[i].Name;
    }

    public PerfRecorders()
    {
        _recorders = new ProfilerRecorder[Sources.Length];
        for (int i = 0; i < _recorders.Length; i++)
        {
            // Keep the CSV columns for historical runs without starting recorders for removed markers.
            if (Sources[i].Name.StartsWith("BiosphereSystem.", StringComparison.Ordinal)) continue;
            _recorders[i] = ProfilerRecorder.StartNew(Sources[i].Category, Sources[i].Name, Capacity);
        }
        _values = new double[Cols.Length];
        _have = new bool[Cols.Length];
    }

    public static int SourceCount => Sources.Length;

    // Reads every recorder once, resets it, and fills one value per column. Nothing is allocated.
    public void Take()
    {
        Array.Clear(_have, 0, _have.Length);
        for (int s = 0; s < _recorders.Length; s++)
        {
            if (!TryTakeStats(s, out double mean, out double p95, out double max, out double sum)) continue;
            for (int c = 0; c < Cols.Length; c++)
            {
                if (Cols[c].Source != s) continue;
                if (Cols[c].Stat == Stat.Mean && double.IsNaN(mean)) continue;
                _have[c] = true;
                _values[c] = Cols[c].Stat switch
                {
                    Stat.Mean => mean,
                    Stat.P95 => p95,
                    Stat.Max => max,
                    _ => sum,
                };
            }
        }
    }

    public bool TryGetValue(int column, out double value)
    {
        value = _values[column];
        return _have[column];
    }

    public bool TryTakeStats(int index, out double mean, out double p95, out double max)
        => TryTakeStats(index, out mean, out p95, out max, out _);

    // Values are in the unit of the column: milliseconds for markers and the frame, bytes for the GC counter.
    // Marker: `mean` is the time of one invocation (NaN when none), `p95`, `max` and `sum` are over the frames
    // that invoked it. Counter: all four are over the frames. False when the recorder is unavailable or empty.
    public bool TryTakeStats(int index, out double mean, out double p95, out double max, out double sum)
    {
        mean = double.NaN;
        p95 = max = sum = 0d;
        ref ProfilerRecorder recorder = ref _recorders[index];
        if (!recorder.Valid) return false;
        int available = recorder.Count;
        if (available <= 0) return false;

        // A full recorder wraps around and keeps the newest samples; read those, oldest first.
        int count = Math.Min(available, _buffer.Length);
        int first = available - count;
        double scale = Sources[index].Scale;
        for (int i = 0; i < count; i++)
        {
            ProfilerRecorderSample sample = recorder.GetSample(first + i);
            _buffer[i] = sample.Value * scale;
            _counts[i] = sample.Count;
        }
        recorder.Reset();
        recorder.Start();

        return PerfAggregation.Reduce(_buffer, _counts, count, Sources[index].Marker, out mean, out p95, out max, out sum, out _);
    }

    // Mean, nearest-rank 95th percentile, maximum and sum of the first `count` entries; the buffer is reordered.
    public static void Summarize(double[] buffer, int count, out double mean, out double p95, out double max, out double sum)
    {
        mean = p95 = max = sum = 0d;
        if (count <= 0) return;

        double total = 0d;
        double top = double.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            double v = buffer[i];
            total += v;
            if (v > top) top = v;
        }
        sum = total;
        mean = total / count;
        max = top;
        p95 = Percentile(buffer, count, 0.95);
    }

    // Nearest-rank percentile by quickselect on the first `count` entries; the buffer is reordered.
    public static double Percentile(double[] buffer, int count, double fraction)
    {
        if (count <= 0) return 0d;
        int rank = (int)Math.Ceiling(fraction * count) - 1;
        if (rank < 0) rank = 0;
        if (rank > count - 1) rank = count - 1;

        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            double pivot = buffer[lo + ((hi - lo) >> 1)];
            int i = lo, j = hi;
            while (i <= j)
            {
                while (buffer[i] < pivot) i++;
                while (buffer[j] > pivot) j--;
                if (i > j) break;
                (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
                i++;
                j--;
            }
            if (rank <= j) hi = j;
            else if (rank >= i) lo = i;
            else break;
        }
        return buffer[rank];
    }

    public static string Snake(string marker)
    {
        var sb = new System.Text.StringBuilder(marker.Length + 8);
        for (int i = 0; i < marker.Length; i++)
        {
            char ch = marker[i];
            if (ch == '.') { sb.Append('_'); continue; }
            if (char.IsUpper(ch) && i > 0 && marker[i - 1] != '.') sb.Append('_');
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        for (int i = 0; i < _recorders.Length; i++)
            if (_recorders[i].Valid) _recorders[i].Dispose();
    }
}
