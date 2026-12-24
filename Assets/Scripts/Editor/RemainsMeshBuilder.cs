using System.Collections.Generic;
using UnityEngine;

// Shapes of what a life leaves behind and starts from: a snapped trunk, its stump, meat and a sapling. One surface per level of detail, plain data, so it also builds outside the editor.
// Vertex colour is the tint in sRGB; its alpha is the weight of the bark texture, 0 on wood, moss, fungus and meat.
// On a sapling the texture is the foliage of the grown tree: its alpha cuts the cards, the stem has weight 0.
public static class RemainsMeshBuilder
{
    public const int LodCount = 3;
    public const float BirchStumpHeight = 4.7f;
    public const float SpruceStumpHeight = 2.8f;
    public const float LogLength = 33f;

    private const float BarkRepeat = 0.275f;
    private const float Tau = Mathf.PI * 2f;

    public enum Species { Birch, Spruce }
    public enum Cut { Steak, Haunch, Ribs }

    private static readonly int[] TrunkSides = { 14, 9, 6 };
    private static readonly int[] LimbSides = { 6, 4, 3 };
    private static readonly int[] LogRings = { 13, 8, 4 };
    private static readonly int[] SteakSides = { 22, 13, 8 };
    private static readonly int[] MeatSides = { 14, 9, 6 };

    private static readonly Color Sapwood = new(0.89f, 0.74f, 0.50f, 0f);
    private static readonly Color Heartwood = new(0.64f, 0.42f, 0.24f, 0f);
    private static readonly Color YearRing = new(0.71f, 0.51f, 0.30f, 0f);
    private static readonly Color BarkEdge = new(0.27f, 0.18f, 0.13f, 0f);
    private static readonly Color Moss = new(0.33f, 0.44f, 0.16f, 0.15f);
    private static readonly Color RedMeat = new(0.76f, 0.17f, 0.16f, 0f);
    private static readonly Color DarkMeat = new(0.50f, 0.06f, 0.10f, 0f);
    private static readonly Color PinkMeat = new(0.88f, 0.36f, 0.32f, 0f);
    private static readonly Color Fat = new(0.97f, 0.89f, 0.78f, 0f);
    private static readonly Color Bone = new(0.95f, 0.92f, 0.82f, 0f);
    private static readonly Color Marrow = new(0.70f, 0.36f, 0.32f, 0f);

    public sealed class Surface
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Vector3> Normals = new();
        public readonly List<Vector2> Uvs = new();
        public readonly List<Color> Colors = new();
        public readonly List<int> Triangles = new();
        private readonly List<int> groups = new();
        private readonly Dictionary<int, Vector3> foliage = new();
        private int group;

        public void NextGroup() => group++;

        public int Add(Vector3 position, Vector2 uv, Color color)
        {
            Vertices.Add(position);
            Uvs.Add(uv);
            Colors.Add(color);
            groups.Add(group);
            return Vertices.Count - 1;
        }

        // A leaf card is lit as part of the crown, not as the flat sheet it is.
        public int AddFoliage(Vector3 position, Vector2 uv, Color color, Vector3 normal)
        {
            int index = Add(position, uv, color);
            foliage[index] = normal;
            return index;
        }

        public void Triangle(int a, int b, int c)
        {
            Triangles.Add(a);
            Triangles.Add(b);
            Triangles.Add(c);
        }

        // Joins two rows of the same length; the front looks along cross(row, next - row).
        public void Strip(int row, int next, int count)
        {
            for (int i = 0; i < count - 1; i++)
            {
                Triangle(row + i, row + i + 1, next + i);
                Triangle(row + i + 1, next + i + 1, next + i);
            }
        }

        public void Fan(int row, int count, int tip)
        {
            for (int i = 0; i < count - 1; i++) Triangle(row + i, row + i + 1, tip);
        }

        // Smooth inside a group, hard between groups; the texture seam of a tube stays smooth.
        public void BuildNormals()
        {
            var sums = new Dictionary<(int, int, int, int), Vector3>();
            for (int i = 0; i < Triangles.Count; i += 3)
            {
                Vector3 a = Vertices[Triangles[i]];
                Vector3 face = Vector3.Cross(Vertices[Triangles[i + 1]] - a, Vertices[Triangles[i + 2]] - a);
                for (int k = 0; k < 3; k++)
                {
                    var key = Key(Triangles[i + k]);
                    sums.TryGetValue(key, out Vector3 sum);
                    sums[key] = sum + face;
                }
            }

            Normals.Clear();
            for (int i = 0; i < Vertices.Count; i++)
                Normals.Add(foliage.TryGetValue(i, out Vector3 crown) ? crown : sums.TryGetValue(Key(i), out Vector3 sum) && sum.sqrMagnitude > 0f ? sum.normalized : Vector3.up);
        }

