using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

using TheRavine.Base;

namespace TheRavine.Generator
{
    [Serializable]
    public sealed class WeatherViewSettings
    {
        public bool enabled = true;
        [Tooltip("Material for nearby drops. Edit Drops and Light on this material.")]
        public Material rainMaterial;
        [Tooltip("Material for distant rain shafts. Edit Shafts and Light on this material. Falls back to Rain Material.")]
        public Material shaftMaterial;
        public Material cloudMaterial;
        [Min(0)] public int dropCount = 12000;
        public Vector3 rainBox = new(70f, 45f, 70f);
        [Min(0f)] public float rainThreshold = 0.02f;
        [Min(0f)] public float windSmoothing = 2f;
        [Min(100f)] public float cloudExtent = 5000f;
        [Range(0f, 1f)] public float cloudShadow = 0.55f;
        [Range(1f, 4f)] public float cloudShadowContrast = 2.5f;
        [Min(0f)] public float skySmoothing = 1.5f;
        [Min(1f)] public float coverRadius = 250f;
        [Min(0f)] public float cloudShadowSize = 2048f;
        [Range(8, 512)] public int cloudShadowResolution = 128;
        [Min(0.05f)] public float cloudShadowInterval = 0.25f;
        [Range(64, 1024)] public int cloudNoiseSize = 256;
        [Tooltip("Leave empty for the default look of a tornado.")]
        public Material tornadoMaterial;
        public LightningViewSettings lightning = new();
    }

    public sealed class WeatherView : IDisposable
    {
        private const string RainShader = "Weather/Rain";
        private const string CloudShader = "Weather/CloudLayer";
        private const string ShaftKeyword = "RAIN_SHAFT";
        private const double TimeWrap = 4096d;
        private const float ShaftMinStrength = 0.02f;
        private const float ShaftBaseInset = 0.05f;
        private const float ShaftBaseInsetLimit = 60f;
        // Mirrored in Rain.shader: a box around the shaft drawn once per slice, and its lean in the wind in radii.
        private const int ShaftVertexCount = 36;
        private const int ShaftSlices = 8;
        private const float ShaftLeanMax = 0.15f;
        private const float CloudReachPerHeight = 2.5f;

        private static readonly int MapId       = Shader.PropertyToID("_WeatherMap");
        private static readonly int RectId      = Shader.PropertyToID("_WeatherRect");
        private static readonly int WindId      = Shader.PropertyToID("_WeatherWind");
        private static readonly int RainTimeId  = Shader.PropertyToID("_RainTime");
        private static readonly int RainBoxId   = Shader.PropertyToID("_RainBox");
        private static readonly int ShaftWidthId = Shader.PropertyToID("_ShaftWidth");
        private static readonly int CullId      = Shader.PropertyToID("_Cull");
        private static readonly int ShaftsId    = Shader.PropertyToID("_RainShafts");
        private static readonly int SunDirectionId = Shader.PropertyToID("_WeatherSunDirection");
        private static readonly int ShadowId    = Shader.PropertyToID("_WeatherShadow");
        private static readonly int FogMapId    = Shader.PropertyToID("_FogMap");
        private static readonly int FogRectId   = Shader.PropertyToID("_FogRect");
        private static readonly int WeatherShiftId = Shader.PropertyToID("_WeatherShift");
        private static readonly int CirrusAxisId = Shader.PropertyToID("_CirrusAxis");
        private static readonly int CirrusShiftId = Shader.PropertyToID("_CirrusShift");
        private static readonly int CloudPlaneId = Shader.PropertyToID("_CloudPlane");
        private static readonly int NoiseId = Shader.PropertyToID("_CloudNoise");

        private static readonly ProfilerMarker UploadMarker = new("WeatherView.Upload");
        private static readonly ProfilerMarker RenderMarker = new("WeatherView.Render");

        [StructLayout(LayoutKind.Sequential)]
        private struct ShaftInstance
        {
            public float4 A;
            public float4 B;
            public float4 Motion;
        }

