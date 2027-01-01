using System;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

using TheRavine.Base;

namespace TheRavine.Generator
{
    // Mesh-less funnels from the cloud base to the ground with dust around the foot, one instance per tornado.
    public sealed class TornadoView : IDisposable
    {
        private const string TornadoShader = "Weather/Tornado";
        private const double TimeWrap = 4096d;
        // Mirrored in Tornado.shader: 40 rings of 20 quads and 160 dust quads, six vertices each.
        private const int VertexCount = (40 * 20 + 160) * 6;
        private const float BoundsPerCore = 24f;

        private static readonly int FootId  = Shader.PropertyToID("_TornadoFoot");
        private static readonly int ShapeId = Shader.PropertyToID("_TornadoShape");
        private static readonly int TimeId  = Shader.PropertyToID("_TornadoTime");

        private readonly WeatherEvent _weather;
        private readonly MapGenerator _map;
        private readonly Material _owned;
        private readonly MaterialPropertyBlock _props = new();
        private readonly Vector4[] _foot = new Vector4[AirMath.MaxTornadoes];
        private readonly Vector4[] _shape = new Vector4[AirMath.MaxTornadoes];
        private RenderParams _params;
        private bool _disposed;

        public static TornadoView TryCreate(WeatherEvent weather, MapGenerator map, Material material)
        {
            Material owned = null;
            if (material == null)
            {
                Shader shader = Resources.Load<Shader>(TornadoShader);
                if (shader != null && shader.isSupported) owned = new Material(shader) { hideFlags = HideFlags.DontSave };
                material = owned;
            }
            if (material == null)
            {
                RavineLog.Warning("[TornadoView] Tornado shader not found, tornadoes are not rendered");
                return null;
            }
            return new TornadoView(weather, map, material, owned);
        }

        private TornadoView(WeatherEvent weather, MapGenerator map, Material material, Material owned)
        {
            _weather = weather;
            _map = map;
            _owned = owned;
            _params = new RenderParams(material)
            {
                matProps = _props,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = 0
            };
        }

        public void Render(Camera camera)
        {
            if (_disposed || camera == null || _weather.TornadoCount == 0) return;

            WeatherRules rules = _weather.Rules;
            float since = (float)math.max(SimulationClock.TimeD - _weather.StepTime, 0d);
            float extent = rules.tornadoCore * BoundsPerCore;
            float3 min = new(float.MaxValue);
            float3 max = new(float.MinValue);
            int n = 0;

            for (int i = 0; i < _weather.TornadoCount; i++)
            {
                Tornado tornado = _weather.TornadoAt(i);
                float2 at = _weather.TornadoPosition(i, since);
                if (!_map.TrySampleHeightBilinear(at.x, at.y, out float ground)) ground = _map.Ravine.Surface(at.x, at.y);
                if (_map.TryGetWaterSurface(at.x, at.y, out float water)) ground = water;
                if (ground >= rules.cloudPlaneY) continue;

                _foot[n] = new Vector4(at.x, ground, at.y, tornado.Strength);
                _shape[n] = new Vector4(rules.tornadoCore, rules.cloudPlaneY, tornado.Seed, 0f);
                n++;
                min = math.min(min, new float3(at.x - extent, ground - extent, at.y - extent));
                max = math.max(max, new float3(at.x + extent, rules.cloudPlaneY + extent, at.y + extent));
            }
            if (n == 0) return;

            _props.SetVectorArray(FootId, _foot);
            _props.SetVectorArray(ShapeId, _shape);
            _props.SetFloat(TimeId, (float)(SimulationClock.TimeD % TimeWrap));
            _params.camera = camera;
            _params.worldBounds = new Bounds((min + max) * 0.5f, max - min);
            Graphics.RenderPrimitives(in _params, MeshTopology.Triangles, VertexCount, n);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_owned != null) UnityEngine.Object.Destroy(_owned);
        }
    }
}
