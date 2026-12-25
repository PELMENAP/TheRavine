using UnityEngine;
using Surface = RemainsMeshBuilder.Surface;

// The shape of the radio, out of what it is made of: a box of planks on a slab of rock, a cone of bark, a crystal, a coil of thread,
// two toadstools for a battery and a branch for a mast. The front looks along +Z. Plain data, one surface per level of detail.
public static class RadioMeshBuilder
{
    public const float Height = 2.45f;

    private const float Tau = Mathf.PI * 2f;
    private const float Roof = 1.02f;
    private const float Front = 0.29f;

    private static readonly int[] RoundSides = { 18, 11, 7 };
    private static readonly int[] ThinSides = { 7, 5, 3 };

    private static readonly Color Rock = new(0.47f, 0.47f, 0.46f, 0f);
    private static readonly Color RockDark = new(0.37f, 0.37f, 0.37f, 0f);
    private static readonly Color Plank = new(0.50f, 0.34f, 0.20f, 0f);
    private static readonly Color PlankLight = new(0.58f, 0.41f, 0.25f, 0f);
    private static readonly Color Post = new(0.30f, 0.21f, 0.14f, 0f);
    private static readonly Color Bark = new(0.36f, 0.28f, 0.21f, 0f);
    private static readonly Color Cone = new(0.74f, 0.62f, 0.43f, 0f);
    private static readonly Color ConeDark = new(0.20f, 0.14f, 0.10f, 0f);
    private static readonly Color Thread = new(0.86f, 0.80f, 0.64f, 0f);
    private static readonly Color Dial = new(0.93f, 0.80f, 0.45f, 0f);
    private static readonly Color Crystal = new(0.72f, 0.84f, 0.86f, 0f);
    private static readonly Color Cap = new(0.74f, 0.16f, 0.10f, 0f);
    private static readonly Color Stem = new(0.92f, 0.88f, 0.78f, 0f);

    public static Surface Build(int lod)
    {
        var s = new Surface();
        int round = RoundSides[lod], thin = ThinSides[lod];

        Box(s, new Vector3(0f, 0.07f, 0f), new Vector3(0.49f, 0.07f, 0.42f), 0f, RockDark);
        Box(s, new Vector3(0.02f, 0.18f, 0f), new Vector3(0.45f, 0.05f, 0.36f), 4f, Rock);

        // The box: three planks in front of one body, a post on every corner, a roof of bark.
        Box(s, new Vector3(0f, 0.60f, -0.02f), new Vector3(0.41f, 0.38f, 0.26f), 0f, Plank);
        for (int i = 0; lod < 2 && i < 3; i++)
            Box(s, new Vector3(0f, 0.355f + 0.245f * i, 0.23f), new Vector3(0.40f, 0.115f, 0.03f), 0f, i == 1 ? PlankLight : Plank);
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -0.41f : 0.41f, z = i < 2 ? -0.27f : 0.24f;
            Lathe(s, new Vector3(x, 0.20f, z), Vector3.up, thin, new[] { 0.055f, 0.045f, 0f }, new[] { 0f, 0.80f, 0.80f }, new[] { Post, Post, Post });
        }
        Box(s, new Vector3(0f, 0.99f, -0.01f), new Vector3(0.50f, 0.03f, 0.35f), 0f, Bark);

        // The cone sinks into the box, so its rim stands out.
        var speaker = new Vector3(-0.13f, 0.60f, Front - 0.04f);
        Lathe(s, speaker, Vector3.forward, round, new[] { 0.27f, 0.27f, 0.23f, 0.09f, 0.07f, 0f }, new[] { 0f, 0.05f, 0.05f, 0.012f, 0.03f, 0.04f },
            new[] { Post, Post, Cone, ConeDark, ConeDark, Bark });

        var dial = new Vector3(0.265f, 0.74f, Front - 0.03f);
        Lathe(s, dial, Vector3.forward, round, new[] { 0.10f, 0.10f, 0.08f, 0f }, new[] { 0f, 0.03f, 0.03f, 0.03f }, new[] { Post, Post, Dial, Dial });
        if (lod < 2)
        {
            Box(s, dial + new Vector3(0.012f, 0.02f, 0.034f), new Vector3(0.007f, 0.05f, 0.004f), 0f, ConeDark);
            for (int i = 0; i < 2; i++)
                Lathe(s, new Vector3(0.205f + 0.12f * i, 0.45f, Front - 0.03f), Vector3.forward, thin + 2, new[] { 0.045f, 0.038f, 0f }, new[] { 0f, 0.06f, 0.065f }, new[] { Post, Bark, Thread });
        }

