using System.Collections.Generic;
using System.Runtime.InteropServices;
using TheRavine.Base;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Generator
{
    public sealed class ParticleService : MonoBehaviour
    {
        private const string DefaultLeafShaderPath = "Particles/LeafParticle";
        private const string DefaultLeafPresetPath = "Particles/BirchLeafPreset";
        private const string ParticleShaderPrefix = "The Ravine/Particles/";
        private const int MinBufferCapacity = 64;
        private const float MaxStepDt = 0.1f;

        private static readonly int ParticlesId = Shader.PropertyToID("_Particles");
        private static readonly int WindId = Shader.PropertyToID("_ParticleWind");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");
        private static readonly int SeasonTintId = Shader.PropertyToID("_SeasonTintStrength");
        private static readonly int WindTiltId = Shader.PropertyToID("_WindTiltStrength");

        private static readonly ProfilerMarker TickMarker = new("Particles.Tick");
        private static readonly ProfilerMarker UploadMarker = new("Particles.Upload");
        private static readonly ProfilerMarker DrawMarker = new("Particles.Draw");

        private static ParticleService _instance;
        private static bool _shuttingDown;

        private sealed class Channel
        {
            public ParticlePreset Preset;
            public ParticlePool Pool;
            public Material Material;
            public bool OwnsMaterial;
            public GraphicsBuffer Buffer;
            public int BufferCapacity;
            public readonly MaterialPropertyBlock Props = new();
            public RenderParams RenderParams;
            public float2 SmoothedWind;
            public bool HasWind;
            public readonly List<LeafParticleEmitter> DynamicEmitters = new(4);
#if UNITY_EDITOR
            public int PresetDirtyCount = -1;
#endif
        }

        private readonly List<Channel> _channels = new(4);
        private readonly Camera[] _cameraBuffer = new Camera[8];
        private WindField _windField;
        private NativeArray<float2> _windFallback;
        private MapGenerator _map;
        private bool _canRender;
        private bool _seenSimClock;
        private bool _disposed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            _instance = null;
            _shuttingDown = false;
        }

        public static ParticleService Instance => _instance;

        public static ParticleService GetOrCreate()
        {
            if (_shuttingDown) return null;
            if (_instance != null) return _instance;

            if (ServiceLocator.Services.TryGet(out ParticleService existing) && existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("RavineParticles") { hideFlags = HideFlags.DontSave };
            _instance = go.AddComponent<ParticleService>();
            return _instance;
        }

        public int TotalAliveCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _channels.Count; i++) total += _channels[i].Pool.AliveCount;
                return total;
            }
        }

        public int TotalEmitterCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _channels.Count; i++) total += _channels[i].Pool.EmitterCount;
                return total;
            }
        }

        public int ChannelCount => _channels.Count;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            _canRender = GraphicsDeviceAvailability.HasDevice && SystemInfo.supportsComputeShaders;
            ServiceLocator.Register(this);
        }

        public int Register(ParticlePreset preset, float3 position, float3 boxSize, float rate, int maxParticles,
            LeafParticleEmitter dynamicOwner, out int channelKey)
        {
            if (preset == null) preset = Resources.Load<ParticlePreset>(DefaultLeafPresetPath);
            channelKey = -1;
            if (_disposed) return -1;

            Channel channel = null;
            for (int i = 0; i < _channels.Count; i++)
            {
                if (ReferenceEquals(_channels[i].Preset, preset))
                {
                    channelKey = i;
                    channel = _channels[i];
                    break;
                }
            }

            if (channel == null)
            {
                channel = CreateChannel(preset);
                channelKey = _channels.Count;
                _channels.Add(channel);
            }

            if (dynamicOwner != null) channel.DynamicEmitters.Add(dynamicOwner);
            return channel.Pool.RegisterEmitter(position, boxSize, rate, maxParticles);
        }

        public void Unregister(int channelKey, int handle, LeafParticleEmitter dynamicOwner)
        {
            if (_disposed || handle < 0 || (uint)channelKey >= (uint)_channels.Count) return;
            Channel channel = _channels[channelKey];
            channel.Pool.UnregisterEmitter(handle);
            if (dynamicOwner != null) channel.DynamicEmitters.Remove(dynamicOwner);
        }

        public void UpdateEmitterTransform(int channelKey, int handle, float3 position, float3 boxSize)
        {
            if (_disposed || handle < 0 || (uint)channelKey >= (uint)_channels.Count) return;
            _channels[channelKey].Pool.SetEmitterTransform(handle, position, boxSize);
        }

        public void UpdateEmitterOverrides(int channelKey, int handle, in EmitterOverrides overrides)
        {
            if (_disposed || handle < 0 || (uint)channelKey >= (uint)_channels.Count) return;
            _channels[channelKey].Pool.SetEmitterOverrides(handle, in overrides);
        }

        private Channel CreateChannel(ParticlePreset preset)
        {
            ParticleSimParams sim = preset != null ? preset.ToSimParams() : ParticleSimParams.DefaultLeaves();
            int capacity = preset != null ? math.max(16, preset.poolCapacity) : 4096;

            var channel = new Channel
            {
                Preset = preset,
                Pool = new ParticlePool(capacity, in sim)
            };

            if (_canRender)
            {
                channel.Material = CreateMaterial(preset, out channel.OwnsMaterial);
                if (channel.Material != null)
                {
                    int bufCap = math.max(MinBufferCapacity, capacity);
                    channel.BufferCapacity = bufCap;
                    channel.Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, bufCap, Marshal.SizeOf<ParticleGpuData>());
                    channel.Props.SetBuffer(ParticlesId, channel.Buffer);
                    channel.RenderParams = new RenderParams(channel.Material)
                    {
                        matProps = channel.Props,
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = false,
                        layer = gameObject.layer
                    };
                }
            }

            return channel;
        }

        private static Material CreateMaterial(ParticlePreset preset, out bool ownsMaterial)
        {
            if (preset != null && preset.material != null)
            {
                Shader matShader = preset.material.shader;
                if (matShader != null && matShader.name.StartsWith(ParticleShaderPrefix, System.StringComparison.Ordinal))
                {
                    ownsMaterial = false;
                    return preset.material;
                }
                RavineLog.Warning($"[Particles] material '{preset.material.name}' on preset '{preset.name}' uses shader '{(matShader != null ? matShader.name : "null")}', falling back to {DefaultLeafShaderPath}");
            }

            Shader shader = Resources.Load<Shader>(DefaultLeafShaderPath);
            if (shader == null || !shader.isSupported)
            {
                RavineLog.Warning("[Particles] LeafParticle shader not found in Resources/Particles/LeafParticle");
                ownsMaterial = false;
                return null;
            }

            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            if (preset != null)
            {
                if (preset.texture != null) mat.SetTexture(BaseMapId, preset.texture);
                mat.SetColor(BaseColorId, preset.baseColor);
                mat.SetFloat(CutoffId, preset.alphaCutoff);
                mat.SetFloat(SeasonTintId, preset.seasonTintStrength);
                mat.SetFloat(WindTiltId, preset.billboardMode == ParticleBillboardMode.WindTiltedBillboard ? preset.windTiltStrength : 0f);
            }
            ownsMaterial = true;
            return mat;
        }

        private CameraFrustumState _view;

        private void LateUpdate()
        {
            int count = _channels.Count;
            if (_disposed || count == 0) return;

            using (TickMarker.Auto())
            {
                bool diag = VisibilityDiagnostics.Enabled;
                if (diag) VisibilityDiagnostics.EnsureFrame(Time.frameCount);
                Camera camera = Camera.main;
                if (camera == null) camera = FindFallbackCamera();
                bool cull = camera != null && VisibilityRuntime.Effective.HierarchicalFrustum;
                if (cull) _view.Update(camera);
                bool useFrustum = cull && _view.Valid;
                float frustumMargin = VisibilityRuntime.Config.AnimationMargin;
                float3 eye = camera != null ? (float3)camera.transform.position : float3.zero;

                // Menu and standalone scenes may not run EntityManager, the only caller of SimulationClock.Advance.
                if (SimulationClock.TimeD > 0d || SimulationClock.DeltaTime > 0f) _seenSimClock = true;
                else if (SimulationClock.TimeD == 0d) _seenSimClock = false;

                float dt = math.clamp(_seenSimClock ? SimulationClock.DeltaTime : Time.deltaTime, 0f, MaxStepDt);
                float now = _seenSimClock ? SimulationClock.Time : Time.time;

                if (_windField == null) ServiceLocator.Services.TryGet(out _windField);
                if (_map == null) ServiceLocator.Services.TryGet(out _map);

                if (!_windFallback.IsCreated) _windFallback = new NativeArray<float2>(1, Allocator.Persistent);
                WeatherEvent weather = _map != null && _map.Events != null ? _map.Events.Weather : null;
                WindSampler wind = WindField.Read(_windField, weather, now, _windFallback);
                float2 eyeWind = wind.Flow(eye.xz);

                float windLerp = 1f - math.exp(-dt * 2f);

                for (int i = 0; i < count; i++)
                {
                    Channel ch = _channels[i];
                    if (ch.Pool.EmitterCount == 0 && ch.Pool.AliveCount == 0) continue;
                    SyncDynamicEmitters(ch);

#if UNITY_EDITOR
                    if (ch.Preset != null)
                    {
                        int dirty = UnityEditor.EditorUtility.GetDirtyCount(ch.Preset);
                        if (dirty != ch.PresetDirtyCount)
                        {
                            ch.PresetDirtyCount = dirty;
                            ch.Pool.Params = ch.Preset.ToSimParams();
                            if (ch.OwnsMaterial && ch.Material != null)
                            {
                                if (ch.Preset.texture != null) ch.Material.SetTexture(BaseMapId, ch.Preset.texture);
                                ch.Material.SetColor(BaseColorId, ch.Preset.baseColor);
                                ch.Material.SetFloat(CutoffId, ch.Preset.alphaCutoff);
                                ch.Material.SetFloat(SeasonTintId, ch.Preset.seasonTintStrength);
                                ch.Material.SetFloat(WindTiltId, ch.Preset.billboardMode == ParticleBillboardMode.WindTiltedBillboard ? ch.Preset.windTiltStrength : 0f);
                            }
                        }
                    }
#endif

                    if (useFrustum)
                        ch.Pool.Step(dt, now, eye, float2.zero, in wind, in _view.Frustum, frustumMargin);
                    else
                        ch.Pool.Step(dt, now, eye, float2.zero, in wind);

                    if (!ch.HasWind)
                    {
                        ch.SmoothedWind = eyeWind;
                        ch.HasWind = true;
                    }
                    else
                    {
                        ch.SmoothedWind = math.lerp(ch.SmoothedWind, eyeWind, windLerp);
                    }

                    if (diag) VisibilityDiagnostics.Current.LiveLeaves += ch.Pool.AliveCount;
                    if (!_canRender || ch.Material == null || ch.Buffer == null) continue;
                    int visible = ch.Pool.VisibleCount;
                    if (visible == 0) continue;
                    float3 low = ch.Pool.BoundsMin, high = ch.Pool.BoundsMax;

                    using (UploadMarker.Auto())
                    {
                        if (visible > ch.BufferCapacity)
                        {
                            ch.Buffer.Release();
                            ch.BufferCapacity = math.ceilpow2(visible);
                            ch.Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, ch.BufferCapacity, Marshal.SizeOf<ParticleGpuData>());
                            ch.Props.SetBuffer(ParticlesId, ch.Buffer);
                        }
                        ch.Buffer.SetData(ch.Pool.GpuData, 0, 0, visible);
                        ch.Props.SetVector(WindId, new Vector4(ch.SmoothedWind.x, ch.SmoothedWind.y, 0f, 0f));
                    }

                    using (DrawMarker.Auto())
                    {
                        ch.RenderParams.worldBounds = new Bounds((low + high) * 0.5f, math.max(high - low, 0.01f));
                        Graphics.RenderPrimitives(in ch.RenderParams, MeshTopology.Triangles, 6, visible);
                        if (diag) VisibilityDiagnostics.Current.SubmittedLeaves += visible;
                    }
                }
            }
        }

        private static void SyncDynamicEmitters(Channel channel)
        {
            var list = channel.DynamicEmitters;
            for (int i = 0; i < list.Count; i++)
            {
                LeafParticleEmitter emitter = list[i];
                if (emitter != null) emitter.SyncTransform();
            }
        }

        private Camera FindFallbackCamera()
        {
            int n = Camera.GetAllCameras(_cameraBuffer);
            Camera best = null;
            for (int i = 0; i < n; i++)
            {
                Camera c = _cameraBuffer[i];
                if (c == null || !c.isActiveAndEnabled || c.cameraType != CameraType.Game || c.targetTexture != null) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            System.Array.Clear(_cameraBuffer, 0, n);
            return best;
        }

        private void OnApplicationQuit()
        {
            _shuttingDown = true;
            DisposeResources();
        }

        private void OnDestroy()
        {
            DisposeResources();
        }

        private void DisposeResources()
        {
            if (_disposed) return;
            _disposed = true;
            if (_windFallback.IsCreated) _windFallback.Dispose();

            for (int i = 0; i < _channels.Count; i++)
            {
                Channel ch = _channels[i];
                ch.Buffer?.Release();
                ch.Buffer = null;
                ch.Pool?.Dispose();
                if (ch.OwnsMaterial && ch.Material != null)
                {
                    if (Application.isPlaying) Destroy(ch.Material);
                    else DestroyImmediate(ch.Material);
                }
                ch.Material = null;
            }
            _channels.Clear();

            ServiceLocator.Services.Unregister(this);
            if (_instance == this) _instance = null;
        }
    }
}
