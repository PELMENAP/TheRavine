using Unity.Mathematics;

public sealed class SkillInheritance
{
    public float[] Levels;
    public float[] Peaks;

    public static SkillInheritance Capture(SkillGraphStore store, int index, float now, SkillGraphTopology topology, in SimulationRules.RulesFrame rules)
    {
        if (store == null || !store.IsCreated || topology == null || (uint)index >= (uint)store.Capacity || topology.Count != store.SkillCount) return null;
        store.Materialize(index, now, topology, in rules);
        int n = store.SkillCount;
        var result = new SkillInheritance { Levels = new float[n], Peaks = new float[n] };
        for (int v = 0; v < n; v++)
        {
            result.Levels[v] = store.Level(index, v);
            result.Peaks[v] = store.Peak(index, v);
        }
        return result;
    }

    public bool Matches(int skillCount) => Levels != null && Peaks != null && Levels.Length == skillCount && Peaks.Length == skillCount;

    public bool Apply(SkillGraphStore store, int index, float now)
    {
        if (store == null || !store.IsCreated || (uint)index >= (uint)store.Capacity || !Matches(store.SkillCount)) return false;
        for (int v = 0; v < Levels.Length; v++)
        {
            float level = Sanitize(Levels[v]);
            store.SetReplicated(index, v, level, Sanitize(Peaks[v]), now);
        }
        store.MarkDirty(index);
        return true;
    }

    private static float Sanitize(float value)
        => math.isfinite(value) ? math.clamp(value, 0f, SkillGraphTopology.MaxPhiPeak) : 0f;
}
