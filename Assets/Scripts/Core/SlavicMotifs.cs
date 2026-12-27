using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;

// Procedural Slavic obereg graphics:
// - Repeating Point-filtered cross-stitch bands symbolize the cycle of seasons (one cached atlas).
// - Standalone Painter2D sacred emblems and zone runes carry singular meaning (repainted only when marked dirty).
// Colors mirror Assets/Resources/UI/DesignTokens.uss because Painter2D cannot read USS variables directly.
public static class SlavicMotifs
{
    public enum RuneKind
    {
        Shield,
        Seed,
        Loom,
        Bag,
        Eye,
        WorldTree
    }

    private static System.Func<float> warmthProvider;
    private static System.Func<int> seasonProvider;

    public static void SetSeasonProvider(System.Func<float> warmth, System.Func<int> season = null)
    {
        warmthProvider = warmth;
        seasonProvider = season;
    }

    // Only the simulation knows the onset of winter and the thaw for this world.
    public static int SeasonIndex(float phase, bool winter)
    {
        if (winter) return 3;
        if (phase < 0.125f || phase >= 0.75f) return 0;
        return phase < 0.375f ? 1 : 2;
    }

    public static int CurrentSeason => seasonProvider?.Invoke() ?? -1;

    public static class Palette
    {
        // --ravine-surface-canvas
        public static readonly Color Obsidian = new(0.063f, 0.067f, 0.059f, 0.96f);
        // --ravine-amulet-bone
        public static readonly Color Bone = new(0.922f, 0.898f, 0.839f, 1f);
        // --ravine-amulet-crimson
        public static readonly Color Crimson = new(0.678f, 0.196f, 0.196f, 1f);
        // --ravine-amulet-crimson-deep
        public static readonly Color CrimsonDeep = new(0.431f, 0.118f, 0.118f, 1f);
        // --ravine-amulet-gold
        public static readonly Color Gold = new(0.800f, 0.651f, 0.365f, 1f);
        // --ravine-border-frame
        public static readonly Color BorderFrame = new(0.922f, 0.898f, 0.839f, 0.38f);
        // --ravine-border-subtle
        public static readonly Color BorderSubtle = new(0.922f, 0.898f, 0.839f, 0.16f);

        // --ravine-zone-craft and --ravine-stat-thermal
        private static readonly Color Winter = new Color32(128, 180, 182, 255);
        private static readonly Color Summer = new Color32(209, 122, 66, 255);

        // Bare crimson is for borders. Lift it for fine details on dark surfaces.
        public static Color EntropyAccent(float entropy) => Color.Lerp(Gold, Color.Lerp(Crimson, Bone, 0.48f), entropy);

        public static Color CurrentAccent()
        {
            float warmth = warmthProvider?.Invoke() ?? 0f;
            return Color.Lerp(EntropyAccent(WorldEntropy.Current), warmth < 0f ? Winter : Summer, Mathf.Abs(warmth) * 0.18f);
        }
    }

    // One tile per quarter of the year. White stitches are tinted at draw time.
    // Spring shoots, a summer rosette, a ripe ear and a winter crystal.
    private const int Side = 13;
    private static readonly string[] Stitches =
    {
        "......#......", ".....#.#.....", "......#......", "##....#....##",
        ".###..#..###.", "..###.#.###..", "...#######...", "......#......",
        "..##..#..##..", "....#####....", ".....###.....", "......#......", ".....#.#.....",

        "......#......", "..#..###..#..", ".###..#..###.", "..##.###.##..",
        "....##.##....", ".#.##...##.#.", "####..#..####", ".#.##...##.#.",
        "....##.##....", "..##.###.##..", ".###..#..###.", "..#..###..#..", "......#......",

        "......#......", ".....###.....", "..#..###..#..", "..##..#..##..",
        "...##.#.##...", ".#..#####..#.", ".##...#...##.", "..###.#.###..",
        "....#####....", "......#......", "...#..#..#...", "....#####....", "......#......",

        "......#......", "..#.#.#.#.#..", ".##..###..##.", "...#..#..#...",
        ".#..#.#.#..#.", "..#..#.#..#..", "#####...#####", "..#..#.#..#..",
        ".#..#.#.#..#.", "...#..#..#...", ".##..###..##.", "..#.#.#.#.#..", "......#......"
    };

