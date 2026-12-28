using System.Collections.Generic;
using TheRavine.Base;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

// Optional developer wireframe visualizer for culling decisions (Item 11).
// Disabled by default: when VisibilityDebugOverlay.IsEnabled is false it performs no traversal and no draws.
public sealed class VisibilityDebugVisualizer : MonoBehaviour
{
    private const int MaxLines = 24576;
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private Mesh _mesh;
    private Material _material;
    private readonly List<Vector3> _vertices = new(MaxLines * 2);
    private readonly List<Color> _colors = new(MaxLines * 2);
    private readonly List<int> _indices = new(MaxLines * 2);
    private readonly Vector3[] _frustumCorners = new Vector3[8];
    private CameraFrustumState _liveFrustum;
    private MapGenerator _map;
    private Camera _camera;

    private void LateUpdate()
    {
        if (!GraphicsDeviceAvailability.HasDevice || !VisibilityDebugOverlay.IsEnabled)
        {
            return;
        }

        EnsureRenderResources();
        if (_material == null) return;

        _vertices.Clear();
        _colors.Clear();
        _indices.Clear();

        var buffer = VisibilityDebugOverlay.Buffer;
        int count = VisibilityDebugOverlay.Count;
        for (int i = 0; i < count; i++)
        {
            ref readonly var entry = ref buffer[i];
            Color color = VisibilityDebugOverlay.ColorFor(entry.Reason);
            AddBox(entry.Min, entry.Max, color);
        }

        DrawFrustum();
        DrawHorizon();

        int vertCount = _vertices.Count;
        if (vertCount == 0) return;

        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetColors(_colors);
        _mesh.SetIndices(_indices, MeshTopology.Lines, 0, false);
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);

        var rp = new RenderParams(_material)
        {
            worldBounds = _mesh.bounds,
            shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
            receiveShadows = false,
            layer = gameObject.layer
        };
        Graphics.RenderMesh(in rp, _mesh, 0, Matrix4x4.identity);
    }

    private void DrawFrustum()
    {
        bool frozen = VisibilityRuntime.HasFrozenCamera && VisibilityRuntime.Effective.FreezeDebugCamera;
        if (frozen)
        {
            ref readonly var fc = ref VisibilityRuntime.FrozenCamera;
            fc.Frustum.GetCorners(fc.Position, fc.Forward, fc.Right, fc.Up,
                fc.IsOrthographic, fc.FovDegrees, fc.OrthoSize, fc.Aspect, fc.NearClip, math.min(fc.FarClip, 1500f),
                _frustumCorners);
            AddFrustumEdges(_frustumCorners, new Color(0f, 1f, 1f, 1f));
            return;
        }

        if (_camera == null) _camera = Camera.main;
        if (_camera == null) return;
        _liveFrustum.Update(_camera, 1f);
        if (!_liveFrustum.Valid) return;

        _liveFrustum.Frustum.GetCorners(_liveFrustum.Position, _liveFrustum.Forward, _liveFrustum.Right, _liveFrustum.Up,
            _liveFrustum.IsOrthographic, _liveFrustum.FovDegrees, _liveFrustum.OrthoSize, _liveFrustum.Aspect,
            _liveFrustum.NearClip, math.min(_liveFrustum.FarClip, 1500f), _frustumCorners);
        AddFrustumEdges(_frustumCorners, new Color(0f, 1f, 1f, 0.7f));
    }

    private void DrawHorizon()
    {
        if (!VisibilityRuntime.Effective.TerrainHorizonOcclusion) return;
        if (_map == null && !ServiceLocator.Services.TryGet(out _map)) return;
        TerrainHorizonOcclusion horizon = _map.TerrainHorizon;
        if (horizon == null || !horizon.IsValid) return;

        float3 origin = horizon.BuiltCameraPosition;
        int bins = horizon.BinCount;
        int rings = horizon.RingCount;
        float invBins = (math.PI * 2f) / bins;
        Color color = new(1f, 0.25f, 0.25f, 0.85f);

        for (int r = 0; r < rings; r++)
        {
            float radius = horizon.GetRingRadius(r);
            for (int b = 0; b < bins; b++)
            {
                float slope = horizon.GetHorizonSlope(r, b);
                if (slope == float.NegativeInfinity) continue;

                float a0 = b * invBins;
                float a1 = (b + 1) * invBins;
                math.sincos(a0, out float s0, out float c0);
                math.sincos(a1, out float s1, out float c1);
                float y = origin.y + slope * radius;
                AddLine(new Vector3(origin.x + s0 * radius, y, origin.z + c0 * radius),
                        new Vector3(origin.x + s1 * radius, y, origin.z + c1 * radius), color);
            }
        }
    }

    private void AddFrustumEdges(Vector3[] c, Color color)
    {
        AddLine(c[0], c[1], color); AddLine(c[1], c[2], color); AddLine(c[2], c[3], color); AddLine(c[3], c[0], color);
        AddLine(c[4], c[5], color); AddLine(c[5], c[6], color); AddLine(c[6], c[7], color); AddLine(c[7], c[4], color);
        AddLine(c[0], c[4], color); AddLine(c[1], c[5], color); AddLine(c[2], c[6], color); AddLine(c[3], c[7], color);
    }

    private void AddBox(float3 min, float3 max, Color color)
    {
        Vector3 v000 = new(min.x, min.y, min.z);
        Vector3 v100 = new(max.x, min.y, min.z);
        Vector3 v110 = new(max.x, max.y, min.z);
        Vector3 v010 = new(min.x, max.y, min.z);
        Vector3 v001 = new(min.x, min.y, max.z);
        Vector3 v101 = new(max.x, min.y, max.z);
        Vector3 v111 = new(max.x, max.y, max.z);
        Vector3 v011 = new(min.x, max.y, max.z);

        AddLine(v000, v100, color); AddLine(v100, v110, color); AddLine(v110, v010, color); AddLine(v010, v000, color);
        AddLine(v001, v101, color); AddLine(v101, v111, color); AddLine(v111, v011, color); AddLine(v011, v001, color);
        AddLine(v000, v001, color); AddLine(v100, v101, color); AddLine(v110, v111, color); AddLine(v010, v011, color);
    }

    private void AddLine(Vector3 a, Vector3 b, Color color)
    {
        if (_indices.Count >= MaxLines * 2) return;
        int start = _vertices.Count;
        _vertices.Add(a);
        _vertices.Add(b);
        _colors.Add(color);
        _colors.Add(color);
        _indices.Add(start);
        _indices.Add(start + 1);
    }

    private void EnsureRenderResources()
    {
        if (_mesh == null)
        {
            _mesh = new Mesh { name = "VisibilityDebugLines", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
        }
        if (_material == null)
        {
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _material = new Material(shader) { hideFlags = HideFlags.DontSave };
                if (_material.HasProperty(ColorId)) _material.SetColor(ColorId, Color.white);
            }
        }
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
        if (_material != null) Destroy(_material);
    }
}
