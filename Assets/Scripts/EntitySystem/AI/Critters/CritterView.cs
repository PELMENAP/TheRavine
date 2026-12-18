using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntitySystem.Critters
{
    public sealed class CritterView : MonoBehaviour
    {
        private const int BatchLimit = 1023;
        private static readonly string[] ShaderNames =
        {
            "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Lit", "Unlit/Color", "Standard"
        };

        private CritterSystem _system;
        private CritterLook _look;
        private readonly CritterInstances _instances = new();
        private Mesh _mesh;
        private Material[] _materials;
        private Material _baseMaterial;
        private bool _ownsBase;
        private Camera _camera;
        private int _seen = -1;

        public static CritterView Create(CritterSystem system, CritterLook look)
        {
            var go = new GameObject("CritterView") { hideFlags = HideFlags.DontSave };
            var view = go.AddComponent<CritterView>();
            view._system = system;
            view._look = look;
            view._materials = new Material[look.SpeciesCount];
            return view;
        }

        private void LateUpdate()
        {
            if (_system == null || _look == null) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return;

            // A tick still running owns the store: draw the last built frame and rebuild after it closes.
            if (!_system.IsPending && _seen != _system.TickCount)
            {
                _seen = _system.TickCount;
                Vector3 at = _camera.transform.position;
                _instances.Rebuild(_system, at.x, at.z, _look);
            }
            Draw();
        }

        private void Draw()
        {
            for (int g = 0; g < _look.SpeciesCount; g++)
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
                var matrices = _instances.Matrices[g];
                for (int start = 0; start < count; start += BatchLimit)
                    Graphics.RenderMeshInstanced(rp, MeshOf(), 0, matrices, math.min(BatchLimit, count - start), start);
            }
        }

        private Material MaterialOf(int species)
        {
            Material m = _materials[species];
            if (m != null) return m;

            if (_baseMaterial == null) _baseMaterial = CreateBase();
            if (_baseMaterial == null) return null;

            Color color = _look.SpeciesColor[species];
            m = new Material(_baseMaterial) { enableInstancing = true, hideFlags = HideFlags.DontSave };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            _materials[species] = m;
            return m;
        }

        private Material CreateBase()
        {
            Material custom = SimulationRules.Active.CritterViewMaterial;
            if (custom != null) return custom;
            _ownsBase = true;

            for (int i = 0; i < ShaderNames.Length; i++)
            {
                Shader shader = Shader.Find(ShaderNames[i]);
                if (shader != null) return new Material(shader) { hideFlags = HideFlags.DontSave };
            }
            RavineLog.Warning("[Critters] no shader found for critters: assign critterViewMaterial in SimulationRules");
            enabled = false;
            return null;
        }

        private Mesh MeshOf()
        {
            if (_mesh != null) return _mesh;
            var temp = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            _mesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            return _mesh;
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
