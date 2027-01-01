using System;
using TheRavine.EntityControl;

// How well a creature knows the strangers it met lately. A stranger out of sight is forgotten slowly, a blow is held against it for a while.
public sealed class StrangerMemory
{
    private struct Entry
    {
        public StatsComponent Key;
        public float  Value;
        public double Seen;
        public double GrudgeUntil;
    }

    public const int Capacity = 4;

    private readonly Entry[] _entries = new Entry[Capacity];

    public float Meet(StatsComponent stranger, double now, float dt, float pace, in SimulationRules.RulesFrame r)
    {
        if (stranger == null) return 0f;
        stranger.LastEncounter = now;
        pace *= stranger.FamiliarityRate;
        ref Entry e = ref Take(stranger, now, in r);
        float value = FamiliarityMath.Fade(e.Value, (float)(now - e.Seen) - dt, r.FamiliarityForgetTau);
        e.Value = now < e.GrudgeUntil ? 0f : FamiliarityMath.Grow(value, dt * pace, r.FamiliarityTau);
        e.Seen  = now;
        return e.Value;
    }

    public float Gift(StatsComponent giver, double now, in SimulationRules.RulesFrame r)
    {
        ref Entry e = ref Take(giver, now, in r);
        e.Value = FamiliarityMath.Gift(FamiliarityMath.Fade(e.Value, (float)(now - e.Seen), r.FamiliarityForgetTau), r.FamiliarityGift);
        e.Seen  = now;
        e.GrudgeUntil = 0d;
        return e.Value;
    }

    public void Break(StatsComponent harmer, double now, in SimulationRules.RulesFrame r, float rate = 1f)
    {
        ref Entry e = ref Take(harmer, now, in r);
        e.Value = 0f;
        e.Seen  = now;
        e.GrudgeUntil = now + r.FamiliarityGrudge / (rate * harmer.FamiliarityRate);
    }

    public void Clear() => Array.Clear(_entries, 0, _entries.Length);

    // The entry of this stranger, or the one least worth keeping. A live grudge is kept as long as full trust.
    private ref Entry Take(StatsComponent stranger, double now, in SimulationRules.RulesFrame r)
    {
        int   worst = 0;
        float least = float.MaxValue;
        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (ReferenceEquals(e.Key, stranger)) return ref e;
            float worth = e.Key == null || e.Key.IsDisposed ? -1f
                : now < e.GrudgeUntil ? 1f
                : FamiliarityMath.Fade(e.Value, (float)(now - e.Seen), r.FamiliarityForgetTau);
            if (worth >= least) continue;
            least = worth;
            worst = i;
        }
        _entries[worst] = new Entry { Key = stranger, Seen = now };
        return ref _entries[worst];
    }
}
