using System;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Generator;

// Two viewfinder brackets on the ground, pooled once: one at the nearest task, one at the next cell of the nearest site.
// Positions change only when the panel refreshes; nothing here runs per frame.
public sealed class ColonyNeedsMarks : IDisposable
{
    private const int MarkCount = 2;
    private const int CornerCount = 4;

    private static readonly Color Bracket = new(0.863f, 0.843f, 0.78f, 1f);
    private static readonly Color Active = new(0.949f, 0.929f, 0.878f, 1f);

    private readonly GameObject _root;
    private readonly Material _material;
    private readonly LineRenderer[] _lines = new LineRenderer[MarkCount * CornerCount];
    private readonly Vector3[] _points = new Vector3[3];
    private readonly bool[] _shown = new bool[MarkCount];
    private ColonyNeedsSettings _settings;

    public bool IsValid => _material != null;

    public ColonyNeedsMarks(in ColonyNeedsSettings settings)
    {
        _settings = settings;
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) return;

        _material = new Material(shader);
        _root = new GameObject("ColonyNeedsMarks");
        for (int i = 0; i < _lines.Length; i++)
        {
            var go = new GameObject("Corner");
            go.transform.SetParent(_root.transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = _material;
            line.useWorldSpace = true;
            line.positionCount = 3;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.startWidth = line.endWidth = settings.MarkWidth;
            line.enabled = false;
            _lines[i] = line;
        }
        _root.SetActive(false);
    }

    // Marks follow the reading; one outside the range or the view is hidden.
    public void Apply(in ColonyNeedsReading reading, MapGenerator map, Camera view, ColonyNeedsRow accent)
    {
        if (!IsValid) return;

        bool any = false;
        if (ColonyNeedsView.TryTaskMark(in reading, out float2 task)) any |= Place(0, task, map, view, accent == ColonyNeedsRow.Task);
        else Hide(0);
        if (ColonyNeedsView.TrySiteMark(in reading, out float2 site)) any |= Place(1, site, map, view, accent == ColonyNeedsRow.Site);
        else Hide(1);
        if (_root.activeSelf != any) _root.SetActive(any);
    }

    public void Hide()
    {
        if (!IsValid) return;
        Hide(0);
        Hide(1);
        _root.SetActive(false);
    }

    private bool Place(int mark, float2 at, MapGenerator map, Camera view, bool accent)
    {
        float2 origin = new(view != null ? view.transform.position.x : at.x, view != null ? view.transform.position.z : at.y);
        float ground = map != null ? map.SampleHeightBilinear(at.x, at.y) : 0f;
        var world = new Vector3(at.x, ground + _settings.MarkLift, at.y);
        if (math.distance(origin, at) > _settings.MarkRange || !InView(view, world))
        {
            Hide(mark);
            return false;
        }

        Color color = accent ? Active : Bracket;
        float half = _settings.MarkHalfSize, arm = _settings.MarkArm;
        for (int c = 0; c < CornerCount; c++)
        {
            float sx = (c & 1) == 0 ? -1f : 1f;
            float sz = (c & 2) == 0 ? -1f : 1f;
            var corner = new Vector3(at.x + sx * half, world.y, at.y + sz * half);
            _points[0] = corner + new Vector3(-sx * arm, 0f, 0f);
            _points[1] = corner;
            _points[2] = corner + new Vector3(0f, 0f, -sz * arm);
            LineRenderer line = _lines[mark * CornerCount + c];
            line.SetPositions(_points);
            line.startColor = line.endColor = color;
            line.enabled = true;
        }
        _shown[mark] = true;
        return true;
    }

    private static bool InView(Camera view, Vector3 world)
    {
        if (view == null) return true;
        Vector3 v = view.WorldToViewportPoint(world);
        return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
    }

    private void Hide(int mark)
    {
        if (!_shown[mark]) return;
        _shown[mark] = false;
        for (int c = 0; c < CornerCount; c++) _lines[mark * CornerCount + c].enabled = false;
    }

    public void Dispose()
    {
        if (_root != null) UnityEngine.Object.Destroy(_root);
        if (_material != null) UnityEngine.Object.Destroy(_material);
    }
}
