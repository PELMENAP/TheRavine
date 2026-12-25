using UnityEngine;
using Surface = RemainsMeshBuilder.Surface;

// The shapes of the trade hub. The market cross: bound trunks on a low round of slabs, a small roof, a mast with a wooden coin seen from afar
// and ropes with rags to the four corners. The terminal: a slate in a plank case with a curve of prices, a desk of pebbles and scales on the roof.
// The fronts look along +Z. Plain data, one surface per level of detail.
public static class TradeHubMeshBuilder
{
    public const int PillarLevels = 6;
    public const float CrossHeight = 11.2f;

    private const float Tau = Mathf.PI * 2f;
    // Half the way between opposite pegs, inside the corner walls of the preset.
    private const float Peg = 5.7f;

    private static readonly int[] RoundSides = { 18, 11, 7 };
    private static readonly int[] ThinSides = { 7, 5, 3 };

    private static readonly Color Rock = new(0.47f, 0.47f, 0.46f, 0f);
    private static readonly Color RockDark = new(0.37f, 0.37f, 0.37f, 0f);
    private static readonly Color Pebble = new(0.66f, 0.65f, 0.61f, 0f);
    private static readonly Color Plank = new(0.50f, 0.34f, 0.20f, 0f);
    private static readonly Color PlankLight = new(0.58f, 0.41f, 0.25f, 0f);
    private static readonly Color Post = new(0.30f, 0.21f, 0.14f, 0f);
    private static readonly Color Trunk = new(0.40f, 0.29f, 0.19f, 0f);
    private static readonly Color Cut = new(0.76f, 0.60f, 0.38f, 0f);
    private static readonly Color Bark = new(0.36f, 0.28f, 0.21f, 0f);
    private static readonly Color BarkLight = new(0.44f, 0.35f, 0.26f, 0f);
    private static readonly Color Thread = new(0.86f, 0.80f, 0.64f, 0f);
    private static readonly Color Resin = new(0.93f, 0.66f, 0.22f, 0f);
    private static readonly Color Slate = new(0.13f, 0.16f, 0.18f, 0f);
    private static readonly Color Chalk = new(0.86f, 0.88f, 0.84f, 0f);
    private static readonly Color Crystal = new(0.72f, 0.84f, 0.86f, 0f);
    private static readonly Color Red = new(0.66f, 0.17f, 0.12f, 0f);
    private static readonly Color[] Rags = { Red, Thread, Resin };
    private static readonly float[] Bars = { 0.09f, 0.15f, 0.12f, 0.21f, 0.17f, 0.27f };

    public static Surface Cross(int lod)
    {
        var s = new Surface();
        int round = RoundSides[lod], thin = ThinSides[lod];

        // The round of slabs goes into the ground, so no edge of it hangs in the air.
        Disc(s, 0.6f, 1.95f, 0.10f, 9, RockDark);
        Disc(s, 0.2f, 1.45f, 0.24f, 8, Rock);

        // Four trunks bound into one pillar.
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -0.36f : 0.36f, z = i < 2 ? -0.36f : 0.36f;
            float top = 5.35f + 0.16f * (i * 3 % 4);
            RadioMeshBuilder.Lathe(s, new Vector3(x, 0.1f, z), Vector3.up, thin + 2, new[] { 0.42f, 0.36f, 0.31f, 0f }, new[] { 0f, 0.7f, top, top },
                new[] { Post, Trunk, Trunk, Cut });
        }
        for (int i = 0; i < (lod < 2 ? 4 : 2); i++)
            RadioMeshBuilder.Lathe(s, new Vector3(0f, 1.05f + 1.15f * i, 0f), Vector3.up, round, new[] { 0.74f, 0.88f, 0.88f, 0.74f },
                new[] { 0f, 0.04f, 0.17f, 0.21f }, new[] { Bark, Thread, Thread, Bark });

