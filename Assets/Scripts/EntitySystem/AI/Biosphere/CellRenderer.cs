using TheRavine.Base;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class CellRenderer : MonoBehaviour
    {
        private const int BatchLimit = 1023;
        private const string IndirectShaderName = "The Ravine/Biosphere/CellInstanced";
        private static readonly int InstancesId = Shader.PropertyToID("_CellInstances");
        private static readonly int InstanceOffsetId = Shader.PropertyToID("_InstanceOffset");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly string[] ShaderNames =
        {
            "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Lit", "Unlit/Color", "Standard"
        };

        private BiosphereSystem _system;
        private CellLook _look;
        private readonly CellInstances _instances = new();
        private readonly Mesh[] _meshes = new Mesh[4];
        private Material[] _materials;
        private MaterialPropertyBlock[] _groupProps;
        private Material _baseMaterial;
        private bool _ownsBase;
        private bool _useIndirect;
        private bool _modeChosen;
        private GraphicsBuffer _instanceBuffer;
        private GraphicsBuffer _commandBuffer;
        private NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs> _args;
        private int _instanceCapacity;
        private Bounds _worldBounds;
        private Matrix4x4[] _fallbackBatch;
        private bool[] _groupWasProjCulled;
        private CameraFrustumState _frustum;
        private GlobalSettingsController _settingsCtrl;
        private int _seen = -1;
        private int _builtView = -1;
        private Vector3 _builtAt;
        public static CellRenderer Create(BiosphereSystem system, CellLook look)
        {
            var go = new GameObject("CellRenderer") { hideFlags = HideFlags.DontSave };
            var view = go.AddComponent<CellRenderer>();
            view._system = system;
            view._look = look;
            view._materials = new Material[look.Groups];
            view._groupProps = new MaterialPropertyBlock[look.Groups];
            view._groupWasProjCulled = new bool[look.Groups];
            for (int g = 0; g < look.Groups; g++) view._groupProps[g] = new MaterialPropertyBlock();
            return view;
        }

        private void LateUpdate()
        {
            if (_system == null || _look == null) return;
            if (!CameraComponent.TryGetViewPoint(out Vector3 at)) return;

            // Chains still running own the cell arrays: draw the last built frame and rebuild after they are collected.
            if (!_system.IsPending) Refresh(at);
            else UpdateCamera();
            Draw();
        }

        // Called by the system right after a tick is collected. With deferred ticks the next tick schedules
        // straight away, so LateUpdate never sees an idle chain: the rebuild has to happen here.
        public void Collected()
        {
            if (_system == null || _look == null) return;
            if (CameraComponent.TryGetViewPoint(out Vector3 at)) Refresh(at);
        }

        private void UpdateCamera()
        {
            Camera camera = Camera.main;
            Camera previousCamera = _frustum.SourceCamera;
            if (camera != null)
            {
                float scale = 1f;
                if (_settingsCtrl == null) ServiceLocator.Services.TryGet(out _settingsCtrl);
                if (_settingsCtrl != null && _settingsCtrl.Graphics != null)
                    scale = _settingsCtrl.Graphics.Current;
                _frustum.Update(camera, scale);
            }
            else _frustum.Update(null);
            if (!ReferenceEquals(_frustum.SourceCamera, previousCamera) && _groupWasProjCulled != null)
                System.Array.Clear(_groupWasProjCulled, 0, _groupWasProjCulled.Length);
        }

        private void Refresh(Vector3 at)
        {
            UpdateCamera();
            bool cull = VisibilityRuntime.Effective.HierarchicalFrustum && _frustum.Valid;
            int revision = cull ? _frustum.Revision : -1;
            float moved = (at - _builtAt).sqrMagnitude;
            bool viewOnly = _seen == _system.Revision && moved <= _look.RefreshDistance * _look.RefreshDistance;
            if (viewOnly && _builtView == revision) return;

            _builtView = revision;
            _seen = _system.Revision;
            if (!viewOnly) _builtAt = at;
            if (!_instances.Refresh(_system.ChunksByKey, _builtAt.x, _builtAt.z, _look,
                cull ? _frustum.Frustum : null, viewOnly)) return;
            if (_instances.Total > 0)
            {
                EnsureMode();
                if (_useIndirect) UploadIndirect(at);
            }
        }

        private void EnsureMode()
        {
            if (_modeChosen) return;
            _modeChosen = true;

            Material custom = SimulationRules.Active.BiosphereViewMaterial;
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && SystemInfo.supportsComputeShaders)
            {
                if (custom != null && custom.HasProperty(InstancesId))
                {
                    _baseMaterial = custom;
                    _ownsBase = false;
                    _useIndirect = true;
                    return;
                }
                if (custom == null)
                {
                    Shader shader = Shader.Find(IndirectShaderName);
                    if (shader != null)
                    {
                        _baseMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
                        _ownsBase = true;
                        _useIndirect = true;
                        return;
                    }
                }
            }

            _useIndirect = false;
            _fallbackBatch = new Matrix4x4[BatchLimit];
        }

        private void UploadIndirect(Vector3 at)
        {
            int groups = _look.Groups;
            int total = _instances.Total;

            if (total > 0)
            {
                if (_instanceBuffer == null || _instanceCapacity < total)
                {
                    _instanceBuffer?.Release();
                    _instanceCapacity = math.ceilpow2(math.max(total, math.max(_look.MaxInstances, 1)));
                    _instanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _instanceCapacity, sizeof(float) * 4);
                    for (int g = 0; g < groups; g++) _groupProps[g].SetBuffer(InstancesId, _instanceBuffer);
                }
                _instanceBuffer.SetData(_instances.Instances, 0, 0, total);
            }

            if (!_args.IsCreated || _args.Length != groups)
            {
                if (_args.IsCreated) _args.Dispose();
                _commandBuffer?.Release();
                int cap = math.max(groups, 1);
                _args = new NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs>(cap, Allocator.Persistent);
                _commandBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, cap, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            }

            int types = _look.TypeCount;
            for (int g = 0; g < groups; g++)
            {
                Mesh mesh = MeshOf(_look.SpeciesShape[g / types]);
                _args[g] = new GraphicsBuffer.IndirectDrawIndexedArgs
                {
                    indexCountPerInstance = mesh.GetIndexCount(0),
                    instanceCount         = (uint)_instances.CountOf(g),
                    startIndex            = mesh.GetIndexStart(0),
                    baseVertexIndex       = (uint)mesh.GetBaseVertex(0),
                    startInstance         = 0
                };
                _groupProps[g].SetFloat(InstanceOffsetId, _instances.Offsets[g]);
            }
            _commandBuffer.SetData(_args);

            float extent = math.max(_look.Radius * 2f, 100f) + 256f;
            _worldBounds = new Bounds(at, new Vector3(extent, 10000f, extent));
        }

        public int Submitted { get; private set; }

        private void Draw()
        {
            Submitted = 0;
            if (!_instances.Built || _instances.Total == 0) return;

            bool diag = VisibilityDiagnostics.Enabled;
            if (diag) VisibilityDiagnostics.EnsureFrame(Time.frameCount);
            EnsureMode();
            int drawCalls;
            int submitted;
            using (VisibilityDiagnostics.BiosphereCullMarker.Auto())
            {
                if (_useIndirect) drawCalls = DrawIndirect(out submitted);
                else drawCalls = DrawFallback(out submitted);
            }

            Submitted = submitted;
            if (diag)
            {
                ref var stats = ref VisibilityDiagnostics.Current;
                stats.CandidateBiosphereChunks = _instances.CandidateChunks;
                stats.VisibleBiosphereChunks = _instances.VisibleChunks;
                stats.SubmittedBiosphereInstances = submitted;
                stats.BiosphereDrawCalls = drawCalls;
                stats.BiosphereBufferCapacity = _instanceCapacity;
                stats.BiosphereBufferUsed = _instances.Total;
            }
        }

        private bool ShouldDrawGroup(int g, out Bounds groupBounds)
        {
            ref readonly var eff = ref VisibilityRuntime.Effective;
            ref readonly var cfg = ref VisibilityRuntime.Config;

            if (!_instances.TryGetGroupBounds(g, out float3 min, out float3 max))
            {
                groupBounds = _worldBounds;
                return false;
            }

            float margin = cfg.BoundsMargin;
            min -= margin;
            max += margin;
            groupBounds = new Bounds(0.5f * (min + max), math.max(max - min, new float3(0.5f)));

            if (eff.HierarchicalFrustum && _frustum.Valid &&
                _frustum.Frustum.TestAabb(min, max) == FrustumTestResult.Outside)
            {
                VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.FrustumCulled, VisibilityCategory.Biosphere, _instances.CountOf(g));
                return false;
            }

            if (eff.ProjectedSizeCulling && _frustum.Valid)
            {
                float ppm = ProjectedSizeMath.PixelsPerMeterAtUnitDepth(_frustum.IsOrthographic, _frustum.FovDegrees, _frustum.OrthoSize, _frustum.EffectivePixelHeight);
                float nearDist = ProjectedSizeMath.NearestDepth(in _frustum, min, max);
                float cellSize = math.max(_look.CellSize * _look.TypeScale[g % _look.TypeCount], 0.1f);
                bool wasCulled = _groupWasProjCulled != null && g < _groupWasProjCulled.Length && _groupWasProjCulled[g];
                if (ProjectedSizeMath.ShouldCullGroup(cellSize, nearDist, ppm, _frustum.IsOrthographic,
                    _frustum.NearClip, cfg.MinPixelsBiosphere, cfg.Hysteresis, wasCulled, 1.5f))
                {
                    if (_groupWasProjCulled != null && g < _groupWasProjCulled.Length) _groupWasProjCulled[g] = true;
                    VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.ProjectedSizeCulled, VisibilityCategory.Biosphere, _instances.CountOf(g));
                    return false;
                }
                if (_groupWasProjCulled != null && g < _groupWasProjCulled.Length) _groupWasProjCulled[g] = false;
            }

            VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.Visible, VisibilityCategory.Biosphere, _instances.CountOf(g));
            return true;
        }

        private int DrawIndirect(out int submitted)
        {
            submitted = 0;
            if (_instanceBuffer == null || _commandBuffer == null || _instances.Total == 0) return 0;

            int drawCalls = 0;
            int types = _look.TypeCount;
            for (int g = 0; g < _look.Groups; g++)
            {
                int count = _instances.CountOf(g);
                if (count == 0) continue;
                if (!ShouldDrawGroup(g, out Bounds groupBounds)) continue;

                Material material = MaterialOf(g);
                if (material == null) return drawCalls;

                var rp = new RenderParams(material)
                {
                    worldBounds       = groupBounds,
                    matProps          = _groupProps[g],
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows    = false,
                    layer             = gameObject.layer
                };
                Mesh mesh = MeshOf(_look.SpeciesShape[g / types]);
                Graphics.RenderMeshIndirect(in rp, mesh, _commandBuffer, 1, g);
                drawCalls++;
                submitted += count;
            }
            return drawCalls;
        }

        private int DrawFallback(out int submitted)
        {
            submitted = 0;
            int drawCalls = 0;
            _fallbackBatch ??= new Matrix4x4[BatchLimit];
            int types = _look.TypeCount;
            var instances = _instances.Instances;
            for (int g = 0; g < _look.Groups; g++)
            {
                int count = _instances.CountOf(g);
                if (count == 0) continue;
                if (!ShouldDrawGroup(g, out Bounds groupBounds)) continue;

                Material material = MaterialOf(g);
                if (material == null) return drawCalls;

                var rp = new RenderParams(material)
                {
                    worldBounds       = groupBounds,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows    = false,
                    layer             = gameObject.layer
                };
                Mesh mesh = MeshOf(_look.SpeciesShape[g / types]);
                int offset = _instances.Offsets[g];
                for (int start = 0; start < count; start += BatchLimit)
                {
                    int batch = math.min(BatchLimit, count - start);
                    for (int i = 0; i < batch; i++)
                    {
                        float4 inst = instances[offset + start + i];
                        _fallbackBatch[i] = Matrix4x4.TRS(new Vector3(inst.x, inst.y, inst.z), Quaternion.identity, new Vector3(inst.w, inst.w, inst.w));
                    }
                    Graphics.RenderMeshInstanced(rp, mesh, 0, _fallbackBatch, batch);
                    drawCalls++;
                    submitted += batch;
                }
            }
            return drawCalls;
        }

        private Material MaterialOf(int group)
        {
            Material m = _materials[group];
            if (m != null) return m;

            if (_baseMaterial == null) _baseMaterial = CreateBase();
            if (_baseMaterial == null) return null;

            int types = _look.TypeCount;
            Color color = _look.ColorOf(group / types, group % types);
            m = new Material(_baseMaterial) { enableInstancing = !_useIndirect, hideFlags = HideFlags.DontSave };
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, color);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, color);
            _materials[group] = m;
            return m;
        }

        private Material CreateBase()
        {
            Material custom = SimulationRules.Active.BiosphereViewMaterial;
            if (custom != null) return custom;
            _ownsBase = true;

            for (int i = 0; i < ShaderNames.Length; i++)
            {
                Shader shader = Shader.Find(ShaderNames[i]);
                if (shader != null) return new Material(shader) { hideFlags = HideFlags.DontSave };
            }
            RavineLog.Warning("[Biosphere] no shader found for cells: assign biosphereViewMaterial in SimulationRules");
            enabled = false;
            return null;
        }

        private Mesh MeshOf(CellShape shape)
        {
            int index = (int)shape;
            if ((uint)index >= (uint)_meshes.Length) index = 0;
            if (_meshes[index] != null) return _meshes[index];

            PrimitiveType primitive = shape switch
            {
                CellShape.Cube => PrimitiveType.Cube,
                CellShape.Capsule => PrimitiveType.Capsule,
                CellShape.Cylinder => PrimitiveType.Cylinder,
                _ => PrimitiveType.Sphere
            };
            var temp = GameObject.CreatePrimitive(primitive);
            _meshes[index] = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            return _meshes[index];
        }

        private void OnDestroy()
        {
            _instances.Dispose();
            _instanceBuffer?.Release();
            _commandBuffer?.Release();
            _instanceBuffer = null;
            _commandBuffer = null;
            if (_args.IsCreated) _args.Dispose();

            if (_materials != null)
                for (int i = 0; i < _materials.Length; i++)
                    if (_materials[i] != null) Destroy(_materials[i]);
            if (_baseMaterial != null && _ownsBase) Destroy(_baseMaterial);
        }
    }
}
