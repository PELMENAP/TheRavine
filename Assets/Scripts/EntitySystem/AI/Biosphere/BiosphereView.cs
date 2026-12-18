using System.Text;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class BiosphereView : MonoBehaviour
    {
        private const int BatchLimit = 1023;
        private static readonly string[] ShaderNames =
        {
            "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Lit", "Unlit/Color", "Standard"
        };

        private BiosphereSystem _system;
        private CellLook _look;
        private readonly CellInstances _instances = new();
        private readonly Mesh[] _meshes = new Mesh[4];
        private Material[] _materials;
        private Material _baseMaterial;
        private bool _ownsBase;
        private Camera _camera;
        private int _seen = -1;
        private Vector3 _builtAt;
        private bool _panel;
        private string _panelText = string.Empty;
        private GUIStyle _style;
        private readonly StringBuilder _text = new(256);

        public static BiosphereView Create(BiosphereSystem system, CellLook look, bool panel)
        {
            var go = new GameObject("BiosphereView") { hideFlags = HideFlags.DontSave };
            var view = go.AddComponent<BiosphereView>();
            view._system = system;
            view._look = look;
            view._panel = panel;
            view._materials = new Material[look.Groups];
            return view;
        }

        private void LateUpdate()
        {
            if (_system == null || _look == null) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return;

            Vector3 at = _camera.transform.position;
            float moved = (at - _builtAt).sqrMagnitude;
            // Chains still running own the cell arrays: draw the last built frame and rebuild after they are collected.
            if (!_system.IsPending && (_seen != _system.Revision || moved > _look.RefreshDistance * _look.RefreshDistance))
            {
                _seen = _system.Revision;
                _builtAt = at;
                _instances.Rebuild(_system.Chunks, _system.ChunkCount, at.x, at.z, _look);
                if (_panel) BuildPanel();
            }

            Draw();
        }

        private void Draw()
        {
            int types = _look.TypeCount;
            for (int g = 0; g < _look.Groups; g++)
            {
                int count = _instances.Counts[g];
                if (count == 0) continue;

                Material material = MaterialOf(g);
                if (material == null) return;

                var rp = new RenderParams(material)
                {
                    shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                    receiveShadows = false,
                    layer = gameObject.layer
                };
                Mesh mesh = MeshOf(_look.SpeciesShape[g / types]);
                var matrices = _instances.Matrices[g];
                for (int start = 0; start < count; start += BatchLimit)
                    Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, math.min(BatchLimit, count - start), start);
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
            m = new Material(_baseMaterial) { enableInstancing = true, hideFlags = HideFlags.DontSave };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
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
            _text.Clear();
            _text.Append("cells ").Append(_system.CellCount).Append("   drawn ").Append(_instances.Total)
                 .Append("   species ").Append(_system.SpeciesAlive).Append('/').Append(_system.SpeciesDefined).Append('\n');
            for (int k = 0; k < _look.SpeciesCount; k++)
            {
                Color32 c = _look.SpeciesColor[k];
                _text.Append("<color=#").Append(c.r.ToString("X2")).Append(c.g.ToString("X2")).Append(c.b.ToString("X2")).Append(">")
                     .Append(_look.SpeciesShape[k]).Append(' ').Append(_look.SpeciesName[k]).Append("</color> ")
                     .Append(_system.SpeciesCells(k)).Append('\n');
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
            if (_materials != null)
                for (int i = 0; i < _materials.Length; i++)
                    if (_materials[i] != null) Destroy(_materials[i]);
            if (_baseMaterial != null && _ownsBase) Destroy(_baseMaterial);
        }
    }
}
