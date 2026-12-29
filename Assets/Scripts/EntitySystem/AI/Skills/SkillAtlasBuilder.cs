using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Random = Unity.Mathematics.Random;

public static class SkillAtlasBuilder
{
    public const uint DefaultSeed = 0x5A17C0DEu;
    public const int DefaultCount = 38;
    public const float PoissonRadiusScale = 0.83f;
    public const float PointMargin = 0.03f;
    public const int OversampleFactor = 40;
    public const float RadiusRelax = 0.9f;
    public const float MinRimHeight = 0.05f;
    private const double Eps = 1e-12;

    private struct Tri
    {
        public int A, B, C;
        public double Ox, Oy, R2;
    }

    public static SkillAtlas BuildDefault(int count = DefaultCount, uint seed = DefaultSeed)
    {
        Generate(count, seed, out var points, out var potential);
        var positions = new Vector2[count];
        for (int i = 0; i < count; i++) positions[i] = new Vector2(points[i].x, points[i].y);
        var skills = DefaultSkills();
        var table = DefaultXpSources();
        if (skills.Length != count)
        {
            var resized = new SkillAtlas.Skill[count];
            for (int i = 0; i < count; i++) resized[i] = i < skills.Length ? skills[i] : FillerSkill(i);
            skills = resized;
        }
        if (count < DefaultCount) table = System.Array.FindAll(table, x => x.Skill < count);
        return SkillAtlas.Create(positions, potential, skills, table);
    }

    public static void Generate(int count, uint seed, out float2[] points, out ulong[] potential)
    {
        var rng = Random.CreateFromIndex(seed);
        points = SamplePoints(count, ref rng);
        potential = Triangulate(points);
    }

    // The links of the atlas: a triangulation, so no two of them cross.
    public static ulong[] Triangulate(float2[] points)
    {
        var potential = new ulong[points.Length];
        var tris = Delaunay(points);
        DropFlatRim(points, tris);
        for (int t = 0; t < tris.Count; t++)
        {
            Link(potential, tris[t].A, tris[t].B);
            Link(potential, tris[t].B, tris[t].C);
            Link(potential, tris[t].C, tris[t].A);
        }
        return potential;
    }

    public static bool HasCrossing(float2[] points, ulong[] potential)
    {
        int n = points.Length;
        for (int a = 0; a < n; a++)
        for (ulong rb = potential[a] & ~((2ul << a) - 1ul); rb != 0ul; rb &= rb - 1ul)
        {
            int b = math.tzcnt(rb);
            for (int c = a + 1; c < n; c++)
            {
                if (c == b) continue;
                for (ulong rd = potential[c] & ~((2ul << c) - 1ul); rd != 0ul; rd &= rd - 1ul)
                {
                    int d = math.tzcnt(rd);
                    if (d != b && Cross(points[a], points[b], points[c], points[d])) return true;
                }
            }
        }
        return false;
    }

    private static bool Cross(float2 a, float2 b, float2 c, float2 d)
        => Orient(a, b, c) * Orient(a, b, d) < 0.0 && Orient(c, d, a) * Orient(c, d, b) < 0.0;

    public static bool HasK5(ulong[] potential, int count)
    {
        for (int a = 0; a < count; a++)
        {
            ulong na = potential[a];
            for (ulong rb = na & ~((2ul << a) - 1ul); rb != 0ul; rb &= rb - 1ul)
            {
                int b = math.tzcnt(rb);
                ulong nab = na & potential[b];
                for (ulong rc = nab & ~((2ul << b) - 1ul); rc != 0ul; rc &= rc - 1ul)
                {
                    int c = math.tzcnt(rc);
                    ulong nabc = nab & potential[c];
                    for (ulong rd = nabc & ~((2ul << c) - 1ul); rd != 0ul; rd &= rd - 1ul)
                    {
                        int d = math.tzcnt(rd);
                        if ((nabc & potential[d]) != 0ul) return true;
                    }
                }
            }
        }
        return false;
    }

    private static void Link(ulong[] rows, int a, int b)
    {
        rows[a] |= 1ul << b;
        rows[b] |= 1ul << a;
    }

