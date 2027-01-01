using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class SkillGraphCanvas : VisualElement
{
    // Hides the numbers around the nodes.
    public const string ClassPlain = "skill-canvas--plain";

    private readonly List<SkillNodeElement> _nodes = new();
    private readonly Func<int, Vector2> _toScreen;
    private SkillGraphSnapshot _snapshot;
    private Vector2 _pan, _center;
    private float _scale = 1f;
    private readonly SkillGraphSelection _selection = new();
    private float _zoom = 1f;
    private Vector2 _downPosition;
    private bool _dragging;
    private bool _moved;

    public event Action<int> NodeClicked;
    public event Action<int> NodeContextClicked;
    public event Action<int> NodeHovered;
    public event Action<int> NodeUnhovered;
    public event Action<int, int, SkillEdgeKind> EdgeClicked;
    public event Action BackgroundPressed;

    public float Zoom => _zoom;
    public Vector2 Pan => _pan;
    public int NodeCount => _nodes.Count;

    public SkillGraphCanvas()
    {
        AddToClassList("skill-canvas");
        style.flexGrow = 1f;
        pickingMode = PickingMode.Position;
        _toScreen = SlotToScreen;

        generateVisualContent += OnGenerate;
        RegisterCallback<GeometryChangedEvent>(_ => FitBounds());
        RegisterCallback<PointerDownEvent>(OnPointerDown);
        RegisterCallback<PointerMoveEvent>(OnPointerMove);
        RegisterCallback<PointerUpEvent>(OnPointerUp);
        RegisterCallback<WheelEvent>(OnWheel);
    }

    public void Bind(SkillGraphSnapshot snapshot, SkillAtlas atlas = null)
    {
        _snapshot = snapshot;
        while (_nodes.Count < snapshot.VertexCount) _nodes.Add(CreateNode());
        for (int i = 0; i < _nodes.Count; i++)
        {
            bool used = i < snapshot.VertexCount;
            _nodes[i].style.display = used ? DisplayStyle.Flex : DisplayStyle.None;
            if (used) _nodes[i].Set(snapshot, i, atlas != null ? SkillGraphText.DisplayName(atlas.SkillAt(snapshot.Skill[i]).Name) : string.Empty, atlas);
        }
        _selection.Prune(snapshot);
        ApplyNodeHighlights();
        FitBounds();
    }

    public void Highlight(int skill)
    {
        _selection.Select(skill);
        ApplyNodeHighlights();
    }

    public void SetHovered(int skill)
    {
        if (_selection.Hover(skill)) ApplyNodeHighlights();
    }

    public void ClearHovered(int skill)
    {
        if (_selection.Unhover(skill)) ApplyNodeHighlights();
    }

    private void ApplyNodeHighlights()
    {
        int selected = _selection.Selected;
        int hovered = _selection.Hovered;
        for (int i = 0; i < _nodes.Count; i++)
        {
            int nodeSkill = _nodes[i].Skill;
            _nodes[i].EnableInClassList("skill-node--focused", selected >= 0 && nodeSkill == selected);
            _nodes[i].EnableInClassList("skill-node--hovered", hovered >= 0 && nodeSkill == hovered && nodeSkill != selected);
        }
        MarkDirtyRepaint();
    }

    private void FitBounds()
    {
        _scale = SkillGraphGeometry.Fit(_snapshot, contentRect.size, out _center);
        LayoutNodes();
    }

    public void ResetView()
    {
        _pan = Vector2.zero;
        _zoom = 1f;
        LayoutNodes();
    }

    public Vector2 UnitToLocal(Vector2 unit)
    {
        Rect rect = contentRect;
        if (!(rect.width > 0f && rect.height > 0f)) return unit;
        return rect.center + _pan + (unit - _center) * (_scale * _zoom);
    }

    private SkillNodeElement CreateNode()
    {
        var node = new SkillNodeElement();
        node.Clicked += skill => NodeClicked?.Invoke(skill);
        node.ContextClicked += skill => NodeContextClicked?.Invoke(skill);
        node.Hovered += skill => NodeHovered?.Invoke(skill);
        node.Unhovered += skill => NodeUnhovered?.Invoke(skill);
        Add(node);
        return node;
    }

    public Vector2 SlotPosition(int slot) => UnitToLocal(_snapshot.Position[slot]);

    private Vector2 SlotToScreen(int slot) => UnitToLocal(_snapshot.Position[slot]);

    private void LayoutNodes()
    {
        if (_snapshot != null)
            for (int i = 0; i < _snapshot.VertexCount && i < _nodes.Count; i++) _nodes[i].PlaceAt(SlotToScreen(i));
        MarkDirtyRepaint();
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 0 || evt.target != this) return;
        _dragging = true;
        _moved = false;
        BackgroundPressed?.Invoke();
        _downPosition = evt.localPosition;
        this.CapturePointer(evt.pointerId);
        evt.StopPropagation();
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!_dragging || !this.HasPointerCapture(evt.pointerId)) return;
        if (((Vector2)evt.localPosition - _downPosition).magnitude > SkillGraphPalette.ClickSlop) _moved = true;
        if (!_moved) return;
        _pan += (Vector2)evt.deltaPosition;
        LayoutNodes();
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        if (!_dragging) return;
        _dragging = false;
        if (this.HasPointerCapture(evt.pointerId)) this.ReleasePointer(evt.pointerId);
        if (!_moved) PickEdgeAt(evt.localPosition);
    }

    private void OnWheel(WheelEvent evt)
    {
        float next = Mathf.Clamp(_zoom * Mathf.Exp(-evt.delta.y * SkillGraphPalette.ZoomSpeed), SkillGraphPalette.MinZoom, SkillGraphPalette.MaxZoom);
        if (Mathf.Approximately(next, _zoom)) return;

        Vector2 anchor = (Vector2)evt.localMousePosition - contentRect.center;
        _pan = anchor - (anchor - _pan) * (next / _zoom);
        _zoom = next;
        LayoutNodes();
        evt.StopPropagation();
    }

    private void PickEdgeAt(Vector2 point)
    {
        if (_snapshot == null) return;
        int edge = SkillGraphGeometry.NearestEdge(_snapshot, _toScreen, point, SkillGraphPalette.PickTolerance);
        if (edge >= 0) EdgeClicked?.Invoke(_snapshot.EdgeFrom[edge], _snapshot.EdgeTo[edge], _snapshot.EdgeKind[edge]);
    }

    private void OnGenerate(MeshGenerationContext context)
    {
        if (_snapshot == null) return;
        var painter = context.painter2D;
        DrawGrid(painter);
        for (int e = 0; e < _snapshot.EdgeCount; e++)
        {
            int from = _snapshot.SlotOf(_snapshot.EdgeFrom[e]);
            int to = _snapshot.SlotOf(_snapshot.EdgeTo[e]);
            if (from < 0 || to < 0) continue;

            SkillEdgeKind kind = _snapshot.EdgeKind[e];
            painter.lineWidth = SkillGraphPalette.EdgeWidthOf(kind);
            Color ink = SkillGraphPalette.EdgeColor(kind);
            if (_selection.HasFocus)
            {
                bool incident = _selection.IsIncident(_snapshot.EdgeFrom[e], _snapshot.EdgeTo[e]);
                bool faint = kind is SkillEdgeKind.Frame or SkillEdgeKind.IslandLink;
                if (incident && !faint)
                {
                    if (kind == SkillEdgeKind.Potential)
                    {
                        painter.lineWidth = SkillGraphPalette.PotentialFocusWidth;
                        ink.a = SkillGraphPalette.PotentialFocusAlpha;
                    }
                    else
                    {
                        painter.lineWidth += 1f;
                        ink.a = Mathf.Min(1f, ink.a * 1.15f);
                    }
                }
                else if (incident && kind == SkillEdgeKind.IslandLink)
                {
                    ink.a = Mathf.Min(1f, ink.a * 1.8f);
                }
                else
                {
                    ink.a *= faint ? 0.35f : 0.52f;
                }
            }
            painter.strokeColor = ink;
            Vector2 a = SlotToScreen(from), b = SlotToScreen(to);
            // A link ends at the rim of a node: some nodes are half transparent.
            if (!SkillGraphGeometry.Inset(ref a, ref b, SkillGraphPalette.NodeSize * 0.5f)) continue;
            if (kind == SkillEdgeKind.Potential) DrawDashed(painter, a, b);
            else if (kind == SkillEdgeKind.PrunedBridge) DrawDashed(painter, a, b, 4f, 4f);
            else if (kind == SkillEdgeKind.IslandLink) DrawDashed(painter, a, b, 2f, 6f);
            else DrawLine(painter, a, b);
        }
    }

    private void DrawGrid(Painter2D p)
    {
        Rect rect = contentRect;
        if (!(rect.width > 0 && rect.height > 0)) return;
        int slot = _snapshot.SlotOf(_snapshot.RootSkill);
        Vector2 root = slot >= 0 && slot < _snapshot.VertexCount ? SlotToScreen(slot) : UnitToLocal(Vector2.zero);
        float pitch = Mathf.Max(24f, _scale / 12f) * _zoom;
        float startX = Mathf.Repeat(root.x, pitch * 4f);
        float startY = Mathf.Repeat(root.y, pitch * 4f);
        p.lineWidth = 1f;
        p.strokeColor = SkillGraphPalette.EdgeGrid;
        p.BeginPath();
        for (float x = startX - pitch * 3f; x < rect.width; x += pitch)
        {
            p.MoveTo(new Vector2(x, 0));
            p.LineTo(new Vector2(x, rect.height));
        }
        for (float y = startY - pitch * 3f; y < rect.height; y += pitch)
        {
            p.MoveTo(new Vector2(0, y));
            p.LineTo(new Vector2(rect.width, y));
        }
        p.Stroke();
        p.strokeColor = SkillGraphPalette.EdgeRegistration;
        for (float x = startX; x < rect.width; x += pitch * 4f)
        for (float y = startY; y < rect.height; y += pitch * 4f)
        {
            DrawLine(p, new Vector2(x - 4, y), new Vector2(x + 4, y));
            DrawLine(p, new Vector2(x, y - 4), new Vector2(x, y + 4));
        }
        for (int ring = 1; ring <= 4; ring++)
        {
            float radius = pitch * 3f * ring;
            if ((rect.center - root).magnitude > rect.size.magnitude + radius) continue;
            for (int angle = 0; angle < 360; angle += 12)
            {
                p.BeginPath();
                p.Arc(root, radius, angle, angle + 6f);
                p.Stroke();
            }
        }
        for (int i = -2; i <= 2; i++)
        {
            float len = i == 0 ? 12 : 4;
            float x = rect.center.x + i * 8, y = rect.center.y + i * 8;
            DrawLine(p, new Vector2(x, 0), new Vector2(x, len));
            DrawLine(p, new Vector2(x, rect.height), new Vector2(x, rect.height - len));
            DrawLine(p, new Vector2(0, y), new Vector2(len, y));
            DrawLine(p, new Vector2(rect.width, y), new Vector2(rect.width - len, y));
        }
    }

    private static void DrawLine(Painter2D painter, Vector2 a, Vector2 b)
    {
        painter.BeginPath();
        painter.MoveTo(a);
        painter.LineTo(b);
        painter.Stroke();
    }

    private static void DrawDashed(Painter2D painter, Vector2 a, Vector2 b, float dash = SkillGraphPalette.DashLength, float gap = SkillGraphPalette.DashGap)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length <= 1e-3f) return;

        Vector2 direction = delta / length;
        float step = dash + gap;
        for (float at = 0f; at < length; at += step)
            DrawLine(painter, a + direction * at, a + direction * Mathf.Min(at + dash, length));
    }
}
