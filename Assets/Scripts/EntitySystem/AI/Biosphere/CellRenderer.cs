using TheRavine.Base;
using TheRavine.Generator;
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
        private const string WebShaderName = "The Ravine/Biosphere/MyceliumWeb";
        private static readonly int InstancesId = Shader.PropertyToID("_CellInstances");
        private static readonly int WebInstancesId = Shader.PropertyToID("_MyceliumInstances");
        private static readonly int InstanceOffsetId = Shader.PropertyToID("_InstanceOffset");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int WebAlphaId = Shader.PropertyToID("_WebAlpha");
        private static readonly string[] ShaderNames =
        {
            "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Lit", "Unlit/Color", "Standard"
        };

        private BiosphereSystem _system;
        private CellLook _look;
        private readonly CellInstances _instances = new();
        private readonly MyceliumInstances _mycelium = new();
        private static readonly Mesh[] Meshes = new Mesh[4];
        private static readonly HierarchicalBounds[] LocalBounds = new HierarchicalBounds[4];
        private Mesh _webMesh;
        private Material _webBaseMaterial;
        private Material[] _webMaterials;
        private MaterialPropertyBlock[] _webProps;
        private GraphicsBuffer _webBuffer;
        private GraphicsBuffer _webCommandBuffer;
        private NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs> _webArgs;
        private int _webCapacity;
        private bool _webIndirect;
        private bool _webModeChosen;
        private Matrix4x4[] _webFallbackBatch;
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
        private MapGenerator _map;
        private int _seen = -1;
        private int _builtView = -1;
        private int _builtVisRev = -1;
        private int _builtHorizonRev = -1;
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
            view._webMaterials = new Material[look.SpeciesCount];
            view._webProps = new MaterialPropertyBlock[look.SpeciesCount];
            for (int s = 0; s < look.SpeciesCount; s++) view._webProps[s] = new MaterialPropertyBlock();
            return view;
        }

        private void LateUpdate()
        {
            if (_system == null || _look == null) return;
            if (!CameraComponent.UpdateLifeView(ref _frustum, _groupWasProjCulled, out Vector3 at)) return;

            // Chains still running own the cell arrays: draw the last built frame and rebuild after they are collected.
            if (!_system.IsPending) Refresh(at);
            Draw();
        }

        // Called by the system right after a tick is collected. With deferred ticks the next tick schedules
        // straight away, so LateUpdate never sees an idle chain: the rebuild has to happen here.
        public void Collected()
        {
            if (_system == null || _look == null) return;
            if (CameraComponent.UpdateLifeView(ref _frustum, _groupWasProjCulled, out Vector3 at)) Refresh(at);
        }

        private TerrainHorizonOcclusion GetHorizon()
        {
            if (!VisibilityRuntime.Effective.TerrainHorizonOcclusion || !_frustum.Valid || _frustum.SourceCamera == null)
                return null;
            if (_map == null) ServiceLocator.Services.TryGet(out _map);
            if (_map == null) return null;
            return _map.TryGetTerrainHorizon(_frustum.SourceCamera, out TerrainHorizonOcclusion horizon) ? horizon : null;
        }

        private void Refresh(Vector3 at)
        {
            ref readonly var eff = ref VisibilityRuntime.Effective;
            ref readonly var cfg = ref VisibilityRuntime.Config;
            bool useFrustum = eff.HierarchicalFrustum && _frustum.Valid;
            bool useProj = eff.ProjectedSizeCulling && _frustum.Valid;
            int revision = useFrustum || useProj ? _frustum.Revision : -1;
            int visRev = VisibilityRuntime.Revision;
            TerrainHorizonOcclusion horizon = useFrustum ? GetHorizon() : null;
            int horizonRev = horizon != null ? horizon.Revision : -1;
            float moved = (at - _builtAt).sqrMagnitude;
            bool viewOnly = _seen == _system.Revision && _builtVisRev == visRev &&
                moved <= _look.RefreshDistance * _look.RefreshDistance;
            if (viewOnly && _builtView == revision && _builtHorizonRev == horizonRev) return;

            _builtView = revision;
            _builtVisRev = visRev;
            _builtHorizonRev = horizonRev;
            _seen = _system.Revision;
            if (!viewOnly) _builtAt = at;
            Frustum6? view = useFrustum ? _frustum.Frustum : null;
            InstanceCullParams cellCull = InstanceCullParams.FromState(
                in _frustum, useFrustum, useProj, cfg.BoundsMargin + cfg.AnimationMargin,
                cfg.MinPixelsBiosphere, cfg.Hysteresis);
            InstanceCullParams webCull = InstanceCullParams.FromState(
                in _frustum, useFrustum, false, cfg.BoundsMargin + cfg.AnimationMargin, 0f, 0f);
            if (_instances.Refresh(_system.ChunksByKey, _builtAt.x, _builtAt.z, _look, view, viewOnly, in cellCull, horizon) &&
                _instances.Total > 0)
            {
                EnsureMode();
                if (_useIndirect) UploadIndirect(at);
            }
            if (_mycelium.Refresh(_system.ChunksByKey, _builtAt.x, _builtAt.z, _look, view, viewOnly, in webCull, horizon) &&
                _mycelium.HasInstances)
            {
                EnsureWebMode();
                if (_webIndirect) UploadWebIndirect();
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

            bool diag = VisibilityDiagnostics.Enabled;
            if (diag) VisibilityDiagnostics.EnsureFrame(Time.frameCount);
            int drawCalls = 0;
            int submitted = 0;
            if (_instances.Built && _instances.Total > 0)
            {
                EnsureMode();
                using (VisibilityDiagnostics.BiosphereCullMarker.Auto())
                {
                    if (_useIndirect) drawCalls = DrawIndirect(out submitted);
                    else drawCalls = DrawFallback(out submitted);
                }
            }

            Submitted = submitted;
            if (_mycelium.HasInstances) DrawMycelium();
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

            TerrainHorizonOcclusion horizon = GetHorizon();
            if (horizon != null && horizon.IsOccluded(min, max))
            {
                VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.TerrainOccluded, VisibilityCategory.Biosphere, _instances.CountOf(g));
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

        internal static HierarchicalBounds BoundsOf(CellShape shape)
        {
            int index = (int)shape;
            if ((uint)index >= (uint)Meshes.Length) index = 0;
            if (Meshes[index] == null) MeshOf(shape);
            return LocalBounds[index];
        }

        internal static Mesh MeshOf(CellShape shape)
        {
            int index = (int)shape;
            if ((uint)index >= (uint)Meshes.Length) index = 0;
            if (Meshes[index] != null) return Meshes[index];

            PrimitiveType primitive = shape switch
            {
                CellShape.Cube => PrimitiveType.Cube,
                CellShape.Capsule => PrimitiveType.Capsule,
                CellShape.Cylinder => PrimitiveType.Cylinder,
                _ => PrimitiveType.Sphere
            };
            var temp = GameObject.CreatePrimitive(primitive);
            Meshes[index] = temp.GetComponent<MeshFilter>().sharedMesh;
            Bounds bounds = Meshes[index].bounds;
            LocalBounds[index] = new HierarchicalBounds(bounds.min, bounds.max);
            if (Application.isPlaying) Destroy(temp);
            else DestroyImmediate(temp);
            return Meshes[index];
        }

        private void EnsureWebMode()
        {
            if (_webModeChosen) return;
            _webModeChosen = true;
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && SystemInfo.supportsComputeShaders)
            {
                Shader shader = Shader.Find(WebShaderName);
                if (shader != null)
                {
                    _webBaseMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
                    _webIndirect = true;
                    return;
                }
            }
            _webIndirect = false;
            _webFallbackBatch = new Matrix4x4[BatchLimit];
        }

        private Mesh EnsureWebMesh()
        {
            if (_webMesh != null) return _webMesh;
            _webMesh = new Mesh { name = "MyceliumWebQuad", hideFlags = HideFlags.DontSave };
            _webMesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f,  0.5f),
                new Vector3( 0.5f, 0f,  0.5f),
                new Vector3( 0.5f, 0f, -0.5f)
            };
            _webMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f)
            };
            _webMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _webMesh.RecalculateNormals();
            _webMesh.RecalculateBounds();
            return _webMesh;
        }

        private void UploadWebIndirect()
        {
            int speciesCount = _look.SpeciesCount;
            int total = _mycelium.Total;
            if (total > 0)
            {
                if (_webBuffer == null || _webCapacity < total)
                {
                    _webBuffer?.Release();
                    _webCapacity = math.ceilpow2(math.max(total, 64));
                    _webBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _webCapacity, sizeof(float) * 4);
                    for (int s = 0; s < speciesCount; s++) _webProps[s].SetBuffer(WebInstancesId, _webBuffer);
                }
                _webBuffer.SetData(_mycelium.Instances, 0, 0, total);
            }

            if (!_webArgs.IsCreated || _webArgs.Length != speciesCount)
            {
                if (_webArgs.IsCreated) _webArgs.Dispose();
                _webCommandBuffer?.Release();
                int cap = math.max(speciesCount, 1);
                _webArgs = new NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs>(cap, Allocator.Persistent);
                _webCommandBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, cap, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            }

            Mesh mesh = EnsureWebMesh();
            for (int s = 0; s < speciesCount; s++)
            {
                _webArgs[s] = new GraphicsBuffer.IndirectDrawIndexedArgs
                {
                    indexCountPerInstance = mesh.GetIndexCount(0),
                    instanceCount         = (uint)_mycelium.CountOf(s),
                    startIndex            = mesh.GetIndexStart(0),
                    baseVertexIndex       = (uint)mesh.GetBaseVertex(0),
                    startInstance         = 0
                };
                _webProps[s].SetFloat(InstanceOffsetId, _mycelium.Offsets[s]);
            }
            _webCommandBuffer.SetData(_webArgs);
        }

        private Material WebMaterialOf(int species)
        {
            Material m = _webMaterials[species];
            if (m != null) return m;
            if (_webBaseMaterial == null) return null;
            m = new Material(_webBaseMaterial) { enableInstancing = !_webIndirect, hideFlags = HideFlags.DontSave };
            Color color = _look.SpeciesColor[species];
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, color);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, color);
            if (m.HasProperty(WebAlphaId)) m.SetFloat(WebAlphaId, _look.WebAlpha);
            _webMaterials[species] = m;
            return m;
        }

        private void DrawMycelium()
        {
            if (!_webIndirect) return;
            if (_webBuffer == null || _webCommandBuffer == null) return;
            ref readonly var eff = ref VisibilityRuntime.Effective;
            ref readonly var cfg = ref VisibilityRuntime.Config;
            TerrainHorizonOcclusion horizon = GetHorizon();
            float pad = MyceliumInstances.QuadHalfExtent + cfg.BoundsMargin + cfg.AnimationMargin;
            Mesh mesh = EnsureWebMesh();
            for (int s = 0; s < _look.SpeciesCount; s++)
            {
                int count = _mycelium.CountOf(s);
                if (count == 0) continue;
                if (!_mycelium.TryGetSpeciesBounds(s, out float3 min, out float3 max)) continue;
                float3 cullMin = min - new float3(pad, 0.5f, pad);
                float3 cullMax = max + new float3(pad, 0.5f, pad);
                if (eff.HierarchicalFrustum && _frustum.Valid &&
                    _frustum.Frustum.TestAabb(cullMin, cullMax) == FrustumTestResult.Outside)
                {
                    VisibilityDebugOverlay.Record(cullMin, cullMax, VisibilityCullReason.FrustumCulled, VisibilityCategory.Biosphere, count);
                    continue;
                }
                if (horizon != null && horizon.IsOccluded(cullMin, cullMax))
                {
                    VisibilityDebugOverlay.Record(cullMin, cullMax, VisibilityCullReason.TerrainOccluded, VisibilityCategory.Biosphere, count);
                    continue;
                }
                Bounds bounds = new Bounds(0.5f * (min + max), math.max(max - min, new float3(2f)) + new float3(4f, 2f, 4f));
                Material mat = WebMaterialOf(s);
                if (mat == null) return;
                var rp = new RenderParams(mat)
                {
                    worldBounds       = bounds,
                    matProps          = _webProps[s],
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows    = false,
                    layer             = gameObject.layer
                };
                Graphics.RenderMeshIndirect(in rp, mesh, _webCommandBuffer, 1, s);
            }
        }

        private void OnDestroy()
        {
            _instances.Dispose();
            _mycelium.Dispose();
            _instanceBuffer?.Release();
            _commandBuffer?.Release();
            _webBuffer?.Release();
            _webCommandBuffer?.Release();
            _instanceBuffer = null;
            _commandBuffer = null;
            _webBuffer = null;
            _webCommandBuffer = null;
            if (_args.IsCreated) _args.Dispose();
            if (_webArgs.IsCreated) _webArgs.Dispose();
            if (_webMesh != null) Destroy(_webMesh);

            if (_materials != null)
                for (int i = 0; i < _materials.Length; i++)
                    if (_materials[i] != null) Destroy(_materials[i]);
            if (_webMaterials != null)
                for (int i = 0; i < _webMaterials.Length; i++)
                    if (_webMaterials[i] != null) Destroy(_webMaterials[i]);
            if (_baseMaterial != null && _ownsBase) Destroy(_baseMaterial);
            if (_webBaseMaterial != null) Destroy(_webBaseMaterial);
        }
    }
}