    private static float2[] SamplePoints(int count, ref Random rng)
    {
        float radius = PoissonRadiusScale / math.sqrt(count);
        var pool = new List<float2>(count * 2);
        while (true)
        {
            pool.Clear();
            int tries = count * OversampleFactor;
            for (int i = 0; i < tries; i++)
            {
                float2 p = PointMargin + rng.NextFloat2() * (1f - 2f * PointMargin);
                bool free = true;
                for (int j = 0; j < pool.Count && free; j++) free = math.distancesq(pool[j], p) >= radius * radius;
                if (free) pool.Add(p);
            }
            if (pool.Count >= count) break;
            radius *= RadiusRelax;
        }
        while (pool.Count > count)
        {
            int drop = rng.NextInt(pool.Count);
            pool[drop] = pool[pool.Count - 1];
            pool.RemoveAt(pool.Count - 1);
        }
        return pool.ToArray();
    }

    private static List<Tri> Delaunay(float2[] points)
    {
        int n = points.Length;
        var x = new double[n + 3];
        var y = new double[n + 3];
        for (int i = 0; i < n; i++) { x[i] = points[i].x; y[i] = points[i].y; }
        x[n] = -50; y[n] = -50;
        x[n + 1] = 50; y[n + 1] = -50;
        x[n + 2] = 0.5; y[n + 2] = 100;

        var tris = new List<Tri> { MakeTri(x, y, n, n + 1, n + 2) };
        var bad = new List<int>();
        var edges = new List<(int, int)>();
        for (int p = 0; p < n; p++)
        {
            bad.Clear();
            for (int t = 0; t < tris.Count; t++)
            {
                double dx = x[p] - tris[t].Ox, dy = y[p] - tris[t].Oy;
                if (dx * dx + dy * dy < tris[t].R2 - Eps) bad.Add(t);
            }
            edges.Clear();
            for (int k = 0; k < bad.Count; k++)
            {
                var t = tris[bad[k]];
                edges.Add((t.A, t.B));
                edges.Add((t.B, t.C));
                edges.Add((t.C, t.A));
            }
            for (int k = bad.Count - 1; k >= 0; k--)
            {
                tris[bad[k]] = tris[tris.Count - 1];
                tris.RemoveAt(tris.Count - 1);
            }
            for (int e = 0; e < edges.Count; e++)
            {
                int shared = 0;
                for (int f = 0; f < edges.Count; f++)
                    if (e != f && ((edges[e].Item1 == edges[f].Item1 && edges[e].Item2 == edges[f].Item2)
                        || (edges[e].Item1 == edges[f].Item2 && edges[e].Item2 == edges[f].Item1))) shared++;
                if (shared == 0) tris.Add(MakeTri(x, y, edges[e].Item1, edges[e].Item2, p));
            }
        }
        for (int t = tris.Count - 1; t >= 0; t--)
            if (tris[t].A >= n || tris[t].B >= n || tris[t].C >= n) tris.RemoveAt(t);
        return tris;
    }

    private static Tri MakeTri(double[] x, double[] y, int a, int b, int c)
    {
        double d = 2.0 * (x[a] * (y[b] - y[c]) + x[b] * (y[c] - y[a]) + x[c] * (y[a] - y[b]));
        double a2 = x[a] * x[a] + y[a] * y[a], b2 = x[b] * x[b] + y[b] * y[b], c2 = x[c] * x[c] + y[c] * y[c];
        double ox = (a2 * (y[b] - y[c]) + b2 * (y[c] - y[a]) + c2 * (y[a] - y[b])) / d;
        double oy = (a2 * (x[c] - x[b]) + b2 * (x[a] - x[c]) + c2 * (x[b] - x[a])) / d;
        double dx = x[a] - ox, dy = y[a] - oy;
        return new Tri { A = a, B = b, C = c, Ox = ox, Oy = oy, R2 = dx * dx + dy * dy };
    }

    private static double Orient(float2 a, float2 b, float2 c)
        => (double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x);

    // A flat triangle on the rim draws its outer link through the third skill: the link goes, the rest stays a triangulation.
    private static void DropFlatRim(float2[] points, List<Tri> tris)
    {
        while (true)
        {
            int flattest = -1;
            double lowest = MinRimHeight;
            for (int t = 0; t < tris.Count; t++)
            {
                double height = RimHeight(points, tris, t);
                if (height >= lowest) continue;
                lowest = height;
                flattest = t;
            }
            if (flattest < 0) return;
            tris.RemoveAt(flattest);
        }
    }

    // Height over the outer side of a triangle with exactly one outer side, infinity for any other.
    private static double RimHeight(float2[] points, List<Tri> tris, int t)
    {
        var tri = tris[t];
        bool ab = IsRim(tris, tri.A, tri.B), bc = IsRim(tris, tri.B, tri.C), ca = IsRim(tris, tri.C, tri.A);
        if ((ab ? 1 : 0) + (bc ? 1 : 0) + (ca ? 1 : 0) != 1) return double.PositiveInfinity;
        float2 a = points[ab ? tri.A : bc ? tri.B : tri.C];
        float2 b = points[ab ? tri.B : bc ? tri.C : tri.A];
        float2 c = points[ab ? tri.C : bc ? tri.A : tri.B];
        return math.abs(Orient(a, b, c)) / math.distance(a, b);
    }