    private static Texture2D atlas;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        SetSeasonProvider(null);
        if (atlas != null) Object.DestroyImmediate(atlas);
        atlas = null;
    }

    private static Texture2D Atlas()
    {
        if (atlas != null) return atlas;
        atlas = new Texture2D(4 * Side, Side, TextureFormat.RGBA32, false)
        {
            name = "Season stitches", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[atlas.width * Side];
        for (int tile = 0; tile < 4; tile++)
            for (int y = 0; y < Side; y++)
                for (int x = 0; x < Side; x++)
                    if (Stitches[tile * Side + y][x] == '#')
                        pixels[(Side - 1 - y) * atlas.width + tile * Side + x] = Color.white;
        atlas.SetPixels32(pixels);
        atlas.Apply(false, true);
        return atlas;
    }

    public static void DrawYear(MeshGenerationContext context) => Weave(context, false);
    public static void DrawRibbon(MeshGenerationContext context) => Weave(context, true);

    private static void Weave(MeshGenerationContext context, bool vertical)
    {
        var element = context.visualElement;
        Rect bounds = element.worldBound;
        if (!(bounds.width > 0f && bounds.height > 0f)) return;
        float panelPixel = RuntimePanelUtils.ScreenToPanel(element.panel, Vector2.right).x
            - RuntimePanelUtils.ScreenToPanel(element.panel, Vector2.zero).x;
        if (!(panelPixel > 0f)) return;
        float pixel = panelPixel / element.worldTransform.m00;
        float span = (vertical ? bounds.height : bounds.width) / panelPixel;
        int count = vertical ? 8 : 4;
        int step = Mathf.FloorToInt(span / count);
        if (step < Side) return;
        float across = (vertical ? bounds.width : bounds.height) / panelPixel;
        int maximum = Mathf.FloorToInt(Mathf.Min(across, step - 2) / Side);
        if (maximum < 1) return;
        int stitch = Mathf.Clamp(Mathf.RoundToInt((vertical ? 2f : 1.4f) / pixel), 1, maximum);
        float size = stitch * Side;
        Vector2 center = bounds.center / panelPixel;
        int current = vertical ? -1 : CurrentSeason;
        var mesh = context.Allocate(4 * count, 6 * count, Atlas());
        for (int i = 0; i < count; i++)
        {
            int tile = i % 4;
            float offset = (i - (count - 1) * 0.5f) * step;
            float x = Mathf.Round(center.x + (vertical ? 0 : offset) - size * 0.5f);
            float y = Mathf.Round(center.y + (vertical ? offset : 0) - size * 0.5f);
            Vector2 start = (new Vector2(x, y) - bounds.position / panelPixel) * pixel;
            float right = start.x + size * pixel, bottom = start.y + size * pixel;
            Color tint = current < 0 ? (tile == 1 || tile == 2 ? Palette.Crimson : Palette.Bone)
                : current == tile ? Palette.CurrentAccent() : Palette.BorderFrame;
            float u = tile * 0.25f;
            mesh.SetNextVertex(StitchVertex(start.x, start.y, u, 1f, tint));
            mesh.SetNextVertex(StitchVertex(right, start.y, u + 0.25f, 1f, tint));
            mesh.SetNextVertex(StitchVertex(right, bottom, u + 0.25f, 0f, tint));
            mesh.SetNextVertex(StitchVertex(start.x, bottom, u, 0f, tint));
            int first = i * 4;
            mesh.SetNextIndex((ushort)first);
            mesh.SetNextIndex((ushort)(first + 1));
            mesh.SetNextIndex((ushort)(first + 2));
            mesh.SetNextIndex((ushort)(first + 2));
            mesh.SetNextIndex((ushort)(first + 3));
            mesh.SetNextIndex((ushort)first);
        }
    }

    private static Vertex StitchVertex(float x, float y, float u, float v, Color tint) => new()
    {
        position = new Vector3(x, y, Vertex.nearZ), uv = new Vector2(u, v), tint = tint
    };

    // Each zone has its own silhouette even without colour. Work in a 24-point square.
    public static void DrawRune(MeshGenerationContext context, Rect rect, RuneKind kind, Color color)
    {
        float unit = Mathf.Min(rect.width, rect.height) / 24f;
        if (!(unit > 0f)) return;
        var pen = context.painter2D;
        pen.strokeColor = pen.fillColor = color;
        pen.lineWidth = Mathf.Max(1f, 1.65f * unit);
        Vector2 At(float x, float y) => rect.center + new Vector2(x, y) * unit;
        void Start(float x, float y) { pen.BeginPath(); pen.MoveTo(At(x, y)); }
        void To(float x, float y) => pen.LineTo(At(x, y));
        void Seed(float x, float y, float r)
        {
            Start(x, y - r); To(x + r, y); To(x, y + r); To(x - r, y);
            pen.ClosePath();
            pen.Fill();
        }

        switch (kind)
        {
            case RuneKind.Shield:
                Start(0, -10); To(8, -6); To(7, 3); To(0, 10); To(-7, 3); To(-8, -6);
                pen.ClosePath(); pen.Stroke();
                Seed(0, -1, 4);
                break;
            case RuneKind.Seed:
                Start(0, 10); To(0, -3); pen.Stroke();
                Seed(0, -7, 3);
                for (int d = -1; d <= 1; d += 2)
                {
                    Start(0, 5);
                    pen.BezierCurveTo(At(0, -1), At(6 * d, -3), At(10 * d, -4));
                    pen.BezierCurveTo(At(9 * d, 1), At(7 * d, 5), At(0, 5));
                    pen.Fill();
                }
                break;
            case RuneKind.Loom:
                for (int d = -1; d <= 1; d += 2)
                {
                    Start(9 * d, 0); To(3 * d, -6); To(-3 * d, 0); To(3 * d, 6);
                    pen.ClosePath(); pen.Stroke();
                }
                Seed(0, -9, 2); Seed(0, 9, 2);
                break;
            case RuneKind.Bag:
                Start(-4, -6); To(-3, -9); To(3, -9); To(4, -6); pen.Stroke();
                Start(-8, -6); To(8, -6); To(8, 8); To(-8, 8); pen.ClosePath(); pen.Stroke();
                Start(-8, -3); To(0, 2); To(8, -3); pen.Stroke();
                Seed(0, 2, 3);
                break;
            case RuneKind.Eye:
                Start(-10, 0); To(-4, -5); To(4, -5); To(10, 0); To(4, 5); To(-4, 5);
                pen.ClosePath(); pen.Stroke();
                Seed(0, 0, 3); Seed(0, -9, 2); Seed(0, 9, 2);
                break;
            case RuneKind.WorldTree:
                Start(0, -6); To(0, 9); pen.Stroke();
                Seed(0, -8, 3);
                for (int y = -5; y <= 1; y += 6)
                {
                    Start(-8, y); To(0, y + 6); To(8, y); pen.Stroke();
                }
                Start(-5, 10); To(0, 6); To(5, 10); pen.Stroke();
                break;
        }
    }
}
