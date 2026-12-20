using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class BiosphereView : MonoBehaviour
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
        private int _seen = -1;
        private Vector3 _builtAt;
        private bool _panel;
        private string _panelText = string.Empty;
        private GUIStyle _style;
        private StringBuilder _text;
        private string[] _speciesHex;
        private int[] _lastPanelCounts;
        private int _lastPanelCells = -1;
        private int _lastPanelTotal = -1;
        private int _lastPanelAlive = -1;

        public static BiosphereView Create(BiosphereSystem system, CellLook look, bool panel)
        {
            var go = new GameObject("BiosphereView") { hideFlags = HideFlags.DontSave };
            var view = go.AddComponent<BiosphereView>();
            view._system = system;
            view._look = look;
            view._panel = panel;
            view._materials = new Material[look.Groups];
            view._groupProps = new MaterialPropertyBlock[look.Groups];
            for (int g = 0; g < look.Groups; g++) view._groupProps[g] = new MaterialPropertyBlock();
            if (!panel) return view;
            view._text = new StringBuilder(256);
            view._lastPanelCounts = new int[look.SpeciesCount];
            view._speciesHex = new string[look.SpeciesCount];
            for (int k = 0; k < look.SpeciesCount; k++)
            {
                Color32 c = look.SpeciesColor[k];
                view._speciesHex[k] = $"<color=#{c.r:X2}{c.g:X2}{c.b:X2}>";
            }
            return view;
        }

        private void LateUpdate()
        {
            if (_system == null || _look == null) return;
            if (!CameraComponent.TryGetViewPoint(out Vector3 at)) return;

            // Chains still running own the cell arrays: draw the last built frame and rebuild after they are collected.
            if (!_system.IsPending) Refresh(at);
            Draw();
        }

        // Called by the system right after a tick is collected. With deferred ticks the next tick schedules
        // straight away, so LateUpdate never sees an idle chain: the rebuild has to happen here.
        public void Collected()
        {
            if (_system == null || _look == null) return;
            if (CameraComponent.TryGetViewPoint(out Vector3 at)) Refresh(at);
        }

        private void Refresh(Vector3 at)
        {
            float moved = (at - _builtAt).sqrMagnitude;
            if (_seen == _system.Revision && moved <= _look.RefreshDistance * _look.RefreshDistance) return;

            _seen = _system.Revision;
            _builtAt = at;
            _instances.Rebuild(_system.ChunksByKey, at.x, at.z, _look);
            if (_instances.Total > 0)
            {
                EnsureMode();
                if (_useIndirect) UploadIndirect(at);
            }
            if (_panel) BuildPanel();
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

        private void Draw()
        {
            if (!_instances.Built || _instances.Total == 0) return;
            EnsureMode();
            if (_useIndirect) DrawIndirect();
            else DrawFallback();
        }

        private void DrawIndirect()
        {
            if (_instanceBuffer == null || _commandBuffer == null || _instances.Total == 0) return;

            int types = _look.TypeCount;
            for (int g = 0; g < _look.Groups; g++)
            {
                if (_instances.CountOf(g) == 0) continue;

                Material material = MaterialOf(g);
                if (material == null) return;

                var rp = new RenderParams(material)
                {
                    worldBounds       = _worldBounds,
                    matProps          = _groupProps[g],
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows    = false,
                    layer             = gameObject.layer
                };
                Mesh mesh = MeshOf(_look.SpeciesShape[g / types]);
                Graphics.RenderMeshIndirect(in rp, mesh, _commandBuffer, 1, g);
            }
        }

        private void DrawFallback()
        {
            _fallbackBatch ??= new Matrix4x4[BatchLimit];
            int types = _look.TypeCount;
            var instances = _instances.Instances;
            for (int g = 0; g < _look.Groups; g++)
            {
                int count = _instances.CountOf(g);
                if (count == 0) continue;

                Material material = MaterialOf(g);
                if (material == null) return;

                var rp = new RenderParams(material)
                {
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
                }
            }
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

        private void BuildPanel()
        {
            int cells = _system.CellCount;
            int total = _instances.Total;
            int alive = _system.SpeciesAlive;
            bool changed = cells != _lastPanelCells || total != _lastPanelTotal || alive != _lastPanelAlive;
            for (int k = 0; k < _look.SpeciesCount; k++)
            {
                int c = _system.SpeciesCells(k);
                if (c != _lastPanelCounts[k])
                {
                    _lastPanelCounts[k] = c;
                    changed = true;
                }
            }
            if (!changed) return;

            _lastPanelCells = cells;
            _lastPanelTotal = total;
            _lastPanelAlive = alive;

            _text.Clear();
            _text.Append("cells ").Append(cells).Append("   drawn ").Append(total)
                 .Append("   species ").Append(alive).Append('/').Append(_system.SpeciesDefined).Append('\n');
            for (int k = 0; k < _look.SpeciesCount; k++)
            {
                _text.Append(_speciesHex[k])
                     .Append(_look.SpeciesShape[k]).Append(' ').Append(_look.SpeciesName[k]).Append("</color> ")
                     .Append(_lastPanelCounts[k]).Append('\n');
            }
            _panelText = _text.ToString();
        }

        private void OnGUI()
        {
            if (!_panel || string.IsNullOrEmpty(_panelText)) return;
            _style ??= new GUIStyle(GUI.skin.box) { richText = true, alignment = TextAnchor.UpperLeft, fontSize = 13 };
            GUI.Box(new Rect(10f, 10f, 260f, 22f + 18f * _look.SpeciesCount), _panelText, _style);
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