    private static bool IsRim(List<Tri> tris, int a, int b)
    {
        int shared = 0;
        for (int t = 0; t < tris.Count; t++)
            if (Has(tris[t], a) && Has(tris[t], b)) shared++;
        return shared == 1;
    }

    private static bool Has(Tri t, int v) => t.A == v || t.B == v || t.C == v;

    private static SkillAtlas.Skill Make(string name, SkillChannel channel, SkillCurve curve, SkillNeed need, SkillCategory category = SkillCategory.Survival, bool divider = false)
        => new() { Name = name, IconId = name, Category = category, Channel = channel, IsDivider = divider, Curve = curve, BaseXp = 1.25f, XpExp = 0.48f, Need = need };

    private static SkillAtlas.Skill FillerSkill(int i)
        => Make("Skill " + i, SkillChannel.None, SkillCurve.ProfileB, SkillNeed.None);

    public static SkillAtlas.Skill[] DefaultSkills()
    {
        var a = SkillCurve.ProfileA;
        var b = SkillCurve.ProfileB;
        var c = SkillCurve.ProfileC;
        return new[]
        {
            Make("Locomotion", SkillChannel.Speed, SkillCurve.Walk, SkillNeed.Mobility, SkillCategory.Mobility),
            Make("Sprint", SkillChannel.RunSpeed, SkillCurve.Run, SkillNeed.Danger, SkillCategory.Mobility),
            Make("Endurance", SkillChannel.MoveEnergyCost, b, SkillNeed.Mobility, SkillCategory.Mobility, true),
            Make("Strike", SkillChannel.Attack, a, SkillNeed.Aggression, SkillCategory.Combat),
            Make("Tempo", SkillChannel.Cooldown, b, SkillNeed.Aggression, SkillCategory.Combat, true),
            Make("Menace", SkillChannel.GroupBonus, b, SkillNeed.Aggression, SkillCategory.Combat),
            Make("Toughness", SkillChannel.DamageTaken, b, SkillNeed.Danger, SkillCategory.Defense, true),
            Make("Vitality", SkillChannel.Health, a, SkillNeed.Danger, SkillCategory.Defense),
            Make("Recovery", SkillChannel.RestHeal, b, SkillNeed.Danger, SkillCategory.Survival),
            Make("Reserves", SkillChannel.EnergyCapacity, a, SkillNeed.Hunger, SkillCategory.Survival),
            Make("Digestion", SkillChannel.EatSpeed, b, SkillNeed.Hunger, SkillCategory.Survival),
            Make("Scent", SkillChannel.Detection, c, SkillNeed.Hunger, SkillCategory.Survival),
            Make("Hauling", SkillChannel.Carry, b, SkillNeed.Storage, SkillCategory.Industry),
            Make("Storekeeping", SkillChannel.StoreEfficiency, b, SkillNeed.Storage, SkillCategory.Industry),
            Make("Nursing", SkillChannel.Feed, b, SkillNeed.Care, SkillCategory.Social),
            Make("Fertility", SkillChannel.ReproduceCost, b, SkillNeed.Breeding, SkillCategory.Survival, true),
            Make("Lunge", SkillChannel.DashReach, b, SkillNeed.Aggression, SkillCategory.Combat),
            Make("Poise", SkillChannel.ChargeRate, b, SkillNeed.Aggression, SkillCategory.Combat),
            Make("Parry", SkillChannel.GuardCost, b, SkillNeed.Danger, SkillCategory.Defense, true),
            Make("Footwork", SkillChannel.DodgeChance, b, SkillNeed.Danger, SkillCategory.Defense),
            Make("Steadiness", SkillChannel.KnockbackTaken, b, SkillNeed.Danger, SkillCategory.Defense, true),
            Make("Stonecutting", SkillChannel.MineSpeed, b, SkillNeed.Industry, SkillCategory.Industry),
            Make("Toolcare", SkillChannel.ToolWear, b, SkillNeed.Industry, SkillCategory.Craft, true),
            Make("Artisanry", SkillChannel.CraftMatch, b, SkillNeed.Craft, SkillCategory.Craft),
            Make("Thrift", SkillChannel.CraftCost, b, SkillNeed.Craft, SkillCategory.Craft, true),
            Make("Salvaging", SkillChannel.SalvageChance, b, SkillNeed.Craft, SkillCategory.Craft),
            Make("Hearthkeeping", SkillChannel.FlameEfficiency, b, SkillNeed.Thermal, SkillCategory.Survival),
            Make("Masonry", SkillChannel.BuildEfficiency, b, SkillNeed.Industry, SkillCategory.Industry),
            Make("Woodcraft", SkillChannel.GatherYield, b, SkillNeed.Industry, SkillCategory.Industry),
            Make("Grip", SkillChannel.HandleWeight, b, SkillNeed.Storage, SkillCategory.Industry),
            Make("Acclimation", SkillChannel.ColdResist, b, SkillNeed.Thermal, SkillCategory.Environment, true),
            Make("Surefoot", SkillChannel.SlopePenalty, b, SkillNeed.Mobility, SkillCategory.Mobility, true),
            Make("Weatherproof", SkillChannel.HazardResist, b, SkillNeed.Thermal, SkillCategory.Environment, true),
            Make("Composure", SkillChannel.StressGain, b, SkillNeed.Mind, SkillCategory.Mind, true),
            Make("Willpower", SkillChannel.WillCost, b, SkillNeed.Mind, SkillCategory.Mind, true),
            Make("Wayfinding", SkillChannel.SpatialMemory, b, SkillNeed.Mobility, SkillCategory.Knowledge),
            Make("Diplomacy", SkillChannel.FamiliarityRate, b, SkillNeed.Social, SkillCategory.Social),
            Make("Aptitude", SkillChannel.LessonGain, b, SkillNeed.Social, SkillCategory.Knowledge),
        };
    }