        // The roof is small: it marks the place and hides nothing that stands before it.
        const float eaves = 4.75f;
        for (int i = 0; i < 8 && lod < 2; i++)
        {
            float angle = (i + 0.5f) * Tau / 8f;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            RadioMeshBuilder.Tube(s, outward * 0.62f + Vector3.up * 3.75f, outward * 1.85f + Vector3.up * (eaves + 0.08f), 0.07f, 0.055f, thin, Post);
        }
        Tier(s, eaves, 2.25f, 1.45f, 0.62f, Bark);
        Tier(s, eaves + 0.50f, 1.62f, 0.85f, 0.60f, BarkLight);
        Tier(s, eaves + 0.98f, 1.00f, 0.16f, 0.72f, Bark);

        // The mast and the coin on it.
        var mast = new Vector3(0f, eaves + 1.2f, 0f);
        var tip = new Vector3(0f, CrossHeight, 0f);
        RadioMeshBuilder.Tube(s, mast, tip, 0.12f, 0.06f, thin + 1, Post);
        var coin = new Vector3(0f, CrossHeight - 1.05f, -0.09f);
        RadioMeshBuilder.Lathe(s, coin, Vector3.forward, round, new[] { 0f, 0.78f, 0.78f, 0.64f, 0.62f, 0f }, new[] { 0f, 0f, 0.18f, 0.18f, 0.14f, 0.14f },
            new[] { Plank, Plank, PlankLight, PlankLight, Resin, Resin });
        RadioMeshBuilder.Box(s, coin + new Vector3(0f, 0f, 0.15f), new Vector3(0.20f, 0.20f, 0.04f), Quaternion.Euler(0f, 0f, 45f), Post);
        RadioMeshBuilder.Box(s, coin, new Vector3(0.20f, 0.20f, 0.03f), Quaternion.Euler(0f, 0f, 45f), Post);

        // Ropes to the corners, rags on them.
        var knot = new Vector3(0f, eaves + 2.6f, 0f);
        for (int i = 0; i < 4; i++)
        {
            var peg = new Vector3(i % 2 == 0 ? -Peg : Peg, 0f, i < 2 ? -Peg : Peg);
            RadioMeshBuilder.Tube(s, peg + new Vector3(0f, -0.5f, 0f), peg * 1.02f + new Vector3(0f, 0.75f, 0f), 0.10f, 0.07f, thin, Post);
            Rope(s, knot, peg * 1.015f + new Vector3(0f, 0.62f, 0f), lod, i);
        }

        // Signs on two arms: what is to be had here.
        if (lod < 2)
            for (int side = -1; side <= 1; side += 2)
            {
                RadioMeshBuilder.Tube(s, new Vector3(0.4f * side, 3.35f, 0.62f), new Vector3(1.75f * side, 3.45f, 0.62f), 0.05f, 0.04f, thin, Post);
                foreach (float x in new[] { 0.95f, 1.55f })
                    RadioMeshBuilder.Tube(s, new Vector3(x * side, 3.42f, 0.62f), new Vector3(x * side, 3.08f, 0.62f), 0.012f, 0.012f, 3, Thread);
                RadioMeshBuilder.Box(s, new Vector3(1.25f * side, 2.86f, 0.62f), new Vector3(0.42f, 0.23f, 0.035f), 0f, side < 0 ? Plank : PlankLight);
                RadioMeshBuilder.Lathe(s, new Vector3(1.25f * side, 2.86f, 0.65f), Vector3.forward, side < 0 ? 4 : round, new[] { 0.14f, 0.14f, 0f },
                    new[] { 0f, 0.03f, 0.03f }, new[] { Post, side < 0 ? Red : Resin, side < 0 ? Red : Resin });
            }

