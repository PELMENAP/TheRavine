using UnityEngine;
using static RadioMeshBuilder;
using Surface = RemainsMeshBuilder.Surface;

// The shape of the slot machine, out of what it is made of: a slab of rock, a box of planks, three rows of small windows of resin
// and a branch for a lever. The front looks along +Z, the lever is at the right hand of who stands before it. Plain data, one surface per level of detail.
public static class SlotMachineMeshBuilder
{
    private const float Roof = 1.04f;
    private const float Front = 0.29f;
    private const float WindowsX = 0.145f;
    private const float WindowsY = 0.15f;

    private static readonly int[] DropSides = { 9, 5, 4 };
    private static readonly int[] ThinSides = { 7, 5, 3 };

    private static readonly Color Rock = new(0.47f, 0.47f, 0.46f, 0f);
    private static readonly Color RockDark = new(0.37f, 0.37f, 0.37f, 0f);
    private static readonly Color Plank = new(0.50f, 0.34f, 0.20f, 0f);
    private static readonly Color PlankLight = new(0.58f, 0.41f, 0.25f, 0f);
    private static readonly Color Post = new(0.30f, 0.21f, 0.14f, 0f);
    private static readonly Color Hollow = new(0.13f, 0.09f, 0.07f, 0f);
    private static readonly Color CutWood = new(0.80f, 0.64f, 0.42f, 0f);
    private static readonly Color[] Resin =
    {
        new(0.93f, 0.62f, 0.16f, 0f), new(0.76f, 0.36f, 0.08f, 0f), new(0.97f, 0.80f, 0.38f, 0f), new(0.55f, 0.21f, 0.07f, 0f),
    };
    // The colour of each drop, row by row from the top.
    private static readonly int[] Fallen = { 0, 1, 2, 3, 0, 2, 0, 0, 1, 2, 1, 3, 2, 0, 1 };

    public static Surface Build(int lod)
    {
        var s = new Surface();
        int thin = ThinSides[lod];

        Box(s, new Vector3(0f, 0.07f, 0f), new Vector3(0.49f, 0.07f, 0.44f), 0f, RockDark);
        Box(s, new Vector3(-0.01f, 0.185f, 0f), new Vector3(0.45f, 0.045f, 0.38f), -3f, Rock);

        // The box: planks around one body, a post on every corner, a roof of two boards.
        Box(s, new Vector3(0f, 0.62f, -0.02f), new Vector3(0.40f, 0.40f, 0.27f), 0f, Plank);
        for (int i = 0; lod < 2 && i < 4; i++)
        {
            float y = 0.325f + 0.196f * i;
            Color color = i % 2 == 0 ? Plank : PlankLight;
            Box(s, new Vector3(0f, y, -0.02f), new Vector3(0.415f, 0.092f, 0.24f), 0f, color);
            Box(s, new Vector3(0f, y, -0.27f), new Vector3(0.39f, 0.092f, 0.03f), 0f, color);
        }
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -0.41f : 0.41f, z = i < 2 ? -0.28f : 0.25f;
            Lathe(s, new Vector3(x, 0.21f, z), Vector3.up, thin, new[] { 0.055f, 0.047f, 0f }, new[] { 0f, 0.81f, 0.81f }, new[] { Post, Post, Post });
        }
        Box(s, new Vector3(0f, Roof, 0.14f), new Vector3(0.465f, 0.028f, 0.215f), 0f, Post);
        Box(s, new Vector3(0f, Roof, -0.19f), new Vector3(0.46f, 0.022f, 0.16f), 1.5f, Post);

        Windows(s, lod);
        Crest(s, lod);

        // Under the windows: a slit between two chips of wood for the coin and a tray of rock for what comes back.
        if (lod < 2)
        {
            Box(s, new Vector3(-0.27f, 0.455f, Front - 0.015f), new Vector3(0.055f, 0.035f, 0.02f), 0f, CutWood);
            Box(s, new Vector3(-0.27f, 0.455f, Front), new Vector3(0.036f, 0.008f, 0.008f), 0f, Hollow);
            Box(s, new Vector3(0.08f, 0.40f, Front - 0.02f), new Vector3(0.17f, 0.065f, 0.02f), 0f, Hollow);
            Box(s, new Vector3(0.08f, 0.345f, Front + 0.10f), new Vector3(0.21f, 0.022f, 0.02f), 0f, Rock);
            for (int side = -1; side <= 1; side += 2)
                Box(s, new Vector3(0.08f + 0.19f * side, 0.345f, Front + 0.04f), new Vector3(0.02f, 0.022f, 0.06f), 0f, Rock);
        }
        Box(s, new Vector3(0.08f, 0.31f, Front + 0.04f), new Vector3(0.21f, 0.018f, 0.08f), 0f, RockDark);

