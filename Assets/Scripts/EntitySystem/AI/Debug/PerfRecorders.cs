using System;
using Unity.Profiling;

public sealed class PerfRecorders : IDisposable
{
    public static readonly string[] Markers =
    {
        "Perception.Terrain", "Perception.Object", "Perception.Vectorize", "Perception.SurveyJobs",
        "EntityManager.TickAgents", "EntityManager.RunTickBatch",
    };

    public static readonly string[] Columns =
    {
        "perf_perception_terrain_ms", "perf_perception_object_ms", "perf_perception_vectorize_ms", "perf_perception_survey_jobs_ms",
        "perf_entity_manager_tick_agents_ms", "perf_entity_manager_run_tick_batch_ms",
    };

    private const int Capacity = 8192;
    private const double NanosecondsPerMillisecond = 1e-6;

    private readonly ProfilerRecorder[] _recorders = new ProfilerRecorder[Markers.Length];

    public PerfRecorders()
    {
        for (int i = 0; i < _recorders.Length; i++)
            _recorders[i] = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, Markers[i], Capacity);
    }

    public bool TryTakeMeanMs(int index, out double milliseconds)
    {
        milliseconds = 0d;
        ref ProfilerRecorder recorder = ref _recorders[index];
        if (!recorder.Valid) return false;
        int count = recorder.Count;
        if (count <= 0) return false;
        double sum = 0d;
        for (int i = 0; i < count; i++) sum += recorder.GetSample(i).Value;
        recorder.Reset();
        milliseconds = sum / count * NanosecondsPerMillisecond;
        return true;
    }

    public void Dispose()
    {
        for (int i = 0; i < _recorders.Length; i++)
            if (_recorders[i].Valid) _recorders[i].Dispose();
    }
}