        private readonly WeatherEvent _weather;
        private readonly MapGenerator _map;
        private readonly WeatherViewSettings _settings;
        private readonly Material _ownedDrops;
        private readonly Material _ownedShafts;
        private readonly Material _ownedCloud;
        private readonly MaterialPropertyBlock _cloudProps = new();
        private readonly MaterialPropertyBlock _dropProps = new();
        private readonly MaterialPropertyBlock _shaftProps = new();
        private readonly Texture2D _texture;
        private readonly Vector3 _box;
        private RenderParams _dropParams;
        private RenderParams _shaftParams;
        private RenderParams _cloudParams;
        private bool _hasCloud;
        private readonly CloudFieldView _clouds;
        private CloudMotion _replicaMotion;

        private NativeArray<half4> _texels;
        private NativeArray<ShaftInstance> _shafts;
        private NativeArray<float2> _windFallback;
        private GraphicsBuffer _shaftBuffer;
        private readonly LightningView _lightning;
        private readonly TornadoView _tornado;
        private readonly Texture2D _fogTexture;
        private NativeArray<half> _fogTexels;
        private readonly Texture2D _noise;
        private readonly CloudShadowMap _shadowMap;
        private WindField _windField;
        private int _shaftCount;
        private int _version = -1;
        private float2 _wind;
        private float2 _gust;
        // The way of the wind so far: gusts on the water move by it and do not jump when the wind turns.
        private float2 _windTravel;
        private bool _disposed;
#if UNITY_EDITOR
        private int _rainMaterialDirty = -1;
        private int _shaftMaterialDirty = -1;
        private int _cloudMaterialDirty = -1;
#endif

        public static WeatherView TryCreate(WeatherEvent weather, MapGenerator map, WeatherViewSettings settings)
        {
            if (weather == null || map == null || settings == null || !SystemInfo.supportsComputeShaders) return null;

            Material ownedDrops = CreateMaterial(settings.rainMaterial, false);
            Material ownedShafts = CreateMaterial(settings.shaftMaterial != null ? settings.shaftMaterial : settings.rainMaterial, true);
            Material drops = ownedDrops;
            Material shafts = ownedShafts;
            if (drops == null || shafts == null)
            {
                RavineLog.Warning("[WeatherView] Rain shader not found, weather is not rendered");
                DestroyMaterial(ownedDrops);
                DestroyMaterial(ownedShafts);
                return null;
            }
            Material cloud = settings.cloudMaterial;
            Material ownedCloud = null;
            if (cloud == null)
            {
                Shader shader = Resources.Load<Shader>(CloudShader);
                if (shader != null && shader.isSupported) ownedCloud = new Material(shader) { hideFlags = HideFlags.DontSave };
                cloud = ownedCloud;
            }
            return new WeatherView(weather, map, settings, drops, shafts, cloud, ownedDrops, ownedShafts, ownedCloud);
        }

        private static Material CreateMaterial(Material source, bool shaft)
        {
            Material material;
            if (source != null)
            {
                material = new Material(source) { hideFlags = HideFlags.DontSave };
            }
            else
            {
                Shader shader = Resources.Load<Shader>(RainShader);
                if (shader == null || !shader.isSupported) return null;
                material = new Material(shader) { hideFlags = HideFlags.DontSave };
            }

            SetRainVariant(material, shaft);
            return material;
        }

        private static void SetRainVariant(Material material, bool shaft)
        {
            if (shaft) material.EnableKeyword(ShaftKeyword);
            else material.DisableKeyword(ShaftKeyword);
            // A shaft is a volume: the far sides of its box cover it from outside and from within.
            material.SetFloat(CullId, (float)(shaft ? CullMode.Front : CullMode.Off));
            material.renderQueue = (int)RenderQueue.Transparent + (shaft ? 1 : 2);
        }

#if UNITY_EDITOR
        private static void RefreshMaterial(Material source, Material target, bool shaft, ref int dirtyCount)
        {
            if (source == null) return;
            int current = UnityEditor.EditorUtility.GetDirtyCount(source);
            if (current == dirtyCount) return;

            target.shader = source.shader;
            target.CopyPropertiesFromMaterial(source);
            SetRainVariant(target, shaft);
            dirtyCount = current;
        }
#endif

        private static void DestroyMaterial(Material material)
        {
            if (material != null) UnityEngine.Object.Destroy(material);
        }