        s.BuildNormals();
        return s;
    }

    public static Surface Terminal(int lod)
    {
        var s = new Surface();
        int round = RoundSides[lod], thin = ThinSides[lod];

        RadioMeshBuilder.Box(s, new Vector3(0f, 0.04f, 0f), new Vector3(0.49f, 0.10f, 0.46f), 0f, RockDark);
        RadioMeshBuilder.Box(s, new Vector3(-0.02f, 0.18f, -0.02f), new Vector3(0.45f, 0.05f, 0.40f), -3f, Rock);

        // The case: a chest below, a desk that leans to the reader, the slate above.
        RadioMeshBuilder.Box(s, new Vector3(0f, 0.55f, -0.08f), new Vector3(0.40f, 0.33f, 0.27f), 0f, Plank);
        for (int i = 0; lod < 2 && i < 3; i++)
            RadioMeshBuilder.Box(s, new Vector3(0f, 0.34f + 0.21f * i, 0.195f), new Vector3(0.39f, 0.095f, 0.02f), 0f, i == 1 ? PlankLight : Plank);
        Quaternion lean = Quaternion.Euler(24f, 0f, 0f);
        var desk = new Vector3(0f, 0.94f, 0.16f);
        RadioMeshBuilder.Box(s, desk, new Vector3(0.44f, 0.035f, 0.24f), lean, PlankLight);
        for (int i = 0; lod < 2 && i < 12; i++)
        {
            Vector3 at = desk + lean * new Vector3(-0.27f + 0.18f * (i % 4), 0.03f, -0.13f + 0.13f * (i / 4));
            RadioMeshBuilder.Lathe(s, at, lean * Vector3.up, thin, new[] { 0.058f, 0.048f, 0f }, new[] { 0f, 0.035f, 0.05f },
                i == 11 ? new[] { Red, Red, Red } : i == 8 ? new[] { Resin, Resin, Resin } : new[] { Pebble, Pebble, Pebble });
        }

        Quaternion back = Quaternion.Euler(-8f, 0f, 0f);
        var slate = new Vector3(0f, 1.42f, -0.10f);
        RadioMeshBuilder.Box(s, slate, new Vector3(0.45f, 0.44f, 0.09f), back, Post);
        RadioMeshBuilder.Box(s, slate + back * new Vector3(0f, 0f, 0.085f), new Vector3(0.38f, 0.36f, 0.012f), back, Slate);
        const float face = 0.10f;
        for (int i = 0; i < Bars.Length; i++)
        {
            // Read from the front, +X is on the left.
            float x = 0.29f - 0.116f * i;
            RadioMeshBuilder.Box(s, slate + back * new Vector3(x, -0.29f + Bars[i] * 0.5f, face), new Vector3(0.036f, Bars[i] * 0.5f, 0.006f), back, Resin);
            if (i == 0 || lod == 2) continue;
            RadioMeshBuilder.Tube(s, slate + back * new Vector3(x + 0.116f, Bars[i - 1] * 1.1f - 0.06f, face), slate + back * new Vector3(x, Bars[i] * 1.1f - 0.06f, face),
                0.010f, 0.010f, 3, Chalk);
        }
        for (int i = 0; lod < 2 && i < 4; i++)
        {
            float x = i % 2 == 0 ? -0.41f : 0.41f, y = i < 2 ? -0.40f : 0.40f;
            RadioMeshBuilder.Lathe(s, slate + back * new Vector3(x, y, 0.08f), back * Vector3.forward, thin, new[] { 0.035f, 0.028f, 0f }, new[] { 0f, 0.02f, 0.03f }, new[] { Pebble, Pebble, Pebble });
        }
        RadioMeshBuilder.Box(s, new Vector3(0f, 1.90f, -0.14f), new Vector3(0.52f, 0.03f, 0.27f), Quaternion.Euler(6f, 0f, 0f), Bark);

        // The scales on the roof: goods on one pan, coins on the other.
        var foot = new Vector3(0f, 1.90f, -0.16f);
        Vector3 top = foot + Vector3.up * 0.62f;
        RadioMeshBuilder.Tube(s, foot, top, 0.035f, 0.025f, thin, Post);
        var tilt = new Vector3(0.36f, -0.05f, 0f);
        RadioMeshBuilder.Tube(s, top - tilt, top + tilt, 0.02f, 0.02f, thin, Post);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 end = top + tilt * side, pan = end + Vector3.down * 0.34f;
            RadioMeshBuilder.Lathe(s, pan, Vector3.up, round, new[] { 0f, 0.09f, 0.14f, 0.12f, 0f }, new[] { 0f, 0f, 0.05f, 0.05f, 0.02f }, new[] { Bark, Bark, PlankLight, Bark, Bark });
            for (int i = 0; lod < 2 && i < 3; i++)
            {
                float angle = i * Tau / 3f + 0.5f;
                RadioMeshBuilder.Tube(s, end, pan + new Vector3(Mathf.Cos(angle) * 0.13f, 0.05f, Mathf.Sin(angle) * 0.13f), 0.006f, 0.006f, 3, Thread);
            }
            if (side < 0)
                RadioMeshBuilder.Lathe(s, pan + Vector3.up * 0.02f, new Vector3(0.1f, 1f, 0.05f), 5, new[] { 0.05f, 0.06f, 0f }, new[] { 0f, 0.09f, 0.17f }, new[] { Rock, Crystal, Crystal });
            else
                for (int i = 0; i < 3; i++)
                    RadioMeshBuilder.Lathe(s, pan + new Vector3(0.012f * (i - 1), 0.02f + 0.028f * i, 0.008f * i), Vector3.up, thin + 2, new[] { 0.06f, 0.06f, 0f }, new[] { 0f, 0.024f, 0.024f }, new[] { Resin, Resin, Resin });
        }

        s.BuildNormals();
        return s;
    }

    private static void Disc(Surface s, float depth, float radius, float top, int sides, Color color)
        => RadioMeshBuilder.Lathe(s, new Vector3(0f, -depth, 0f), Vector3.up, sides, new[] { radius, radius * 0.97f, 0f }, new[] { 0f, depth + top, depth + top },
            new[] { color, color, color });

    // One ring of the roof: the underside, the rim and the slope.
    private static void Tier(Surface s, float y, float low, float high, float rise, Color color)
        => RadioMeshBuilder.Lathe(s, new Vector3(0f, y, 0f), Vector3.up, 8, new[] { high * 0.5f, low, low, high, 0f }, new[] { 0.16f, 0f, 0.09f, rise, rise },
            new[] { Post, Post, color, color, color });

    private static void Rope(Surface s, Vector3 from, Vector3 to, int lod, int number)
    {
        int parts = lod == 0 ? 8 : lod == 1 ? 5 : 2;
        Vector3 last = from;
        for (int i = 1; i <= parts; i++)
        {
            Vector3 next = Sag(from, to, (float)i / parts);
            RadioMeshBuilder.Tube(s, last, next, 0.022f, 0.022f, 3, Thread);
            last = next;
        }
        int rags = lod == 0 ? 7 : lod == 1 ? 5 : 3;
        for (int i = 0; i < rags; i++)
        {
            float at = 0.12f + 0.72f * i / (rags - 1);
            Vector3 a = Sag(from, to, at), b = Sag(from, to, at + 0.055f);
            Rag(s, a, b, 0.5f + 0.1f * ((i + number) % 3), Rags[(i + number) % Rags.Length]);
        }
    }

    private static Vector3 Sag(Vector3 from, Vector3 to, float t) => Vector3.Lerp(from, to, t) + Vector3.down * (2.4f * t * (1f - t));

    // A rag is seen from both sides, so it has two of them.
    private static void Rag(Surface s, Vector3 a, Vector3 b, float length, Color color)
    {
        Vector3 end = (a + b) * 0.5f + Vector3.down * length;
        s.NextGroup();
        s.Triangle(s.Add(a, Vector2.zero, color), s.Add(b, Vector2.zero, color), s.Add(end, Vector2.zero, color));
        s.NextGroup();
        s.Triangle(s.Add(b, Vector2.zero, color), s.Add(a, Vector2.zero, color), s.Add(end, Vector2.zero, color));
        s.NextGroup();
    }
}
