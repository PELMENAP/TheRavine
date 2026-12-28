using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

// The ground around the nest as the colony knows it.
public sealed class ColonyBoardMap : VisualElement
{
    private const float Padding = 16f;
    private const float Mark = 5f;
    private const int GridCells = 4;

    // Painter2D cannot read USS variables: these mirror DesignTokens.uss.
    // --ravine-border-subtle
    private static readonly Color Grid = new(0.839f, 0.824f, 0.769f, 0.16f);
    // --ravine-ink-secondary
    private static readonly Color Nest = new(0.639f, 0.627f, 0.58f, 1f);
    // --ravine-signal-refusal
    private static readonly Color Task = new(0.816f, 0.573f, 0.361f, 1f);
    // --ravine-zone-craft
    private static readonly Color Site = new(0.384f, 0.6f, 0.639f, 1f);
    // --ravine-stat-energy
    private static readonly Color Food = new(0.749f, 0.69f, 0.322f, 1f);
    // --ravine-stat-vitality
    private static readonly Color Danger = new(0.651f, 0.267f, 0.267f, 1f);
    // --ravine-reticle-active
    private static readonly Color Self = new(0.949f, 0.929f, 0.878f, 1f);

    private readonly Label _scale;
    private ColonyBoardPacket _packet;
    private float2 _forward;
    private float2 _right;
    private float _extent = 1f;

    public ColonyBoardMap()
    {
        AddToClassList("board-map");
        _scale = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
        _scale.AddToClassList("board-map__scale");
        Add(_scale);
        generateVisualContent += Draw;
    }

    public void Show(ColonyBoardPacket packet, float2 forward, float2 right)
    {
        _packet = packet;
        _forward = forward;
        _right = right;
        if (packet != null) _extent = ColonyBoardView.Extent(packet);
        _scale.text = packet != null ? Mathf.RoundToInt(_extent * 2f) + Loc.Get("colony.m_wide") : string.Empty;
        MarkDirtyRepaint();
    }

    private void Draw(MeshGenerationContext context)
    {
        Rect area = contentRect;
        float half = Mathf.Min(area.width, area.height) * 0.5f - Padding;
        if (half <= 0f) return;

        var painter = context.painter2D;
        painter.lineWidth = 1f;
        painter.strokeColor = Grid;
        for (int i = 0; i <= GridCells; i++)
        {
            float at = -half + 2f * half * i / GridCells;
            Line(painter, area.center + new Vector2(at, -half), area.center + new Vector2(at, half));
            Line(painter, area.center + new Vector2(-half, at), area.center + new Vector2(half, at));
        }
        if (_packet == null) return;

        painter.strokeColor = Nest;
        Ring(painter, area.center, half * _packet.Radius / _extent);

        painter.lineWidth = 2f;
        foreach (BoardPoi poi in _packet.Pois)
        {
            Vector2 at = Point(poi.Position, area, half);
            if (poi.Energy > 0f)
            {
                painter.strokeColor = Food;
                Ring(painter, at, Mark);
            }
            if (!(poi.Danger > 0f)) continue;
            painter.strokeColor = Danger;
            Line(painter, at + new Vector2(-Mark, -Mark), at + new Vector2(Mark, Mark));
            Line(painter, at + new Vector2(-Mark, Mark), at + new Vector2(Mark, -Mark));
        }

        painter.strokeColor = Site;
        foreach (BoardSite site in _packet.Sites)
        {
            Vector2 at = Point(site.Position, area, half);
            Shape(painter, at + new Vector2(-Mark, -Mark), at + new Vector2(Mark, -Mark), at + new Vector2(Mark, Mark), at + new Vector2(-Mark, Mark));
        }

        painter.strokeColor = Task;
        foreach (BoardTask task in _packet.Tasks)
        {
            Vector2 at = Point(task.Position, area, half);
            float r = Mark * 1.4f;
            Shape(painter, at + new Vector2(0f, -r), at + new Vector2(r, 0f), at + new Vector2(0f, r), at + new Vector2(-r, 0f));
        }

        painter.strokeColor = Self;
        Vector2 self = Point(_packet.Self, area, half);
        Shape(painter, self + new Vector2(0f, -Mark * 1.6f), self + new Vector2(Mark, Mark), self + new Vector2(0f, Mark * 0.4f), self + new Vector2(-Mark, Mark));
    }

    private Vector2 Point(float2 position, Rect area, float half)
    {
        float2 p = ColonyBoardView.Project(position, _packet.Nest, _forward, _right, _extent) * half;
        return area.center + new Vector2(p.x, p.y);
    }

    private static void Ring(Painter2D painter, Vector2 centre, float radius)
    {
        painter.BeginPath();
        painter.Arc(centre, radius, 0f, 360f);
        painter.ClosePath();
        painter.Stroke();
    }

    private static void Shape(Painter2D painter, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        painter.BeginPath();
        painter.MoveTo(a);
        painter.LineTo(b);
        painter.LineTo(c);
        painter.LineTo(d);
        painter.ClosePath();
        painter.Stroke();
    }

    private static void Line(Painter2D painter, Vector2 from, Vector2 to)
    {
        painter.BeginPath();
        painter.MoveTo(from);
        painter.LineTo(to);
        painter.Stroke();
    }
}