        private WeatherView(WeatherEvent weather, MapGenerator map, WeatherViewSettings settings,
            Material drops, Material shafts, Material cloud, Material ownedDrops, Material ownedShafts, Material ownedCloud)
        {
            _weather = weather;
            _map = map;
            _settings = settings;
            _ownedDrops = ownedDrops;
            _ownedShafts = ownedShafts;
            _ownedCloud = ownedCloud;
            _box = new Vector3(math.max(settings.rainBox.x, 1f), math.max(settings.rainBox.y, 1f), math.max(settings.rainBox.z, 1f));

            int side = weather.Side;
            _texture = new Texture2D(side, side, TextureFormat.RGBAHalf, false, true)
            {
                name = "WeatherMap",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            _texels = new NativeArray<half4>(side * side, Allocator.Persistent);

            int air = weather.AirSide;
            _fogTexture = new Texture2D(air, air, TextureFormat.RHalf, false, true)
            {
                name = "FogMap",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            _fogTexels = new NativeArray<half>(air * air, Allocator.Persistent);

            int cells = math.max(weather.Rules.maxCells, 1);
            _shafts = new NativeArray<ShaftInstance>(cells, Allocator.Persistent);
            _windFallback = new NativeArray<float2>(1, Allocator.Persistent);
            _shaftBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cells, Marshal.SizeOf<ShaftInstance>());

            _shaftProps.SetBuffer(ShaftsId, _shaftBuffer);
            _dropParams = CreateParams(drops, _dropProps);
            _shaftParams = CreateParams(shafts, _shaftProps);
            if (cloud != null)
            {
                _cloudParams = CreateParams(cloud, _cloudProps);
                _hasCloud = true;
            }
            WeatherRules rules = weather.Rules;
            float reach = math.max(settings.cloudExtent, rules.cirrusCloudPlaneY * CloudReachPerHeight);
            _clouds = CloudFieldView.TryCreate(reach, cells);
            _clouds?.CopyLook(cloud);
            _noise = CloudNoise.Create(math.max(settings.cloudNoiseSize, 64));
            Shader.SetGlobalTexture(NoiseId, _noise);
            _shadowMap = CloudShadowMap.TryCreate(settings);
            _lightning = LightningView.TryCreate(weather, settings.lightning);
            _tornado = TornadoView.TryCreate(weather, map, settings.tornadoMaterial);
        }

        private static RenderParams CreateParams(Material material, MaterialPropertyBlock props) =>
            new(material)
            {
                matProps = props,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = 0
            };

#if UNITY_EDITOR
        private double2 lastCloudOffset;
        private bool hasSnapshot, lastDrops;
#endif
        public void Render(Camera camera)
        {
            if (_disposed || _weather.IsDisposed || camera == null) return;

            using (RenderMarker.Auto())
            {
#if UNITY_EDITOR
                if (SkyCover.CaptureCamera == camera && hasSnapshot)
                {
                    if (!WorldAuthority.IsAuthority) ViewMotion(SimulationClock.DeltaTime, out _);
                    DrawClouds(camera, camera.transform.position, lastCloudOffset);
                    DrawShafts(camera);
                    if (lastDrops) DrawDrops(camera, camera.transform.position);
                    _tornado?.Render(camera);
                    _lightning?.Render(camera);
                    return;
                }
                RefreshMaterial(_settings.rainMaterial, _ownedDrops, false, ref _rainMaterialDirty);
                RefreshMaterial(_settings.shaftMaterial != null ? _settings.shaftMaterial : _settings.rainMaterial,
                    _ownedShafts, true, ref _shaftMaterialDirty);
                RefreshCloudLook();
#endif
                float3 eye = camera.transform.position;
                Shader.SetGlobalVector(ShadowId, new Vector4(_settings.cloudShadow, _weather.Rules.cloudPlaneY, _settings.cloudShadowContrast, 0f));

                float dt = SimulationClock.DeltaTime;
                CloudMotion motion = ViewMotion(dt, out float since);
                float2 drift = motion.Velocity * since;
                Shader.SetGlobalVector(WeatherShiftId, new Vector4(drift.x, drift.y, _windTravel.x, _windTravel.y));

                bool stepped = _weather.Version != _version;
                if (stepped)
                {
                    _version = _weather.Version;
                    using (UploadMarker.Auto())
                    {
                        UploadMap();
                        UploadFog();
                    }
                }
                bool rebuilt = _clouds != null ? _clouds.Update(_weather, eye, in motion, since) : stepped;
                if (rebuilt) RebuildShafts(drift, since);

                UpdateWind(eye.xz, dt);
                UpdateSky(eye.xz - drift, dt);
                UpdateShadowMap(eye);
                float time = (float)(SimulationClock.TimeD % TimeWrap);
                _dropProps.SetFloat(RainTimeId, time);
                _shaftProps.SetFloat(RainTimeId, time);

                DrawClouds(camera, eye, motion.At(since));
                bool showDrops = _settings.dropCount > 0 && eye.y - _box.y * 0.5f < _weather.Rules.cloudPlaneY
                                 && RainNear(eye.xz - drift);
                DrawShafts(camera);
                if (showDrops) DrawDrops(camera, eye);
#if UNITY_EDITOR
                lastCloudOffset = motion.At(since);
                lastDrops = showDrops;
                hasSnapshot = true;
#endif
            }

            _tornado?.Render(camera);
            _lightning?.Render(camera);
        }

        // The authority extrapolates the motion of its weather; a replica integrates its own.
        private CloudMotion ViewMotion(float dt, out float since)
        {
            if (WorldAuthority.IsAuthority)
            {
                since = (float)math.max(SimulationClock.TimeD - _weather.StepTime, 0d);
                return _weather.Motion;
            }

            since = 0f;
            _weather.AdvanceMotion(ref _replicaMotion, dt);
            return _replicaMotion;
        }

#if UNITY_EDITOR
        private void RefreshCloudLook()
        {
            if (_clouds == null || _settings.cloudMaterial == null) return;
            int current = UnityEditor.EditorUtility.GetDirtyCount(_settings.cloudMaterial);
            if (current == _cloudMaterialDirty) return;

            _clouds.CopyLook(_settings.cloudMaterial);
            _cloudMaterialDirty = current;
        }
#endif

        private void UploadMap()
        {
            var map = _weather.Map;
            for (int i = 0; i < _texels.Length; i++)
            {
                float4 value = map[i];
                _texels[i] = new half4(value);
            }
            _texture.SetPixelData(_texels, 0);
            _texture.Apply(false);

            int2 origin = _weather.Origin;
            float texel = _weather.TexelSize;
            Shader.SetGlobalTexture(MapId, _texture);
            Shader.SetGlobalVector(RectId, new Vector4(origin.x * texel, origin.y * texel, texel, _weather.Side));
        }

        // Fog of every chunk of the window. Without local weather the rect stays empty and FogCycle draws its own fog.
        private void UploadFog()
        {
            AirField air = _weather.Air;
            if (air == null) return;

            var state = air.State;
            for (int i = 0; i < _fogTexels.Length; i++) _fogTexels[i] = new half(state[i].z);
            _fogTexture.SetPixelData(_fogTexels, 0);
            _fogTexture.Apply(false);

            float2 origin = air.WorldOrigin;
            Shader.SetGlobalTexture(FogMapId, _fogTexture);
            Shader.SetGlobalVector(FogRectId, new Vector4(origin.x, origin.y, AirField.Spacing * air.Side, 1f));
        }

        private void RebuildShafts(float2 drift, float since)
        {
            WeatherRules rules = _weather.Rules;
            float3 min = new(float.MaxValue);
            float3 max = new(float.MinValue);
            int n = 0;
            float halfWidth = _ownedShafts.HasFloat(ShaftWidthId) ? math.max(0f, _ownedShafts.GetFloat(ShaftWidthId)) * 0.5f : 1f;

            for (int i = 0; i < _weather.CellCount && n < _shafts.Length; i++)
            {
                float envelope = _weather.CellEnvelope(i);
                float strength = _weather.CellMoisture(i) * envelope;
                if (strength < ShaftMinStrength) continue;

                float2 at = _weather.CellPosition(i) + drift + _weather.CellSteer(i) * since;
                float radius = _weather.CellRadius(i);
                if (!_map.TrySampleHeightBilinear(at.x, at.y, out float ground))
                    ground = _map.Ravine.Surface(at.x, at.y);
                float growth = CloudField.StormGrowth(envelope);
                float top = rules.cloudPlaneY + math.min(rules.stormCloudHeight * growth * ShaftBaseInset, ShaftBaseInsetLimit);
                if (ground >= top) continue;
                float evaporation = _weather.CellEvaporation(i);
                float bottom = ground + evaporation * (top - ground) * 0.92f;
                float seed = (math.hash(new float3(radius, _weather.CellMoisture(i), _weather.CellCharge(i))) & 0xFFFF) * (1f / 65535f);

                // The shaft stays within the flat base of the storm cloud above it.
                if (_clouds != null && halfWidth > 0f)
                {
                    int archetype = CloudField.StormArchetype(CloudFieldView.StormSeed(_weather, i));
                    float footprint = CloudField.StormRadius(radius, envelope, rules.cloudSpread, rules.stormCloudScale);
                    radius = math.min(radius, _clouds.BaseRadius(archetype) * footprint * 2f / halfWidth);
                }

                _shafts[n++] = new ShaftInstance
                {
                    A = new float4(at.x, at.y, radius, strength),
                    B = new float4(bottom, top, seed, math.lerp(0.04f, 0.6f, evaporation)),
                    Motion = new float4(_weather.CellSteer(i), 0f, 0f)
                };
                float extent = radius * halfWidth * (1f + ShaftLeanMax);
                min = math.min(min, new float3(at.x - extent, bottom, at.y - extent));
                max = math.max(max, new float3(at.x + extent, top, at.y + extent));
            }

            _shaftCount = n;
            if (n == 0) return;

            _shaftBuffer.SetData(_shafts, 0, 0, n);
            _shaftParams.worldBounds = new Bounds((min + max) * 0.5f, max - min);
        }

        private void DrawClouds(Camera camera, float3 eye, double2 offset)
        {
            var rules = _weather.Rules;
            if (_hasCloud && rules.fairWeatherCover > 0f)
            {
                float extent = _clouds != null ? _clouds.Radius : _settings.cloudExtent;
                float2 shift = CloudField.CirrusShift(offset);
                float2 axis = math.normalize(CloudField.CirrusAxis);
                _cloudProps.SetVector(CloudPlaneId, new Vector4(extent, rules.cirrusCloudPlaneY, 0f, CloudField.LayerCover(rules.fairWeatherCover, 2)));
                _cloudProps.SetVector(CirrusAxisId, new Vector4(axis.x, axis.y, 1f / CloudField.CirrusPeriod, 0f));
                _cloudProps.SetVector(CirrusShiftId, new Vector4(shift.x, shift.y, 0f, 0f));

                RenderParams draw = _cloudParams;
                draw.camera = camera;
                draw.worldBounds = new Bounds(new Vector3(eye.x, rules.cirrusCloudPlaneY, eye.z), new Vector3(2f * extent, 16f, 2f * extent));
                Graphics.RenderPrimitives(in draw, MeshTopology.Triangles, 6, 1);
            }
            _clouds?.Draw(camera, eye);
        }

        private void UpdateShadowMap(float3 eye)
        {
            bool hasSun = TryGetSunDirection(out float3 toSun);
            Shader.SetGlobalVector(SunDirectionId, new Vector4(toSun.x, toSun.y, toSun.z, hasSun ? 1f : 0f));
            if (_shadowMap == null) return;

            if (_clouds == null || _clouds.Count == 0)
            {
                _shadowMap.Clear();
                return;
            }

            _shadowMap.Update(_clouds, _weather.Rules.cloudPlaneY, eye.xz, eye.y, toSun, hasSun);
        }

        private bool TryGetSunDirection(out float3 toSun)
        {
            Light sun = RenderSettings.sun;
            if (sun == null) sun = WorldDayPhase.Sun;

            if (sun == null)
            {
                toSun = float3.zero;
                return false;
            }
            toSun = -(float3)sun.transform.forward;
            return true;
        }

        private void UpdateSky(float2 at, float dt)
        {
            float r = _settings.coverRadius;
            float cover = _weather.CloudCoverAt(at)
                        + _weather.CloudCoverAt(at + new float2(r, 0f))
                        + _weather.CloudCoverAt(at + new float2(-r, 0f))
                        + _weather.CloudCoverAt(at + new float2(0f, r))
                        + _weather.CloudCoverAt(at + new float2(0f, -r));
            float rain = _weather.RainAt(at)
                       + _weather.RainAt(at + new float2(r, 0f))
                       + _weather.RainAt(at + new float2(-r, 0f))
                       + _weather.RainAt(at + new float2(0f, r))
                       + _weather.RainAt(at + new float2(0f, -r));

            float k = 1f - math.exp(-dt * math.max(_settings.skySmoothing, 0f));
            SkyCover.Value = math.lerp(SkyCover.Value, cover * 0.2f, k);
            SkyCover.Rain = math.lerp(SkyCover.Rain, rain * 0.2f, k);

            AirField air = _weather.Air;
            SkyCover.HasFog = air != null;
            if (air == null) return;
            SkyCover.FogPeak = math.lerp(SkyCover.FogPeak, air.FogPeak, k);
        }

        private void DrawDrops(Camera camera, float3 eye)
        {
            int count = _settings.dropCount;

            _dropProps.SetVector(RainBoxId, new Vector4(_box.x, _box.y, _box.z, 0f));
            _dropParams.camera = camera;
            _dropParams.worldBounds = new Bounds(eye, new Vector3(_box.x, _box.y, _box.z) * 2f);
            Graphics.RenderPrimitives(in _dropParams, MeshTopology.Triangles, 6, count);
        }

        private void DrawShafts(Camera camera)
        {
            if (_shaftCount == 0) return;
            _shaftParams.camera = camera;
            Graphics.RenderPrimitives(in _shaftParams, MeshTopology.Triangles, ShaftVertexCount, _shaftCount * ShaftSlices);
        }

        private bool RainNear(float2 p)
        {
            float threshold = _settings.rainThreshold;
            float2 reach = new float2(_box.x, _box.z) * 0.5f;
            return _weather.RainAt(p) > threshold
                || _weather.RainAt(p + new float2(reach.x, reach.y)) > threshold
                || _weather.RainAt(p + new float2(-reach.x, reach.y)) > threshold
                || _weather.RainAt(p + new float2(reach.x, -reach.y)) > threshold
                || _weather.RainAt(p - reach) > threshold;
        }

        // xy: the wind at the camera, zw: the part of it that the weather adds.
        private void UpdateWind(float2 at, float dt)
        {
            if (_windField == null) ServiceLocator.Services.TryGet(out _windField);
            WindSampler sampler = WindField.Read(_windField, _weather, SimulationClock.Time, _windFallback);

            float k = 1f - math.exp(-dt * math.max(_settings.windSmoothing, 0f));
            _wind = math.lerp(_wind, sampler.Sample(at), k);
            _gust = math.lerp(_gust, sampler.Local(at), k);
            _windTravel += _wind * dt;
            Shader.SetGlobalVector(WindId, new Vector4(_wind.x, _wind.y, _gust.x, _gust.y));
            if (_windField != null) _windField.Sway(_wind);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            Shader.SetGlobalVector(RectId, Vector4.zero);
            Shader.SetGlobalVector(WindId, Vector4.zero);
            Shader.SetGlobalVector(ShadowId, Vector4.zero);
            Shader.SetGlobalVector(SunDirectionId, Vector4.zero);
            Shader.SetGlobalVector(WeatherShiftId, Vector4.zero);
            Shader.SetGlobalVector(FogRectId, Vector4.zero);
            Shader.SetGlobalTexture(FogMapId, Texture2D.blackTexture);
            SkyCover.Clear();
            Shader.SetGlobalTexture(MapId, Texture2D.blackTexture);

            _lightning?.Dispose();
            _tornado?.Dispose();
            _shadowMap?.Dispose();
            _clouds?.Dispose();
            Shader.SetGlobalTexture(NoiseId, Texture2D.blackTexture);
            if (_noise != null) UnityEngine.Object.Destroy(_noise);
            _shaftBuffer?.Release();
            _shaftBuffer = null;
            if (_texels.IsCreated) _texels.Dispose();
            if (_fogTexels.IsCreated) _fogTexels.Dispose();
            if (_shafts.IsCreated) _shafts.Dispose();
            if (_windFallback.IsCreated) _windFallback.Dispose();
            if (_texture != null) UnityEngine.Object.Destroy(_texture);
            if (_fogTexture != null) UnityEngine.Object.Destroy(_fogTexture);
            DestroyMaterial(_ownedDrops);
            DestroyMaterial(_ownedShafts);
            DestroyMaterial(_ownedCloud);
            _windField = null;
        }
    }
}
