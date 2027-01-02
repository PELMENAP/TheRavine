using TheRavine.Base;
using TheRavine.Generator;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace TheRavine.EntitySystem.Critters
{
    public sealed class CritterView : MonoBehaviour
    {
        private const int BatchLimit = 1023;
        private static readonly ProfilerMarker RebuildMarker = new("CritterView.Rebuild");
        private static readonly string[] ShaderNames =
        {
            "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Unlit/Color", "Standard"
        };

        private CritterSystem _system;
        private CritterLook _look;
        private readonly CritterInstances _instances = new();
        private Mesh _mesh;
        private Material[] _materials;
        private Material _baseMaterial;
        private bool _ownsBase;
        private bool[] _groupWasProjCulled;
        private CameraFrustumState _frustum;
        private MapGenerator _map;

        public static CritterView Create(CritterSystem system, CritterLook look)
        {
            var go = new GameObject("CritterView") { hideFlags = HideFlags.DontSave };
            var view = go.AddComponent<CritterView>();
            view._system = system;
            view._look = look;
            view._materials = new Material[look.SpeciesCount];
            view._groupWasProjCulled = new bool[look.SpeciesCount];
            return view;
        }

        private void LateUpdate()
        {
            if (_system == null || _look == null) return;
            if (!CameraComponent.UpdateLifeView(ref _frustum, _groupWasProjCulled, out Vector3 at)) return;

            // A tick still running owns the store: draw the last built frame and rebuild after it closes.
            if (!_system.IsPending)
            {
                float f = CritterInstances.Factor(SimulationClock.Time, _system.LastTickTime, SimulationRules.Frame.Critters.TickInterval);
                ref readonly var eff = ref VisibilityRuntime.Effective;
                ref readonly var cfg = ref VisibilityRuntime.Config;
                InstanceCullParams cull = InstanceCullParams.FromState(
                    in _frustum,
                    eff.HierarchicalFrustum && _frustum.Valid,
                    eff.ProjectedSizeCulling && _frustum.Valid,
                    cfg.BoundsMargin + cfg.AnimationMargin,
                    cfg.MinPixelsCritter,
                    cfg.Hysteresis);
                using (RebuildMarker.Auto()) _instances.Rebuild(_system, at.x, at.z, _look, f, in cull);
            }
            Draw();
        }

        private TerrainHorizonOcclusion GetHorizon()
        {
            if (!VisibilityRuntime.Effective.TerrainHorizonOcclusion || !_frustum.Valid || _frustum.SourceCamera == null)
                return null;
            if (_map == null) ServiceLocator.Services.TryGet(out _map);
            if (_map == null) return null;
            return _map.TryGetTerrainHorizon(_frustum.SourceCamera, out TerrainHorizonOcclusion horizon) ? horizon : null;
        }

        private void Draw()
        {
            if (!_instances.Built) return;
            bool diag = VisibilityDiagnostics.Enabled;
            if (diag) VisibilityDiagnostics.EnsureFrame(Time.frameCount);

            ref readonly var eff = ref VisibilityRuntime.Effective;
            ref readonly var cfg = ref VisibilityRuntime.Config;
            TerrainHorizonOcclusion horizon = GetHorizon();
            float ppm = _frustum.Valid
                ? ProjectedSizeMath.PixelsPerMeterAtUnitDepth(_frustum.IsOrthographic, _frustum.FovDegrees, _frustum.OrthoSize, _frustum.EffectivePixelHeight)
                : 0f;

            var matrices = _instances.Matrices;
            int drawCalls = 0;
            int visible = 0;

            using (VisibilityDiagnostics.CritterCullMarker.Auto())
            {
                for (int g = 0; g < _look.SpeciesCount; g++)
                {
                    int count = _instances.CountOf(g);
                    if (count == 0) continue;

                    Bounds groupBounds = default;
                    if (_instances.TryGetGroupBounds(g, out float3 min, out float3 max))
                    {
                        min -= cfg.BoundsMargin;
                        max += cfg.BoundsMargin;
                        groupBounds = new Bounds(0.5f * (min + max), math.max(max - min, new float3(0.5f)));

                        if (eff.HierarchicalFrustum && _frustum.Valid &&
                            _frustum.Frustum.TestAabb(min, max) == FrustumTestResult.Outside)
                        {
                            VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.FrustumCulled, VisibilityCategory.Critter, count);
                            continue;
                        }

                        if (horizon != null && horizon.IsOccluded(min, max))
                        {
                            VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.TerrainOccluded, VisibilityCategory.Critter, count);
                            continue;
                        }

                        if (eff.ProjectedSizeCulling && _frustum.Valid)
                        {
                            float nearDist = ProjectedSizeMath.NearestDepth(in _frustum, min, max);
                            float size = math.max(_look.BaseSize * _look.SpeciesScale[g], 0.1f);
                            bool wasCulled = _groupWasProjCulled != null && g < _groupWasProjCulled.Length && _groupWasProjCulled[g];
                            if (ProjectedSizeMath.ShouldCullGroup(size, nearDist, ppm, _frustum.IsOrthographic,
                                _frustum.NearClip, cfg.MinPixelsCritter, cfg.Hysteresis, wasCulled, 1.5f))
                            {
                                if (_groupWasProjCulled != null && g < _groupWasProjCulled.Length) _groupWasProjCulled[g] = true;
                                VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.ProjectedSizeCulled, VisibilityCategory.Critter, count);
                                continue;
                            }
                            if (_groupWasProjCulled != null && g < _groupWasProjCulled.Length) _groupWasProjCulled[g] = false;
                        }

                        VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.Visible, VisibilityCategory.Critter, count);
                    }

                    Material material = MaterialOf(g);
                    if (material == null) return;

                    var rp = new RenderParams(material)
                    {
                        worldBounds = groupBounds.size.sqrMagnitude > 0f ? groupBounds : new Bounds(Vector3.zero, Vector3.one * 1e4f),
                        shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                        receiveShadows = false,
                        layer = gameObject.layer
                    };
                    int first = _instances.OffsetOf(g);
                    for (int start = 0; start < count; start += BatchLimit)
                    {
                        int batch = math.min(BatchLimit, count - start);
                        Graphics.RenderMeshInstanced(rp, MeshOf(), 0, matrices, batch, first + start);
                        drawCalls++;
                        visible += batch;
                    }
                }
            }

            if (diag)
            {
                ref var stats = ref VisibilityDiagnostics.Current;
                stats.CandidateCritters = _instances.CandidateCount;
                stats.VisibleCritters = visible;
                stats.SubmittedCritterInstances = visible;
                stats.CritterDrawCalls = drawCalls;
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
            if (_ownsBase && m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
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
            _instances.Dispose();
            if (_materials != null)
                for (int i = 0; i < _materials.Length; i++)
                    if (_materials[i] != null) Destroy(_materials[i]);
            if (_baseMaterial != null && _ownsBase) Destroy(_baseMaterial);
        }
    }
}
