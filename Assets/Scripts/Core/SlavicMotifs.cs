using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;

// Procedural Slavic obereg graphics:
// - Repeating Point-filtered cross-stitch bands symbolize the cycle of seasons (cached GPU textures, zero per-frame cost).
// - Standalone Painter2D sacred emblems and zone runes carry singular meaning (repainted only when marked dirty).
// Colors mirror Assets/Resources/UI/DesignTokens.uss because Painter2D cannot read USS variables directly.
public static class SlavicMotifs
{
    public enum RuneKind
    {
        Sun,
        Seed,
        Loom,
        Hearth,
        Eye,
        WorldTree
    }

    private static System.Func<float> seasonProvider;

    // Signed warmth, -1 at midwinter and +1 at midsummer. Only sampled when drawing.
    public static void SetSeasonProvider(System.Func<float> provider) => seasonProvider = provider;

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
        public static readonly Color BorderFrame = new(0.839f, 0.824f, 0.769f, 0.38f);
        // --ravine-border-subtle
        public static readonly Color BorderSubtle = new(0.839f, 0.824f, 0.769f, 0.16f);

        // --ravine-zone-craft and --ravine-stat-thermal
        private static readonly Color Winter = new Color32(98, 153, 163, 255);
        private static readonly Color Summer = new Color32(209, 122, 66, 255);

        // Bare crimson is for borders. Lift it for fine details on dark surfaces.
        public static Color EntropyAccent(float entropy) => Color.Lerp(Gold, Color.Lerp(Crimson, Bone, 0.48f), entropy);