    public static SkillAtlas.XpSource[] DefaultXpSources() => new[]
    {
        Xp(EntityAction.MoveTo, 0, 0.55f), Xp(EntityAction.MoveTo, 2, 0.3f),
        Xp(SkillEvent.Sprint, 1, 0.65f),
        Xp(EntityAction.Attack, 3, 1f), Xp(EntityAction.Attack, 4, 1f),
        Xp(EntityAction.Signal, 5, 1f), Xp(EntityAction.Signal, 6, 0.5f),
        Xp(EntityAction.Rest, 7, 0.6f), Xp(EntityAction.Rest, 8, 0.6f),
        Xp(EntityAction.Eat, 9, 1f), Xp(EntityAction.Eat, 10, 1f),
        Xp(EntityAction.Take, 12, 1f), Xp(EntityAction.Take, 11, 0.5f),
        Xp(EntityAction.Put, 13, 1f),
        Xp(EntityAction.Give, 14, 2f),
        Xp(EntityAction.Reproduce, 15, 5f),
        Xp(SkillEvent.Dash, 16, 1.5f),
        Xp(SkillEvent.Charge, 17, 1.5f),
        Xp(SkillEvent.Guard, 18, 1.5f),
        Xp(SkillEvent.Dodge, 19, 1.5f),
        Xp(SkillEvent.Impact, 20, 1.5f),
        Xp(SkillEvent.Mine, 21, 1.5f),
        Xp(SkillEvent.Tool, 22, 1.5f),
        Xp(EntityAction.Craft, 23, 1.5f),
        Xp(EntityAction.Craft, 24, 1.5f),
        Xp(SkillEvent.Salvage, 25, 1.5f),
        Xp(SkillEvent.Flame, 26, 0.45f),
        Xp(EntityAction.Build, 27, 1.5f),
        Xp(SkillEvent.Gather, 28, 1.5f),
        Xp(SkillEvent.Handle, 29, 1.5f),
        Xp(SkillEvent.Cold, 30, 0.45f),
        Xp(SkillEvent.Terrain, 31, 0.45f),
        Xp(SkillEvent.Hazard, 32, 1.5f),
        Xp(SkillEvent.Stress, 33, 0.45f),
        Xp(SkillEvent.Will, 34, 0.45f),
        Xp(SkillEvent.Route, 35, 0.45f),
        Xp(SkillEvent.Social, 36, 0.45f),
        Xp(SkillEvent.Lesson, 37, 1.5f),
    };

    private static SkillAtlas.XpSource Xp(SkillEvent action, int skill, float xp)
        => Xp((EntityAction)action, skill, xp);

    private static SkillAtlas.XpSource Xp(EntityAction action, int skill, float xp)
        => new() { Action = (byte)action, Skill = (byte)skill, Xp = xp };
}