        private (int, int, int, int) Key(int i)
        {
            Vector3 p = Vertices[i];
            return (Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.y * 1000f), Mathf.RoundToInt(p.z * 1000f), groups[i]);
        }
    }

    // One cross section of a trunk or a limb: right x up looks along the axis of growth.
    private struct Section
    {
        public Vector3 Centre, Right, Up, Axis;
        public float Radius;

        public Vector3 At(float angle, float radius, float along) =>
            Centre + Right * (Mathf.Cos(angle) * radius) + Up * (Mathf.Sin(angle) * radius) + Axis * along;
    }

    public static Surface Stump(Species species, int seed, int lod)
    {
        var s = new Surface();
        var random = new System.Random(seed);
        bool birch = species == Species.Birch;
        float height = birch ? BirchStumpHeight : SpruceStumpHeight;
        float hinge = Range(random, 0f, Tau);
        float mossSide = Range(random, 0f, Tau);
        float lobePhase = Range(random, 0f, Tau);
        int roots = random.Next(4, 7);
        int sides = TrunkSides[lod];

        float[] levels = lod == 0
            ? new[] { -0.7f, 0f, 0.35f, 0.9f, height * 0.5f, height }
            : lod == 1 ? new[] { -0.7f, 0.1f, 0.9f, height } : new[] { -0.7f, 0.5f, height };

        var section = new Section { Right = Vector3.forward, Up = Vector3.right, Axis = Vector3.up };
        int previous = -1;
        for (int l = 0; l < levels.Length; l++)
        {
            float y = levels[l];
            bool top = l == levels.Length - 1;
            section.Centre = new Vector3(0f, y, 0f);
            section.Radius = Mathf.Lerp(1.02f, birch ? 0.8f : 0.92f, Mathf.Clamp01(y / height));
            float flare = 0.55f * Mathf.Exp(-Mathf.Max(y, 0f) / 0.5f);

            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i % sides * Tau / sides;
                float lobe = 0.5f + 0.5f * Mathf.Cos(angle * roots + lobePhase);
                float radius = section.Radius * (1f + flare * (0.3f + lobe)) * (1f + 0.07f * Wave(angle, y, seed));
                float moss = Mathf.Clamp01(1.5f - y / (birch ? 0.9f : 1.3f)) * Mathf.Clamp01(0.55f + 0.6f * Mathf.Cos(angle - mossSide));
                Color color = Color.Lerp(BarkTint(species, Mathf.Lerp(0.62f, 1f, Mathf.Clamp01(y / 0.9f))), Moss, moss);
                s.Add(section.At(angle, radius, top ? Break(angle, hinge, seed, 1f) : 0f),
                    new Vector2(-(float)i / sides * 2f, y * BarkRepeat), color);
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            previous = row;
        }
        BreakFace(s, section, previous, sides, hinge, seed, 1f, lod);

        for (int i = 0; i < roots && lod < 2; i++)
        {
            float angle = (i * Tau - lobePhase) / roots;
            var outward = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            var side = new Vector3(outward.z, 0f, -outward.x);
            float reach = Range(random, 1.9f, 2.9f);
            float bend = Range(random, -0.5f, 0.5f);
            Limb(s, new[]
                {
                    outward * 0.55f + Vector3.up * 0.5f,
                    outward * 1.45f + Vector3.up * 0.2f + side * (bend * 0.3f),
                    outward * reach + Vector3.down * 0.3f + side * bend
                },
                new[] { 0.36f, 0.27f, 0.08f }, LimbSides[lod], BarkTint(species, 0.6f), Color.Lerp(BarkTint(species, 0.6f), Moss, 0.5f), false);
        }

        int shelves = birch ? 4 : 2;
        float shelfSide = Range(random, 0f, Tau);
        for (int i = 0; i < shelves; i++)
        {
            float y = height * (0.3f + 0.5f * i / shelves) + Range(random, -0.1f, 0.1f);
            float angle = shelfSide + Range(random, -0.55f, 0.55f);
            float size = Range(random, 0.34f, 0.55f);
            var outward = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            if (lod < 2) Shelf(s, outward * 0.78f + Vector3.up * y, outward, size, species, lod);
        }

        s.BuildNormals();
        return s;
    }

    // The trunk lies along X, as the capsule of the dead tree does.
    public static Surface Log(Species species, int seed, int lod)
    {
        var s = new Surface();
        var random = new System.Random(seed);
        bool birch = species == Species.Birch;
        float butt = birch ? 0.95f : 1f, tip = birch ? 0.42f : 0.34f;
        float hinge = Range(random, 0f, Tau);
        float bendPhase = Range(random, 0f, Tau);
        float bend = Range(random, 0.25f, 0.55f);
        int sides = TrunkSides[lod];
        int rings = LogRings[lod];

        Section At(float t) => new()
        {
            Centre = new Vector3((t - 0.5f) * LogLength, Mathf.Lerp(butt, tip, t) * 0.72f, bend * Mathf.Sin(t * 4.5f + bendPhase)),
            Right = Vector3.up,
            Up = Vector3.forward,
            Axis = Vector3.right,
            Radius = Mathf.Lerp(butt, tip, t) * (1f + 0.25f * Mathf.Exp(-t * 30f))
        };

        int first = 0, previous = -1;
        for (int r = 0; r <= rings; r++)
        {
            float t = (float)r / rings;
            Section section = At(t);
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i % sides * Tau / sides;
                float x = section.Centre.x;
                float radius = section.Radius * (1f + 0.06f * Wave(angle, x * 0.7f, seed));
                float along = r == 0 ? -Break(angle, hinge, seed, 0.9f) : r == rings ? Break(angle, hinge + 2f, seed + 1, 0.6f) : 0f;
                float upward = Mathf.Cos(angle);
                float moss = Mathf.Clamp01(upward * 1.4f - 0.35f) * Mathf.Clamp01(Wave(1.3f, x * 0.45f, seed + 5) * 1.6f + (birch ? 0f : 0.35f));
                Color color = Color.Lerp(BarkTint(species, Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(0.75f + upward * 0.6f))), Moss, moss);
                s.Add(section.At(angle, radius, along), new Vector2(-(float)i / sides * 2f, x * BarkRepeat), color);
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            else first = row;
            previous = row;
        }

        BreakFace(s, At(1f), previous, sides, hinge + 2f, seed + 1, 0.6f, Mathf.Max(lod, 1));
        Section root = At(0f);
        root.Axis = Vector3.left;
        BreakFace(s, root, first, sides, hinge, seed, 0.9f, lod);

        int stubs = birch ? 8 : 13;
        int kept = lod == 0 ? stubs : lod == 1 ? stubs / 2 + 1 : 3;
        for (int i = 0; i < stubs; i++)
        {
            float t = Mathf.Clamp01(0.22f + 0.74f * (i * 5 % stubs + Range(random, 0f, 0.8f)) / stubs);
            float angle = Range(random, -1.75f, 1.75f);
            float length = Range(random, 0.7f, birch ? 3.4f : 2.2f) * (i < 3 ? 1.35f : 1f);
            float lean = Range(random, 0.25f, 0.7f);
            float curl = Range(random, -0.3f, 0.3f);
            if (i >= kept) continue;

            Section section = At(t);
            Vector3 outward = section.Right * Mathf.Cos(angle) + section.Up * Mathf.Sin(angle);
            Vector3 along = (outward + Vector3.right * lean).normalized;
            Vector3 start = section.Centre + outward * (section.Radius * 0.7f);
            Vector3 middle = start + along * (length * 0.55f);
            Vector3 end = start + along * length + new Vector3(0f, 0.2f, curl) * length;
            float thick = section.Radius * (birch ? 0.27f : 0.2f);
            Color bark = BarkTint(species, birch ? 0.8f : 0.7f);
            Limb(s, lod == 2 ? new[] { start, end } : new[] { start, middle, end },
                lod == 2 ? new[] { thick, thick * 0.5f } : new[] { thick, thick * 0.75f, thick * 0.45f }, LimbSides[lod], bark, bark, true);
            if (birch && lod == 0 && length > 2f)
                Limb(s, new[] { middle, middle + (along + new Vector3(0.5f, 0.5f, -curl * 3f)).normalized * (length * 0.45f) },
                    new[] { thick * 0.55f, thick * 0.3f }, 4, bark, bark, true);
        }

        int shelves = birch ? 5 : 3;
        for (int i = 0; i < shelves; i++)
        {
            float t = 0.1f + 0.4f * i / shelves + Range(random, 0f, 0.05f);
            float size = Range(random, 0.3f, 0.5f);
            float facing = random.Next(2) == 0 ? 1f : -1f;
            if (lod == 2) continue;
            Section section = At(t);
            Shelf(s, section.Centre + new Vector3(0f, section.Radius * 0.25f, facing * section.Radius * 0.86f), Vector3.forward * facing, size, species, lod);
        }

        s.BuildNormals();
        return s;
    }

    // A young tree in the size of the old sprite: a thin stem with branches cut from the foliage of the grown tree.
    public static Surface Sapling(Species species, int seed, int lod)
    {
        var s = new Surface();
        var random = new System.Random(seed);
        bool birch = species == Species.Birch;
        float height = Range(random, 3.7f, 4.5f);
        float lean = Range(random, -0.14f, 0.14f), sway = Range(random, -0.25f, 0.25f);
        Color stem = birch ? new Color(0.62f, 0.55f, 0.48f, 0f) : new Color(0.38f, 0.27f, 0.19f, 0f);
        Vector3 Stem(float t) => new(lean * t * t * 2f, t * height * 0.9f - 0.15f, sway * Mathf.Sin(t * 3f));

        Limb(s, lod == 2 ? new[] { Stem(0f), Stem(1f) } : new[] { Stem(0f), Stem(0.35f), Stem(0.7f), Stem(1f) },
            lod == 2 ? new[] { 0.09f, 0.03f } : new[] { 0.1f, 0.075f, 0.05f, 0.02f }, LimbSides[lod], stem, stem, false);

        int cards = birch ? 14 : 21;
        int step = lod == 0 ? 1 : lod == 1 ? 2 : 4;
        float turn = Range(random, 0f, Tau);
        for (int i = 0; i < cards; i++)
        {
            float t = (float)i / (cards - 1);
            float size = (birch ? Mathf.Lerp(1.75f, 1.05f, t) : Mathf.Lerp(1.65f, 0.7f, t)) * Range(random, 0.88f, 1.12f);
            float rise = birch ? Range(random, 0.55f, 1.1f) : Mathf.Lerp(0f, 0.55f, t) + Range(random, -0.08f, 0.08f);
            float light = Range(random, 0.85f, 1.12f);
            if (i % step != 0) continue;

            float angle = turn + i * 2.4f;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 along = (outward + Vector3.up * rise).normalized;
            Card(s, Stem(Mathf.Lerp(birch ? 0.3f : 0.17f, 0.93f, t)), along, Vector3.Cross(Vector3.up, outward), size * (1f + 0.17f * (step - 1)), Leaf(species, light), lod == 0);
        }

        float tip = birch ? 1.1f : 1.25f;
        for (int i = 0; i < (lod == 2 ? 1 : 2); i++)
        {
            float angle = turn + i * Mathf.PI * 0.5f;
            Card(s, Stem(0.84f), Vector3.up, new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)), tip, Leaf(species, 1.1f), false);
        }

        s.BuildNormals();
        return s;
    }

    private static Color Leaf(Species species, float light) =>
        species == Species.Birch ? new Color(1.05f * light, 1.1f * light, 0.75f * light, 1f) : new Color(light, 1.1f * light, 0.95f * light, 1f);

    // One branch of the foliage texture, its foot in the middle of the lower edge; folded along the twig it keeps some depth from every side.
    private static void Card(Surface s, Vector3 foot, Vector3 along, Vector3 side, float size, Color color, bool folded)
    {
        Vector3 lift = Vector3.Cross(along, side);
        if (lift.y < 0f) lift = -lift;
        Vector3 fold = lift * (folded ? size * 0.16f : 0f);
        Vector3 half = side * (size * 0.5f);
        Vector3 end = foot + along * size;
        int row = s.Vertices.Count;
        int columns = folded ? 3 : 2;
        for (int edge = 0; edge < 2; edge++)
            for (int c = 0; c < columns; c++)
            {
                float u = (float)c / (columns - 1);
                float wing = u * 2f - 1f;
                Vector3 p = (edge == 0 ? foot : end) + half * wing + fold * Mathf.Abs(wing);
                Vector3 normal = (new Vector3(p.x, 0f, p.z) * 0.6f + Vector3.up * 0.8f).normalized;
                Color shade = Color.Lerp(new Color(color.r * 0.6f, color.g * 0.6f, color.b * 0.6f, 1f), color, edge);
                s.AddFoliage(p, new Vector2(u, edge), shade, normal);
            }
        s.Strip(row, row + columns, columns);
        s.NextGroup();
    }

    public static Surface Meat(Cut cut, int lod)
    {
        var s = new Surface();
        if (cut == Cut.Steak) Steak(s, lod);
        else if (cut == Cut.Haunch) Haunch(s, lod);
        else Ribs(s, lod);
        s.BuildNormals();
        return s;
    }

    // The slab of the old meat sprite: a fat rim, two muscles, marbling and a round bone.
    private static void Steak(Surface s, int lod)
    {
        int sides = SteakSides[lod];
        const float thickness = 0.62f;
        Vector3 Rim(float angle, float scale, float y)
        {
            float r = 1f + 0.1f * Mathf.Cos(angle * 2f + 0.6f) + 0.09f * Mathf.Cos(angle * 3f - 0.8f);
            return new Vector3(Mathf.Cos(angle) * r * 1.22f * scale, y, Mathf.Sin(angle) * r * 0.92f * scale);
        }

        (float scale, float y, Color color)[] wall = lod < 2
            ? new[] { (0.9f, -0.12f, DarkMeat), (1f, 0.1f, PinkMeat), (1.02f, thickness * 0.7f, Fat), (0.95f, thickness, Fat) }
            : new[] { (0.95f, -0.12f, DarkMeat), (1f, thickness, Fat) };
        int previous = -1;
        for (int l = 0; l < wall.Length; l++)
        {
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i % sides * Tau / sides;
                // The side away from the fat edge shows the dark muscle.
                float lean = Mathf.Clamp01(-Mathf.Cos(angle + 0.7f) * 1.6f);
                Color color = l == wall.Length - 1 ? wall[l].color : Color.Lerp(wall[l].color, DarkMeat, lean);
                s.Add(Rim(-angle, wall[l].scale, wall[l].y), Vector2.zero, color);
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            previous = row;
        }

        s.NextGroup();
        (float scale, float y)[] face = lod == 0
            ? new[] { (0.95f, 0f), (0.84f, 0.02f), (0.8f, 0.05f), (0.55f, 0.08f), (0.28f, 0.09f) }
            : lod == 1 ? new[] { (0.95f, 0f), (0.82f, 0.04f), (0.45f, 0.08f) } : new[] { (1f, 0f), (0.8f, 0.05f) };
        int fatRows = lod == 0 ? 2 : 1;
        previous = -1;
        for (int l = 0; l < face.Length; l++)
        {
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i % sides * Tau / sides;
                Vector3 p = Rim(-angle, face[l].scale, thickness + face[l].y);
                s.Add(p, Vector2.zero, l < fatRows ? Fat : Muscle(p));
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            previous = row;
        }
        var centre = new Vector3(0f, thickness + 0.09f, 0f);
        s.Fan(previous, sides + 1, s.Add(centre, Vector2.zero, Muscle(centre)));

        float top = thickness + 0.075f;
        RoundBone(s, new Vector3(-0.48f, top, -0.22f), Vector3.up, Vector3.right, 0.27f, lod);
        if (lod == 2) return;
        Ribbon(s, 0.075f, Fat, new Vector3(-0.42f, top, 0.06f), new Vector3(-0.3f, top + 0.03f, 0.36f), new Vector3(0.05f, top + 0.02f, 0.6f));
        Ribbon(s, 0.085f, Fat, new Vector3(-0.22f, top, -0.3f), new Vector3(0.25f, top + 0.04f, -0.27f), new Vector3(0.82f, top, -0.12f));
        if (lod == 1) return;
        Ribbon(s, 0.045f, Fat, new Vector3(0.05f, top + 0.03f, 0.02f), new Vector3(0.35f, top + 0.04f, 0.18f), new Vector3(0.72f, top + 0.01f, 0.2f));
        Ribbon(s, 0.045f, Fat, new Vector3(0f, top + 0.03f, 0.25f), new Vector3(0.28f, top + 0.03f, 0.42f), new Vector3(0.52f, top, 0.45f));
        Ribbon(s, 0.045f, Fat, new Vector3(0f, top + 0.02f, -0.48f), new Vector3(0.25f, top + 0.02f, -0.5f), new Vector3(0.5f, top, -0.42f));
    }

    private static Color Muscle(Vector3 p)
    {
        bool dark = p.z < -0.25f || p.x < -0.55f;
        return Color.Lerp(dark ? DarkMeat : RedMeat, PinkMeat, Mathf.Clamp01(0.25f + 0.45f * Mathf.Sin(p.x * 7f + p.z * 11f)) * (dark ? 0.35f : 0.7f));
    }

    // A leg: the cut end shows fat, muscle and bone, the other end is a bare shank with a joint.
    private static void Haunch(Surface s, int lod)
    {
        int sides = MeatSides[lod];
        (float x, float y, float radius)[] body = lod == 0
            ? new[] { (-1f, 0.6f, 0.62f), (-0.75f, 0.62f, 0.74f), (-0.3f, 0.6f, 0.76f), (0.15f, 0.52f, 0.6f), (0.5f, 0.45f, 0.36f), (0.72f, 0.42f, 0.2f) }
            : lod == 1 ? new[] { (-1f, 0.6f, 0.65f), (-0.5f, 0.62f, 0.78f), (0.15f, 0.52f, 0.6f), (0.72f, 0.42f, 0.2f) }
            : new[] { (-1f, 0.6f, 0.68f), (-0.3f, 0.6f, 0.78f), (0.72f, 0.42f, 0.2f) };

        int previous = -1, cut = 0;
        for (int l = 0; l < body.Length; l++)
        {
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i % sides * Tau / sides;
                float radius = body[l].radius * (1f + 0.06f * Wave(angle, body[l].x * 2f, 3));
                var p = new Vector3(body[l].x, body[l].y + Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius * 0.85f);
                float fat = Mathf.Clamp01(Mathf.Cos(angle - 0.5f) * 1.8f - 0.7f) * Mathf.Clamp01(0.9f - body[l].x);
                Color flesh = Color.Lerp(DarkMeat, RedMeat, Mathf.Clamp01(0.55f + 0.6f * Mathf.Cos(angle)));
                s.Add(p, Vector2.zero, Color.Lerp(flesh, Fat, l == 0 ? 0.9f : fat * 0.45f));
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            else cut = row;
            previous = row;
        }

        s.NextGroup();
        float[] scales = lod == 0 ? new[] { 1f, 0.86f, 0.8f, 0.4f } : new[] { 1f, 0.82f };
        previous = -1;
        for (int l = 0; l < scales.Length; l++)
        {
            int row = s.Vertices.Count;
            var middle = new Vector3(-1f, 0.6f, 0f);
            for (int i = 0; i <= sides; i++)
            {
                Vector3 p = middle + (s.Vertices[cut + sides - i] - middle) * scales[l] + Vector3.left * (0.1f * (1f - scales[l]));
                s.Add(p, Vector2.zero, l < scales.Length / 2 ? Fat : Color.Lerp(RedMeat, PinkMeat, 0.5f + 0.5f * Mathf.Sin(i * 2.1f + l)));
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            previous = row;
        }
        s.Fan(previous, sides + 1, s.Add(new Vector3(-1.09f, 0.6f, 0f), Vector2.zero, RedMeat));
        RoundBone(s, new Vector3(-1.08f, 0.62f, 0.04f), Vector3.left, Vector3.forward, 0.2f, lod);

        int bone = LimbSides[lod] + 1;
        Limb(s, new[] { new Vector3(0.6f, 0.43f, 0f), new Vector3(1.3f, 0.36f, 0f) }, new[] { 0.13f, 0.11f }, bone, Bone, Bone, false);
        Knob(s, new Vector3(1.38f, 0.37f, 0.11f), 0.17f, lod);
        Knob(s, new Vector3(1.38f, 0.33f, -0.11f), 0.16f, lod);
    }

    // A side of ribs: an arch that stands on both ends, meat over the back and bare bones down the other flank.
    private static void Ribs(Surface s, int lod)
    {
        int ribs = lod == 2 ? 3 : 5;
        int steps = lod == 0 ? 5 : lod == 1 ? 3 : 2;
        int across = lod == 0 ? 12 : lod == 1 ? 8 : 4;
        const float half = 1.05f, foot = 1.2f, plateEnd = 0.3f, arch = 1.05f;

        Vector3 Arc(float angle, float lift) =>
            new(0f, Mathf.Cos(angle) * (arch + lift) - Mathf.Cos(foot) * arch - 0.05f, Mathf.Sin(angle) * (arch + lift));

        for (int face = 0; face < 2; face++)
        {
            bool inner = face == 1;
            int previous = -1;
            for (int k = 0; k <= steps; k++)
            {
                float t = (float)k / steps;
                int row = s.Vertices.Count;
                for (int i = 0; i <= across; i++)
                {
                    float x = Mathf.Lerp(-half, half, (float)(inner ? i : across - i) / across);
                    float between = 0.5f - 0.5f * Mathf.Cos((x / half * 0.5f + 0.5f) * (ribs - 1) * Tau);
                    float end = plateEnd + 0.16f * Wave(x * 2f, 0f, 4);
                    Vector3 p = Arc(Mathf.Lerp(-foot, end, t), inner ? -0.24f : 0.09f - 0.07f * between) + Vector3.right * x;
                    Color color = inner ? DarkMeat : Color.Lerp(Color.Lerp(RedMeat, DarkMeat, between * 0.8f), Fat, Mathf.Clamp01(0.75f - t * 1.6f));
                    s.Add(p, Vector2.zero, color);
                }
                if (previous >= 0) s.Strip(previous, row, across + 1);
                previous = row;
            }
            s.NextGroup();
        }

        PlateEdge(s, (steps + 1) * (across + 1), steps, across);

        int joints = lod == 0 ? 5 : lod == 1 ? 3 : 2;
        for (int r = 0; r < ribs; r++)
        {
            float x = Mathf.Lerp(-half, half, (float)r / (ribs - 1)) * 0.88f;
            float reach = foot - 0.06f + 0.08f * Mathf.Sin(r * 2.3f);
            var path = new Vector3[joints + 1];
            var radius = new float[joints + 1];
            for (int j = 0; j <= joints; j++)
            {
                float t = (float)j / joints;
                path[j] = Arc(Mathf.Lerp(-0.55f, reach, t), 0.02f) + Vector3.right * (x * (1f + 0.06f * t));
                radius[j] = Mathf.Lerp(0.12f, 0.085f, t);
            }
            Limb(s, path, radius, LimbSides[lod], Bone, Bone, false, true);
        }
    }

    // Closes the gap between the two faces of the rib plate: outer rows first, inner rows mirrored in X.
    private static void PlateEdge(Surface s, int inner, int steps, int across)
    {
        int width = across + 1;
        var loop = new List<int>();
        var pair = new List<int>();
        void Link(int k, int i)
        {
            loop.Add(k * width + i);
            pair.Add(inner + k * width + across - i);
        }
        for (int i = 0; i < across; i++) Link(0, i);
        for (int k = 0; k < steps; k++) Link(k, across);
        for (int i = across; i > 0; i--) Link(steps, i);
        for (int k = steps; k >= 0; k--) Link(k, 0);

        int outerRow = s.Vertices.Count;
        for (int i = 0; i < loop.Count; i++) s.Add(s.Vertices[loop[i]], Vector2.zero, DarkMeat);
        int innerRow = s.Vertices.Count;
        for (int i = 0; i < pair.Count; i++) s.Add(s.Vertices[pair[i]], Vector2.zero, RedMeat);
        s.Strip(innerRow, outerRow, loop.Count);
        s.NextGroup();
    }

    private static Color BarkTint(Species species, float light) =>
        species == Species.Birch ? new Color(0.80f * light, 0.79f * light, 0.76f * light, 1f) : new Color(0.86f * light, 0.74f * light, 0.66f * light, 1f);

    // How far the snapped wood stands out over the break plane; the hinge side held longest and left the longest splinters.
    private static float Break(float angle, float hinge, int seed, float scale)
    {
        float held = Mathf.Max(0f, Mathf.Cos(angle - hinge));
        float jag = Mathf.PerlinNoise(angle * 3.7f + seed * 13.1f, seed * 0.37f) - 0.45f;
        return scale * (held * held * 0.85f - 0.2f + jag * (0.7f + held));
    }

    private static void BreakFace(Surface s, Section section, int rim, int sides, float hinge, int seed, float scale, int lod)
    {
        s.NextGroup();
        float[] steps = lod == 0 ? new[] { 1f, 0.9f, 0.88f, 0.7f, 0.66f, 0.46f, 0.42f, 0.2f } : lod == 1 ? new[] { 1f, 0.88f, 0.5f } : new[] { 1f };
        // Rows of the rim run around the growth axis; a face that looks back along it is walked the other way.
        bool back = Vector3.Dot(Vector3.Cross(section.Right, section.Up), section.Axis) < 0f;
        int previous = -1;
        for (int l = 0; l < steps.Length; l++)
        {
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                int k = back ? sides - i : i;
                float angle = k % sides * Tau / sides;
                Vector3 edge = s.Vertices[rim + k];
                float level = Vector3.Dot(edge - section.Centre, section.Axis);
                Vector3 spoke = edge - section.Centre - section.Axis * level;
                float inner = level * steps[l] + scale * 0.16f * (1f - steps[l]) * Wave(angle * 2f, l * 1.7f, seed) - scale * 0.12f * (1f - steps[l]);
                Color wood = l == 0 ? lod == 2 ? Sapwood : BarkEdge : l % 2 == 1 ? Color.Lerp(Heartwood, Sapwood, steps[l] * 1.1f) : YearRing;
                s.Add(section.Centre + spoke * steps[l] + section.Axis * inner, Vector2.zero, wood);
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            previous = row;
        }
        s.Fan(previous, sides + 1, s.Add(section.Centre - section.Axis * (0.12f * scale), Vector2.zero, Heartwood));
        s.NextGroup();

        int splinters = lod == 0 ? 6 : lod == 1 ? 3 : 0;
        for (int i = 0; i < splinters; i++)
        {
            float angle = hinge + (i - (splinters - 1) * 0.5f) * (lod == 0 ? 0.38f : 0.6f);
            float length = scale * (0.3f + 0.6f * Mathf.PerlinNoise(i * 1.9f + 0.3f, seed * 0.71f));
            Splinter(s, section, angle, section.Radius * (i % 2 == 0 ? 0.78f : 0.58f), length, section.Radius * 0.21f);
        }
    }

    private static void Splinter(Surface s, Section section, float angle, float radius, float length, float width)
    {
        Vector3 foot = section.At(angle, radius, -0.1f);
        Vector3 outward = (section.Right * Mathf.Cos(angle) + section.Up * Mathf.Sin(angle)).normalized;
        Vector3 side = Vector3.Cross(section.Axis, outward);
        int row = s.Vertices.Count;
        s.Add(foot + outward * width, Vector2.zero, YearRing);
        s.Add(foot + side * width - outward * (width * 0.6f), Vector2.zero, YearRing);
        s.Add(foot - side * width - outward * (width * 0.6f), Vector2.zero, YearRing);
        s.Add(foot + outward * width, Vector2.zero, YearRing);
        s.Fan(row, 4, s.Add(foot + section.Axis * (length + 0.35f) + outward * (width * 0.4f), Vector2.zero, Sapwood));
        s.NextGroup();
    }

    // A bent cone along a path; broken shows pale wood at the end, closed ends in a flat cap of its own colour.
    private static void Limb(Surface s, Vector3[] path, float[] radius, int sides, Color from, Color to, bool broken, bool closed = false)
    {
        s.NextGroup();
        int previous = -1;
        for (int p = 0; p < path.Length; p++)
        {
            Vector3 axis = (path[Mathf.Min(p + 1, path.Length - 1)] - path[Mathf.Max(p - 1, 0)]).normalized;
            Vector3 right = Vector3.Cross(Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.forward, axis).normalized;
            var section = new Section { Centre = path[p], Axis = axis, Right = right, Up = Vector3.Cross(axis, right) };
            float t = (float)p / (path.Length - 1);
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
                s.Add(section.At(i % sides * Tau / sides, radius[p], 0f), new Vector2(-(float)i / sides, (path[p] - path[0]).magnitude * BarkRepeat), Color.Lerp(from, to, t));
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            previous = row;
            if (p < path.Length - 1 || !broken && !closed) continue;

            s.NextGroup();
            int cap = s.Vertices.Count;
            for (int i = 0; i <= sides; i++) s.Add(s.Vertices[row + i], Vector2.zero, broken ? Sapwood : to);
            s.Fan(cap, sides + 1, s.Add(path[p] + axis * (radius[p] * (broken ? 1.4f : 0.3f)), Vector2.zero, broken ? Heartwood : to));
        }
        s.NextGroup();
    }

    // A bracket fungus: half a disc, dark on top, with a pale growing edge.
    private static void Shelf(Surface s, Vector3 at, Vector3 outward, float size, Species species, int lod)
    {
        int steps = lod == 0 ? 6 : 3;
        Vector3 side = Vector3.Cross(Vector3.up, outward);
        Color crown = species == Species.Birch ? new Color(0.45f, 0.40f, 0.36f, 0f) : new Color(0.55f, 0.20f, 0.10f, 0f);
        Color band = species == Species.Birch ? new Color(0.62f, 0.55f, 0.47f, 0f) : new Color(0.90f, 0.50f, 0.18f, 0f);
        s.NextGroup();
        int inner = s.Vertices.Count;
        for (int i = 0; i <= steps; i++) s.Add(Arc(i, 0.55f, 0.2f), Vector2.zero, band);
        int edge = s.Vertices.Count;
        for (int i = 0; i <= steps; i++) s.Add(Arc(i, 1f, 0f), Vector2.zero, Fat);
        s.Strip(edge, inner, steps + 1);
        s.Fan(inner, steps + 1, s.Add(at + Vector3.up * (size * 0.42f), Vector2.zero, crown));
        s.NextGroup();
        int under = s.Vertices.Count;
        for (int i = 0; i <= steps; i++) s.Add(Arc(steps - i, 1f, 0f), Vector2.zero, Fat);
        s.Fan(under, steps + 1, s.Add(at + Vector3.down * (size * 0.3f), Vector2.zero, band));
        s.NextGroup();

        Vector3 Arc(int i, float scale, float lift)
        {
            float angle = Mathf.PI * i / steps;
            return at + (side * -Mathf.Cos(angle) + outward * Mathf.Sin(angle)) * (size * scale) + Vector3.up * (size * lift);
        }
    }

    // The sawn end of a bone: a raised pale ring with marrow inside.
    private static void RoundBone(Surface s, Vector3 at, Vector3 axis, Vector3 right, float radius, int lod)
    {
        s.NextGroup();
        int sides = lod == 0 ? 10 : lod == 1 ? 7 : 5;
        var section = new Section { Centre = at, Axis = axis, Right = right, Up = Vector3.Cross(axis, right) };
        int outer = Ring(1f, -0.06f, Bone), top = Ring(0.86f, 0.05f, Bone);
        s.Strip(outer, top, sides + 1);
        int inner = Ring(0.55f, 0.05f, Bone);
        s.Strip(top, inner, sides + 1);
        s.NextGroup();
        int marrow = Ring(0.55f, 0.05f, Marrow);
        s.Fan(marrow, sides + 1, s.Add(at + axis * 0.02f, Vector2.zero, Marrow));
        s.NextGroup();

        int Ring(float scale, float along, Color color)
        {
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++) s.Add(section.At(i % sides * Tau / sides, radius * scale, along), Vector2.zero, color);
            return row;
        }
    }

    private static void Knob(Surface s, Vector3 at, float radius, int lod)
    {
        s.NextGroup();
        int sides = lod == 0 ? 7 : lod == 1 ? 5 : 4;
        int rows = lod == 0 ? 4 : 2;
        int bottom = s.Add(at + Vector3.down * radius, Vector2.zero, Bone);
        int previous = -1;
        for (int r = 1; r <= rows; r++)
        {
            float pitch = Mathf.PI * r / (rows + 1) - Mathf.PI * 0.5f;
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = -(i % sides) * Tau / sides;
                s.Add(at + new Vector3(Mathf.Cos(angle) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Sin(angle) * Mathf.Cos(pitch)) * radius, Vector2.zero, Bone);
            }
            if (previous >= 0) s.Strip(previous, row, sides + 1);
            else for (int i = 0; i < sides; i++) s.Triangle(row + i + 1, row + i, bottom);
            previous = row;
        }
        s.Fan(previous, sides + 1, s.Add(at + Vector3.up * radius, Vector2.zero, Bone));
        s.NextGroup();
    }

    // A streak of fat lying on the cut: a bent strip that tapers at both ends.
    private static void Ribbon(Surface s, float width, Color color, Vector3 from, Vector3 over, Vector3 to)
    {
        const int steps = 4;
        s.NextGroup();
        int left = s.Vertices.Count;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                Vector3 at = Vector3.Lerp(Vector3.Lerp(from, over, t), Vector3.Lerp(over, to, t), t);
                Vector3 along = Vector3.Lerp(over - from, to - over, t);
                Vector3 side = Vector3.Cross(Vector3.up, along).normalized * (width * (0.25f + 0.75f * Mathf.Sin(Mathf.PI * t)));
                s.Add(at + Vector3.up * 0.035f + (pass == 0 ? side : -side), Vector2.zero, color);
            }
        s.Strip(left + steps + 1, left, steps + 1);
        s.NextGroup();
    }

    private static float Wave(float angle, float along, int seed) =>
        Mathf.Sin(angle * 2f + along * 1.3f + seed) * 0.6f + Mathf.Sin(angle * 5f - along * 2.1f + seed * 1.7f) * 0.4f;

    private static float Range(System.Random random, float from, float to) => from + (to - from) * (float)random.NextDouble();
}