        Lever(s, lod);
        s.BuildNormals();
        return s;
    }

    // Five drops in each of three rows behind a lattice of twigs; from afar one bright strip for a row.
    private static void Windows(Surface s, int lod)
    {
        const float middle = 0.76f;
        Box(s, new Vector3(0f, middle, Front - 0.03f), new Vector3(0.375f, 0.24f, 0.03f), 0f, Hollow);
        for (int row = 0; row < 3; row++)
        {
            float y = middle + WindowsY * (1 - row);
            if (lod == 2)
            {
                Box(s, new Vector3(0f, y, Front), new Vector3(0.345f, 0.05f, 0.012f), 0f, Resin[row % 2]);
                continue;
            }
            for (int reel = 0; reel < 5; reel++)
            {
                Color color = Resin[Fallen[row * 5 + reel]];
                Lathe(s, new Vector3(WindowsX * (reel - 2), y, Front - 0.002f), Vector3.forward, DropSides[lod],
                    new[] { 0.058f, 0.052f, 0.032f, 0f }, new[] { 0f, 0.014f, 0.027f, 0.032f }, new[] { color, color, color, color }, 0);
            }
        }
        if (lod == 2) return;

        const float bar = 0.0105f;
        for (int i = 0; i < 4; i++)
        {
            float y = middle + WindowsY * (1.5f - i);
            Box(s, new Vector3(0f, y, Front + 0.012f), new Vector3(0.385f, i % 3 == 0 ? 0.02f : bar, 0.018f), 0f, Post);
        }
        for (int i = 0; i < 6; i++)
            Box(s, new Vector3(WindowsX * (i - 2.5f), middle, Front + 0.008f), new Vector3(i % 5 == 0 ? 0.02f : bar, 0.235f, 0.016f), 0f, Post);
    }

    // Three boards on the roof, the middle one the tallest, with a drop larger than the others.
    private static void Crest(Surface s, int lod)
    {
        for (int i = -1; i <= 1; i++)
        {
            float half = i == 0 ? 0.19f : 0.115f;
            Box(s, new Vector3(0.235f * i, Roof + 0.02f + half, 0.20f), new Vector3(i == 0 ? 0.135f : 0.10f, half, 0.028f), 0f, i == 0 ? PlankLight : Plank);
        }
        Box(s, new Vector3(0f, Roof + 0.085f, 0.235f), new Vector3(0.32f, 0.02f, 0.015f), 0f, Post);
        Lathe(s, new Vector3(0f, Roof + 0.26f, 0.222f), Vector3.forward, DropSides[lod] + 3, new[] { 0.095f, 0.095f, 0.078f }, new[] { 0f, 0.022f, 0.022f },
            new[] { Post, Post, Post });
        Lathe(s, new Vector3(0f, Roof + 0.26f, 0.238f), Vector3.forward, DropSides[lod] + 3, new[] { 0.08f, 0.068f, 0.04f, 0f }, new[] { 0f, 0.022f, 0.04f, 0.047f },
            new[] { Resin[0], Resin[0], Resin[2], Resin[2] }, 0);
    }

    private static void Lever(Surface s, int lod)
    {
        int thin = ThinSides[lod];
        var pivot = new Vector3(-0.40f, 0.60f, 0.02f);
        Lathe(s, pivot, Vector3.left, thin + 3, new[] { 0.10f, 0.09f, 0f }, new[] { 0f, 0.05f, 0.05f }, new[] { Post, CutWood, CutWood });
        Lathe(s, pivot, Vector3.left, thin, new[] { 0.036f, 0.032f, 0f }, new[] { 0f, 0.155f, 0.155f }, new[] { Post, Post, CutWood });

        Vector3 foot = pivot + new Vector3(-0.115f, -0.07f, -0.01f), bend = pivot + new Vector3(-0.125f, 0.32f, 0.07f), top = pivot + new Vector3(-0.115f, 0.68f, 0.09f);
        Tube(s, foot, bend, 0.034f, 0.028f, thin, Post);
        Tube(s, bend - (top - bend) * 0.03f, top, 0.029f, 0.021f, thin, Post);
        if (lod == 0) Tube(s, bend, bend + new Vector3(-0.015f, 0.10f, 0.09f), 0.017f, 0.012f, 5, Post);
        Lathe(s, top - Vector3.up * 0.03f, Vector3.up, DropSides[lod], new[] { 0f, 0.045f, 0.065f, 0.052f, 0f }, new[] { 0f, 0.012f, 0.055f, 0.10f, 0.13f },
            new[] { Resin[1], Resin[1], Resin[0], Resin[0], Resin[2] }, 0);
    }
}