        // On the roof: the coil, the crystal and the living battery.
        int turns = lod == 0 ? 7 : lod == 1 ? 4 : 1;
        for (int i = 0; i < turns; i++)
        {
            float width = 0.30f / turns;
            Lathe(s, new Vector3(-0.10f + width * i, Roof + 0.085f, 0.14f), Vector3.right, thin + 3,
                new[] { 0.06f, 0.08f, 0.08f, 0.06f }, new[] { 0f, width * 0.25f, width * 0.75f, width }, new[] { Bark, Thread, Thread, Bark });
        }
        Lathe(s, new Vector3(-0.15f, Roof + 0.085f, 0.14f), Vector3.right, thin, new[] { 0f, 0.045f, 0.045f, 0f }, new[] { 0f, 0f, 0.40f, 0.40f }, new[] { Post, Post, Post, Post });
        Lathe(s, new Vector3(-0.32f, Roof - 0.02f, 0.10f), new Vector3(-0.12f, 1f, 0.10f), 5, new[] { 0.07f, 0.085f, 0f }, new[] { 0f, 0.17f, 0.30f }, new[] { Rock, Crystal, Crystal });
        Toadstool(s, new Vector3(0.33f, Roof, -0.08f), 0.24f, 0.13f, round, thin, lod);
        Toadstool(s, new Vector3(0.17f, Roof, -0.20f), 0.16f, 0.09f, round, thin, lod);

        // The mast with its aerial of thread.
        var foot = new Vector3(-0.30f, Roof - 0.02f, -0.22f);
        var top = new Vector3(-0.24f, Height, -0.20f);
        Tube(s, foot, top, 0.045f, 0.022f, thin, Post);
        Vector3 left = Vector3.Lerp(foot, top, 0.86f) + new Vector3(-0.30f, 0.03f, 0f), right = left + new Vector3(0.66f, -0.05f, 0.04f);
        Tube(s, left, right, 0.022f, 0.016f, thin, Post);
        if (lod < 2)
        {
            var end = new Vector3(0.36f, Roof, 0.02f);
            Tube(s, left, top, 0.007f, 0.007f, 3, Thread);
            Tube(s, top, right, 0.007f, 0.007f, 3, Thread);
            Tube(s, right, end, 0.007f, 0.007f, 3, Thread);
            Tube(s, left, new Vector3(-0.32f, Roof + 0.24f, 0.13f), 0.007f, 0.007f, 3, Thread);
        }

        s.BuildNormals();
        return s;
    }

    private static void Toadstool(Surface s, Vector3 at, float height, float cap, int round, int thin, int lod)
    {
        Lathe(s, at, Vector3.up, thin, new[] { cap * 0.36f, cap * 0.26f }, new[] { 0f, height }, new[] { Stem, Stem });
        Lathe(s, at + Vector3.up * (height * 0.86f), Vector3.up, round, new[] { 0f, cap, cap * 0.92f, cap * 0.6f, 0f },
            new[] { cap * 0.12f, 0f, cap * 0.35f, cap * 0.7f, cap * 0.85f }, new[] { Stem, Stem, Cap, Cap, Cap }, 2);
        for (int i = 0; lod == 0 && i < 5; i++)
        {
            float angle = i * Tau / 5f + 0.4f;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 spot = at + Vector3.up * (height * 0.86f + cap * 0.55f) + outward * (cap * 0.76f);
            Lathe(s, spot - outward * 0.01f, (outward + Vector3.up).normalized, 5, new[] { cap * 0.13f, 0f }, new[] { 0.004f, 0.016f }, new[] { Stem, Stem });
        }
    }

    internal static void Tube(Surface s, Vector3 from, Vector3 to, float start, float end, int sides, Color color)
        => Lathe(s, from, to - from, sides, new[] { start, end, 0f }, new[] { 0f, (to - from).magnitude, (to - from).magnitude }, new[] { color, color, color });

    // A turned body: rings of the given radii at the given distances along the axis, each band smooth in itself and hard against the next.
    // Bands up to smoothFrom are hard, the ones after it share their normals.
    internal static void Lathe(Surface s, Vector3 at, Vector3 axis, int sides, float[] radii, float[] along, Color[] colors, int smoothFrom = int.MaxValue)
    {
        axis = axis.normalized;
        Vector3 right = Vector3.Cross(Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up, axis).normalized;
        Vector3 up = Vector3.Cross(axis, right);
        for (int band = 0; band + 1 < radii.Length; band++)
        {
            if (band <= smoothFrom) s.NextGroup();
            int low = Ring(band), high = Ring(band + 1);
            s.Strip(low, high, sides + 1);
        }
        s.NextGroup();

        int Ring(int r)
        {
            int row = s.Vertices.Count;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i % sides * Tau / sides;
                s.Add(at + axis * along[r] + (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radii[r], Vector2.zero, colors[r]);
            }
            return row;
        }
    }

    internal static void Box(Surface s, Vector3 centre, Vector3 half, float yaw, Color color)
        => Box(s, centre, half, Quaternion.Euler(0f, yaw, 0f), color);

    internal static void Box(Surface s, Vector3 centre, Vector3 half, Quaternion turn, Color color)
    {
        for (int axis = 0; axis < 3; axis++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 normal = Vector3.zero, a = Vector3.zero;
                normal[axis] = sign;
                a[(axis + 1) % 3] = 1f;
                Vector3 b = Vector3.Cross(normal, a);
                s.NextGroup();
                int first = s.Vertices.Count;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 corner = normal + a * (k % 2 == 0 ? -1f : 1f) + b * (k < 2 ? -1f : 1f);
                    s.Add(centre + turn * Vector3.Scale(corner, half), Vector2.zero, color);
                }
                s.Strip(first, first + 2, 2);
            }
        s.NextGroup();
    }
}
