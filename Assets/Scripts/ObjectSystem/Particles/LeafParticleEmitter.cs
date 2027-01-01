using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    public sealed class LeafParticleEmitter : MonoBehaviour
    {
        [SerializeField] private ParticlePreset preset;
        [SerializeField] private Vector3 boxOffset;
        [SerializeField] private Vector3 boxSize = new(10f, 20f, 10f);
        [Min(0f)] [SerializeField] private float emissionRate = 5f;
        [Min(1)] [SerializeField] private int maxParticles = 20;
        [SerializeField] private bool dynamicTransform;

        [Header("Lifetime Override")]
        [SerializeField] private bool overrideLifetime;
        [Tooltip("Min/max particle lifetime in seconds. Raise this so leaves reach the ground before expiring.")]
        [SerializeField] private Vector2 lifetimeRange = new(24f, 36f);

        [Header("Motion Override")]
        [SerializeField] private bool overrideMotion;
        [SerializeField] private Vector3 baseForce = new(0f, -1.8f, 0f);
        [Min(0f)] [SerializeField] private float drag = 1.5f;
        [Min(0f)] [SerializeField] private float windInfluence = 1.5f;
        [Min(0f)] [SerializeField] private float flutterStrength = 0.45f;
        [Min(0f)] [SerializeField] private float flutterFrequency = 1.6f;
        [SerializeField] private Vector3 initialVelocity;
        [SerializeField] private Vector3 initialVelocitySpread;

        [Header("Appearance Override")]
        [SerializeField] private bool overrideAppearance;
        [SerializeField] private Vector2 sizeRange = new(0.51f, 1f);
        [SerializeField] private Vector2 startRotationDeg = new(0f, 180f);
        [SerializeField] private Vector2 angularVelocityDeg = new(45f, 45f);
        [SerializeField] private Color colorMin = new(0.676f, 0.78f, 0.30f, 1f);
        [SerializeField] private Color colorMax = new(0.52f, 0.90f, 0.32f, 1f);

        [Header("Culling Override")]
        [SerializeField] private bool overrideViewDistance;
        [Min(0f)] [SerializeField] private float viewDistance = 180f;

        private ParticleService _service;
        private int _channelKey;
        private int _handle = -1;
        private Vector3 _lastWorldPos;

        public ParticlePreset Preset => preset;
        public Vector3 BoxOffset => boxOffset;
        public Vector3 BoxSize => boxSize;
        public float EmissionRate => emissionRate;
        public int MaxParticles => maxParticles;

        private Vector3 WorldCenter => transform.TransformPoint(boxOffset);

        private void OnEnable()
        {
            _service = ParticleService.GetOrCreate();
            if (_service == null) return;

            _lastWorldPos = WorldCenter;
            _handle = _service.Register(
                preset,
                _lastWorldPos,
                Vector3.Scale(boxSize, AbsVector(transform.lossyScale)),
                emissionRate,
                maxParticles,
                dynamicTransform ? this : null,
                out _channelKey);
            SyncParameters();
        }

        private void OnDisable()
        {
            if (_service != null && _handle >= 0)
                _service.Unregister(_channelKey, _handle, dynamicTransform ? this : null);
            _handle = -1;
            _service = null;
        }

        public void SyncTransform()
        {
            if (_service == null || _handle < 0) return;
            Vector3 current = WorldCenter;
            if ((current - _lastWorldPos).sqrMagnitude < 1e-6f) return;
            _lastWorldPos = current;
            _service.UpdateEmitterTransform(_channelKey, _handle, current, Vector3.Scale(boxSize, AbsVector(transform.lossyScale)));
        }

        public void SyncParameters()
        {
            if (_service == null || _handle < 0) return;
            EmitterOverrides overrides = BuildOverrides();
            _service.UpdateEmitterOverrides(_channelKey, _handle, in overrides);
        }

        public EmitterOverrides BuildOverrides()
        {
            float degToRad = math.PI / 180f;
            float2 life = new float2(math.max(0.05f, lifetimeRange.x), math.max(0.05f, lifetimeRange.y));
            if (life.y < life.x) life.y = life.x;

            float2 size = new float2(math.max(0.001f, sizeRange.x), math.max(0.001f, sizeRange.y));
            if (size.y < size.x) size.y = size.x;

            float dist = math.max(0f, viewDistance);
            return new EmitterOverrides
            {
                OverrideLifetime = (byte)(overrideLifetime ? 1 : 0),
                OverrideMotion = (byte)(overrideMotion ? 1 : 0),
                OverrideAppearance = (byte)(overrideAppearance ? 1 : 0),
                OverrideViewDistance = (byte)(overrideViewDistance ? 1 : 0),
                LifetimeRange = life,
                SizeRange = size,
                StartRotationRad = new float2(startRotationDeg.x * degToRad, startRotationDeg.y * degToRad),
                AngularVelocityRad = new float2(angularVelocityDeg.x * degToRad, angularVelocityDeg.y * degToRad),
                BaseForce = baseForce,
                InitialVelocity = initialVelocity,
                InitialVelocitySpread = math.max(initialVelocitySpread, Vector3.zero),
                Drag = math.max(0f, drag),
                WindInfluence = math.max(0f, windInfluence),
                FlutterStrength = math.max(0f, flutterStrength),
                FlutterFrequency = math.max(0f, flutterFrequency),
                ViewDistanceSq = dist * dist,
                ColorMin = new float4(colorMin.r, colorMin.g, colorMin.b, colorMin.a),
                ColorMax = new float4(colorMax.r, colorMax.g, colorMax.b, colorMax.a)
            };
        }

        [ContextMenu("Copy Values From Preset")]
        private void CopyValuesFromPreset()
        {
            if (preset == null) return;
            lifetimeRange = preset.lifetimeRange;
            baseForce = preset.baseForce;
            drag = preset.drag;
            windInfluence = preset.windInfluence;
            flutterStrength = preset.flutterStrength;
            flutterFrequency = preset.flutterFrequency;
            sizeRange = preset.sizeRange;
            startRotationDeg = preset.startRotationDeg;
            angularVelocityDeg = preset.angularVelocityDeg;
            colorMin = preset.colorMin;
            colorMax = preset.colorMax;
            viewDistance = preset.viewDistance;
            SyncParameters();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying) SyncParameters();
        }
#endif

        private static Vector3 AbsVector(Vector3 v) => new(math.abs(v.x), math.abs(v.y), math.abs(v.z));

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.35f, 0.9f, 0.35f, 0.45f);
            Vector3 size = Vector3.Scale(boxSize, AbsVector(transform.lossyScale));
            Gizmos.DrawWireCube(WorldCenter, size);
        }
    }
}
