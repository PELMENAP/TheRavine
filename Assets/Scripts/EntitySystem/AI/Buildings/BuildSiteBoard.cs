using Unity.Mathematics;
using TheRavine.Base;

// The build sites of one colony; slots are taken once at construction.
public sealed class BuildSiteBoard
{
    public readonly BuildSite[] Slots = new BuildSite[PopulationSnapshot.MaxSitesPerColony];

    public BuildSiteBoard()
    {
        for (int i = 0; i < Slots.Length; i++) Slots[i] = new BuildSite();
    }

    public int Active
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Slots.Length; i++) if (Slots[i].Active) n++;
            return n;
        }
    }

    public int Living
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Slots.Length; i++) if (Slots[i].Active && Slots[i].Standing > 0) n++;
            return n;
        }
    }

    public bool TryAcquire(int limit, out BuildSite site)
    {
        int used = 0;
        site = null;
        for (int i = 0; i < Slots.Length; i++)
        {
            if (Slots[i].Active) used++;
            else site ??= Slots[i];
        }
        if (site != null && used < math.min(limit, Slots.Length)) return true;
        site = null;
        return false;
    }

    public bool Covers(float2 p)
    {
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i].Active && Slots[i].Covers(p)) return true;
        return false;
    }

    public bool TooClose(float2 p, float spacing)
    {
        float s2 = spacing * spacing;
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i].Active && math.distancesq(Slots[i].Position, p) < s2) return true;
        return false;
    }

    // The nearest site that still needs a cell, a repair, or has not been given up.
    public bool TryNearestNeeding(float2 p, double now, float staleAfter, out BuildSite site)
    {
        site = null;
        float best = float.MaxValue;
        for (int i = 0; i < Slots.Length; i++)
        {
            var s = Slots[i];
            if (!s.NeedsWork(now, staleAfter)) continue;
            float d = math.distancesq(s.Position, p);
            if (d >= best) continue;
            best = d;
            site = s;
        }
        return site != null;
    }

    // The standing site whose footprint holds the point.
    public bool TryCovering(float2 p, out BuildSite site)
    {
        for (int i = 0; i < Slots.Length; i++)
        {
            if (!Slots[i].Active || !Slots[i].Covers(p)) continue;
            site = Slots[i];
            return true;
        }
        site = null;
        return false;
    }

    public void Capture(double now, out PopulationSnapshot.Site[] saved)
    {
        int n = Active;
        saved = n == 0 ? null : new PopulationSnapshot.Site[n];
        int k = 0;
        for (int i = 0; i < Slots.Length && k < n; i++)
            if (Slots[i].Active) Slots[i].Capture(now, out saved[k++]);
    }

    public void Restore(PopulationSnapshot.Site[] saved, in BuildingLimits limits, double now)
    {
        if (saved == null) return;
        for (int i = 0; i < saved.Length && i < Slots.Length; i++) Slots[i].Restore(in saved[i], in limits, now);
    }
}