        public static Color CurrentAccent()
        {
            float warmth = seasonProvider?.Invoke() ?? 0f;
            return Color.Lerp(EntropyAccent(WorldEntropy.Current), warmth < 0f ? Winter : Summer, Mathf.Abs(warmth) * 0.18f);
        }
    }

    private const int HorizontalWidth = 32;
    private const int HorizontalHeight = 9;
    private const int VerticalWidth = 17;
    private const int VerticalHeight = 32;

    // 0 clear, 1 bone, 2 crimson, 3 deep crimson, 4 obsidian backing, 5 ochre gold.
    private static readonly string[] HorizontalRows =
    {
        "22222222222222222222222222222222",
        "44444441144444444444444224444444",
        "44444412214444444444442112444444",
        "44144121121441444414421331244144",
        "41211215512112144121213553121214",
        "44144121121441444414421331244144",
        "44444412214444444444442112444444",
        "44444441144444444444444224444444",
        "22222222222222222222222222222222"
    };

    private static readonly string[] VerticalRows =
    {
        "24144444144444142",
        "24144441214444142",
        "24144244244244142",
        "24144421212444142",
        "24144442324444142",
        "24141123532114142",
        "24144442324444142",
        "24144421212444142",
        "24144244244244142",
        "24144441214444142",
        "24144444144444142",
        "24144444444444142",
        "24141444244414142",
        "24144142524144142",
        "24141444244414142",
        "24144444444444142",
        "24144444144444142",
        "24144441214444142",
        "24144412321444142",
        "24144121112144142",
        "24141213231214142",
        "24142132523124142",
        "24141213231214142",
        "24144121112144142",
        "24144412321444142",
        "24144441214444142",
        "24144444144444142",
        "24144444444444142",
        "24144144244144142",
        "24144414541444142",
        "24144144244144142",
        "24144444444444142"
    };

    private static Texture2D _horizontalBand;
    private static Texture2D _verticalBand;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        seasonProvider = null;
        if (_horizontalBand != null) Object.DestroyImmediate(_horizontalBand);
        if (_verticalBand != null) Object.DestroyImmediate(_verticalBand);
        _horizontalBand = null;
        _verticalBand = null;
    }

    public static Texture2D HorizontalBand
    {
        get
        {
            if (_horizontalBand == null)
                _horizontalBand = Bake("SlavicBandH", HorizontalRows, HorizontalWidth, HorizontalHeight);
            return _horizontalBand;
        }
    }

    public static Texture2D VerticalBand
    {
        get
        {
            if (_verticalBand == null)
                _verticalBand = Bake("SlavicBandV", VerticalRows, VerticalWidth, VerticalHeight);
            return _verticalBand;
        }
    }

    private static Texture2D Bake(string name, string[] rows, int width, int height)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Repeat,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            string row = rows[height - 1 - y];
            int offset = y * width;
            for (int x = 0; x < width; x++)
                pixels[offset + x] = Decode(row[x]);
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    private static Color32 Decode(char code) => code switch
    {
        '1' => Palette.Bone,
        '2' => Palette.Crimson,
        '3' => Palette.CrimsonDeep,
        '4' => Palette.Obsidian,
        '5' => Palette.Gold,
        _ => new Color32(0, 0, 0, 0)
    };

    // Tile the point-filtered texture directly. Each stitch spans whole screen pixels,
    // including under a scaled inventory frame. Clip the last repeat instead of stretching it.
    public static void DrawBand(MeshGenerationContext context, Texture2D texture, bool horizontal, int scale)
    {
        var element = context.visualElement;
        Rect bounds = element.worldBound;
        if (!(bounds.width > 0f && bounds.height > 0f)) return;
        float panelPixel = RuntimePanelUtils.ScreenToPanel(element.panel, Vector2.right).x
            - RuntimePanelUtils.ScreenToPanel(element.panel, Vector2.zero).x;
        if (!(panelPixel > 0f)) return;
        float pixel = panelPixel / element.worldTransform.m00;
        float stitch = Mathf.Max(1, Mathf.RoundToInt(scale / pixel));
        float span = Mathf.Round((horizontal ? bounds.width : bounds.height) / panelPixel);
        if (!(span > 0f)) return;
        float tile = (horizontal ? texture.width : texture.height) * stitch;
        float across = (horizontal ? texture.height : texture.width) * stitch;
        Vector2 start = bounds.position / panelPixel;
        if (horizontal) start.y += (bounds.height / panelPixel - across) * 0.5f;
        else start.x += (bounds.width / panelPixel - across) * 0.5f;
        Vector2 origin = (new Vector2(Mathf.Round(start.x), Mathf.Round(start.y)) * panelPixel - bounds.position) / element.worldTransform.m00;

        int count = Mathf.CeilToInt(span / tile);
        var mesh = context.Allocate(count * 4, count * 6, texture);
        for (int i = 0; i < count; i++)
        {
            float offset = tile * i;
            float length = Mathf.Min(tile, span - offset);
            float x = origin.x + (horizontal ? offset * pixel : 0f);
            float y = origin.y + (horizontal ? 0f : offset * pixel);
            float right = x + (horizontal ? length : across) * pixel;
            float bottom = y + (horizontal ? across : length) * pixel;
            float u = horizontal ? length / tile : 1f;
            float v = horizontal ? 0f : 1f - length / tile;
            mesh.SetNextVertex(StitchVertex(x, y, 0f, 1f));
            mesh.SetNextVertex(StitchVertex(right, y, u, 1f));
            mesh.SetNextVertex(StitchVertex(right, bottom, u, v));
            mesh.SetNextVertex(StitchVertex(x, bottom, 0f, v));
            int first = i * 4;
            mesh.SetNextIndex((ushort)first);
            mesh.SetNextIndex((ushort)(first + 1));
            mesh.SetNextIndex((ushort)(first + 2));
            mesh.SetNextIndex((ushort)(first + 2));
            mesh.SetNextIndex((ushort)(first + 3));
            mesh.SetNextIndex((ushort)first);
        }
    }

    private static Vertex StitchVertex(float x, float y, float u, float v) => new()
    {
        position = new Vector3(x, y, Vertex.nearZ),
        uv = new Vector2(u, v),
        tint = Color.white
    };

    // Monumental entrance emblem combining the 8-point Alatyr star and the 8-spoke solar Wheel of the Year.
    public static void DrawOberegSeal(MeshGenerationContext context, Rect rect, Color primary, Color accent, float angleRad = 0f)
    {
        if (rect.width <= 4f || rect.height <= 4f) return;
        var pen = context.painter2D;
        Vector2 c = rect.center;
        float r = Mathf.Min(rect.width, rect.height) * 0.46f;

        // Keep the spokes legible against the live sky.
        pen.fillColor = Palette.Obsidian;
        pen.BeginPath();
        pen.Arc(c, r * 1.06f, 0f, 360f);
        pen.Fill();

        Color faint = primary;
        faint.a *= 0.24f;

        // Outer protective ring & stepped solstice ticks.
        pen.lineWidth = 1.5f;
        pen.strokeColor = faint;
        Circle(pen, c, r);
        Circle(pen, c, r * 0.88f);

        for (int i = 0; i < 16; i++)
        {
            float a = angleRad + i * Mathf.PI * 0.125f;
            float inner = (i & 1) == 0 ? r * 0.80f : r * 0.88f;
            float outer = (i & 1) == 0 ? r * 1.02f : r * 0.96f;
            pen.strokeColor = (i & 1) == 0 ? accent : faint;
            pen.lineWidth = (i & 1) == 0 ? 1.5f : 1f;
            Line(pen, Polar(c, inner, a), Polar(c, outer, a));
        }

        // Solar wheel spokes (Kolovrat / Wheel of the Year).
        pen.strokeColor = primary;
        pen.lineWidth = 1.5f;
        for (int i = 0; i < 8; i++)
        {
            float a = angleRad + i * Mathf.PI * 0.25f;
            Line(pen, Polar(c, r * 0.40f, a), Polar(c, r * 0.86f, a));
        }

        // Central 8-point Alatyr star (two overlapping squares at 45 degrees).
        DrawAlatyr(pen, c, r * 0.56f, primary, accent);
    }

    public static void DrawAlatyr(Painter2D pen, Vector2 center, float radius, Color primary, Color accent)
    {
        float outer = radius;
        float inner = radius * 0.42f;

        // Deep protective diamond backing.
        pen.fillColor = Palette.Obsidian;
        pen.BeginPath();
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * 0.25f - Mathf.PI * 0.5f;
            Vector2 p = Polar(center, (i & 1) == 0 ? outer : outer * 0.72f, a);
            if (i == 0) pen.MoveTo(p);
            else pen.LineTo(p);
        }
        pen.ClosePath();
        pen.Fill();

        // Cardinal star polygon (crimson accent).
        pen.fillColor = accent;
        pen.BeginPath();
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * 0.25f - Mathf.PI * 0.5f;
            Vector2 p = Polar(center, (i & 1) == 0 ? outer : inner, a);
            if (i == 0) pen.MoveTo(p);
            else pen.LineTo(p);
        }
        pen.ClosePath();
        pen.Fill();

        // Diagonal star outline (bone primary).
        pen.strokeColor = primary;
        pen.lineWidth = 1.5f;
        pen.BeginPath();
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * 0.25f - Mathf.PI * 0.375f;
            Vector2 p = Polar(center, (i & 1) == 0 ? outer * 0.88f : inner * 0.85f, a);
            if (i == 0) pen.MoveTo(p);
            else pen.LineTo(p);
        }
        pen.ClosePath();
        pen.Stroke();

        // Sacred inner cross-diamond seed.
        float seed = radius * 0.20f;
        pen.fillColor = primary;
        Diamond(pen, center, seed, true);
        pen.strokeColor = Palette.Obsidian;
        pen.lineWidth = 1.25f;
        Line(pen, center + new Vector2(-seed * 0.65f, 0f), center + new Vector2(seed * 0.65f, 0f));
        Line(pen, center + new Vector2(0f, -seed * 0.65f), center + new Vector2(0f, seed * 0.65f));
    }

    // Standalone sacred geometric glyphs for section headers and individual markers.
    public static void DrawRune(MeshGenerationContext context, Rect rect, RuneKind kind, Color color)
    {
        if (rect.width <= 2f || rect.height <= 2f) return;
        var pen = context.painter2D;
        Vector2 c = rect.center;
        float r = Mathf.Min(rect.width, rect.height) * 0.42f;
        pen.strokeColor = color;
        pen.fillColor = color;
        pen.lineWidth = 1.35f;

        switch (kind)
        {
            case RuneKind.Sun:
                Diamond(pen, c, r, false);
                Diamond(pen, c, r * 0.30f, true);
                Line(pen, c + new Vector2(-r * 1.1f, 0f), c + new Vector2(-r * 0.62f, 0f));
                Line(pen, c + new Vector2(r * 0.62f, 0f), c + new Vector2(r * 1.1f, 0f));
                break;

            case RuneKind.Seed:
                Diamond(pen, c, r * 0.9f, false);
                Line(pen, c + new Vector2(0f, -r), c + new Vector2(0f, r));
                Diamond(pen, c + new Vector2(0f, -r * 0.1f), r * 0.22f, true);
                break;

            case RuneKind.Loom:
                // Interlocking diamond and diagonal loom rays.
                Diamond(pen, c + new Vector2(-r * 0.32f, 0f), r * 0.56f, false);
                Diamond(pen, c + new Vector2(r * 0.32f, 0f), r * 0.56f, false);
                break;

            case RuneKind.Hearth:
                pen.BeginPath();
                pen.MoveTo(c + new Vector2(-r * 0.7f, r * 0.7f));
                pen.LineTo(c + new Vector2(-r * 0.7f, -r * 0.2f));
                pen.LineTo(c + new Vector2(0f, -r * 0.85f));
                pen.LineTo(c + new Vector2(r * 0.7f, -r * 0.2f));
                pen.LineTo(c + new Vector2(r * 0.7f, r * 0.7f));
                pen.ClosePath();
                pen.Stroke();
                Line(pen, c + new Vector2(0f, -r * 0.2f), c + new Vector2(0f, r * 0.45f));
                break;

            case RuneKind.Eye:
                pen.BeginPath();
                pen.MoveTo(c + new Vector2(-r, 0f));
                pen.LineTo(c + new Vector2(0f, -r * 0.62f));
                pen.LineTo(c + new Vector2(r, 0f));
                pen.LineTo(c + new Vector2(0f, r * 0.62f));
                pen.ClosePath();
                pen.Stroke();
                Line(pen, c + new Vector2(0f, -r), c + new Vector2(0f, r));
                Diamond(pen, c, r * 0.24f, true);
                break;

            case RuneKind.WorldTree:
                Line(pen, c + new Vector2(0f, -r), c + new Vector2(0f, r));
                Line(pen, c + new Vector2(0f, -r * 0.45f), c + new Vector2(-r * 0.65f, -r * 0.9f));
                Line(pen, c + new Vector2(0f, -r * 0.45f), c + new Vector2(r * 0.65f, -r * 0.9f));
                Line(pen, c + new Vector2(0f, r * 0.05f), c + new Vector2(-r * 0.7f, -r * 0.35f));
                Line(pen, c + new Vector2(0f, r * 0.05f), c + new Vector2(r * 0.7f, -r * 0.35f));
                Line(pen, c + new Vector2(0f, r * 0.55f), c + new Vector2(-r * 0.6f, r * 0.95f));
                Line(pen, c + new Vector2(0f, r * 0.55f), c + new Vector2(r * 0.6f, r * 0.95f));
                break;
        }
    }

    private static Vector2 Polar(Vector2 center, float radius, float angle)
        => center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;

    private static void Line(Painter2D pen, Vector2 a, Vector2 b)
    {
        pen.BeginPath();
        pen.MoveTo(a);
        pen.LineTo(b);
        pen.Stroke();
    }

    private static void Circle(Painter2D pen, Vector2 center, float radius)
    {
        pen.BeginPath();
        pen.Arc(center, radius, 0f, 360f);
        pen.Stroke();
    }

    private static void Diamond(Painter2D pen, Vector2 center, float r, bool fill)
    {
        pen.BeginPath();
        pen.MoveTo(center + new Vector2(0f, -r));
        pen.LineTo(center + new Vector2(r, 0f));
        pen.LineTo(center + new Vector2(0f, r));
        pen.LineTo(center + new Vector2(-r, 0f));
        pen.ClosePath();
        if (fill) pen.Fill();
        else pen.Stroke();
    }
}
